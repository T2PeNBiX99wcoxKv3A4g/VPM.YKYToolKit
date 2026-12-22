#if YKYTOOLKIT_VRC_AVATARS
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;
using Cysharp.Threading.Tasks;
using io.github.ykysnk.utils;
using io.github.ykysnk.utils.Editor;
using UnityEditor;
using UnityEditor.Build;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using VRC.Core;
using VRC.SDK3.Avatars.Components;
using VRC.SDK3A.Editor;
using VRC.SDKBase;
using VRC.SDKBase.Editor;
using VRC.SDKBase.Editor.Api;

namespace io.github.ykysnk.ykyToolkit.Editor
{
    internal static partial class AvatarBatchUploadService
    {
        #region Single item upload, retry and errors

        private static async UniTask<AvatarUploadItemResult> UploadItemAsync(
            string entryId,
            AvatarUploadPlatform platform,
            IVRCSdkAvatarBuilderApi builder,
            CancellationToken token)
        {
            var result = new AvatarUploadItemResult
            {
                entryId = entryId,
                avatarName = GetCachedAvatarName(entryId),
                platform = platform
            };

            // Ensure VRC.Tools.Platform reflects the current active build target before any VRChat API call.
            RefreshVrcPlatformCache();
            ThrowIfImmediateAbort(token);

            AvatarUploadRegistryEntry? entry;
            try
            {
                var registry = AvatarUploadRegistryStore.EnsureRegistry();
                entry = registry?.entries?.FirstOrDefault(e => e != null && e.id == entryId);
            }
            catch (Exception ex)
            {
                result.message = "Failed to read the avatar registry: " + GetErrorMessage(ex);
                return result;
            }

            if (entry == null)
            {
                result.message = "Avatar registry entry was not found. It may have been removed.";
                return result;
            }

            UploadScope? scope = null;
            string? tempThumbnailPath = null;
            try
            {
                scope = UploadScope.Create(entry);
                var settings = scope.Settings;
                var avatarObject = scope.AvatarObject;
                var pm = scope.AvatarPipelineManager;

                var avatarName = string.IsNullOrWhiteSpace(settings.avatarName)
                    ? avatarObject.name
                    : settings.avatarName.Trim();
                result.avatarName = avatarName;
                _currentAvatarName = avatarName;

                if (!SupportsPlatform(settings, platform))
                {
                    result.success = false;
                    result.skipped = true;
                    result.message = PlatformNotSupportedMessage(GetPlatformDisplayName(platform));
                    return result;
                }

                var description = settings.description ?? string.Empty;
                var tags = AvatarUploaderMetadata.BuildVrchatTags(settings);
                var uploadTags = new List<string>(tags);
                var releaseStatus = AvatarUploaderMetadata.GetReleaseStatus(settings.visibility);
                var primaryStyle = string.IsNullOrWhiteSpace(settings.primaryStyleId) ? null : settings.primaryStyleId.Trim();
                var secondaryStyle = string.IsNullOrWhiteSpace(settings.secondaryStyleId) ? null : settings.secondaryStyleId.Trim();
                var platformName = GetPlatformDisplayName(platform);

                ThrowIfImmediateAbort(token);

                if (_state != null && _state.autoCaptureThumbnail && settings.ResolveThumbnailCamera() != null &&
                    !WasAutoCaptureAttempted(entryId))
                {
                    _currentMessage = $"Capturing thumbnail for {avatarName}...";
                    NotifyChanged();
                    var captured = false;
                    try
                    {
                        captured = AvatarUploadThumbnailUtility.CaptureFromScene(settings);
                    }
                    catch (Exception ex)
                    {
                        Utils.LogWarning(LogPrefix,
                            $"Auto-capture thumbnail failed for '{avatarName}': {ex.Message}");
                    }

                    if (captured)
                    {
                        scope.MarkTargetSceneNeedsSave();
                    }
                    else
                    {
                        Utils.LogWarning(LogPrefix,
                            $"Auto-capture thumbnail failed for '{avatarName}'; continuing with the existing thumbnail.");
                    }

                    MarkAutoCaptureAttempted(entryId);
                    ThrowIfImmediateAbort(token);
                }

                try
                {
                    // The utility logs its own warnings on real failures; false also means "already unique" or
                    // "no thumbnail", which is not an error here.
                    if (AvatarUploadThumbnailUtility.EnsureUniqueThumbnailAsset(settings))
                        scope.MarkTargetSceneNeedsSave();
                }
                catch (Exception ex)
                {
                    Utils.LogWarning(LogPrefix,
                        $"Failed to ensure a unique thumbnail asset for '{avatarName}': {ex.Message}");
                }

                _currentMessage = $"Preparing thumbnail for {avatarName}...";
                NotifyChanged();
                tempThumbnailPath = AvatarUploadThumbnailUtility.PrepareCroppedThumbnailForUpload(settings);
                var hasThumbnail = !string.IsNullOrWhiteSpace(tempThumbnailPath) && File.Exists(tempThumbnailPath);
                if (!hasThumbnail && !string.IsNullOrWhiteSpace(tempThumbnailPath))
                    Utils.LogWarning(LogPrefix, $"Thumbnail file was not produced for '{avatarName}': {tempThumbnailPath}");

                var blueprintId = pm.blueprintId ?? string.Empty;
                var isNewRecord = string.IsNullOrWhiteSpace(blueprintId);
                VRCAvatar vrcAvatar = default;

                if (isNewRecord)
                {
                    if (!hasThumbnail)
                    {
                        result.message = "A thumbnail image is required when uploading a new avatar.";
                        return result;
                    }

                    ThrowIfImmediateAbort(token);
                    _currentMessage = $"Creating VRChat avatar record for {avatarName}...";
                    NotifyChanged();
                    var createInfo = new VRCAvatar
                    {
                        Name = avatarName,
                        Description = description,
                        Tags = new List<string>(tags),
                        ReleaseStatus = releaseStatus
                    };
                    vrcAvatar = await VRCApi.CreateAvatarRecord(createInfo, cancellationToken: token);
                    ThrowIfImmediateAbort(token);
                    if (string.IsNullOrWhiteSpace(vrcAvatar.ID))
                    {
                        result.message = "VRChat did not return an avatar ID for the new avatar record.";
                        return result;
                    }

                    blueprintId = vrcAvatar.ID;
                    pm.blueprintId = blueprintId;
                    EditorUtility.SetDirty(pm);
                    result.blueprintId = blueprintId;
                    PersistBlueprintIdSafe(scope, blueprintId);
                }
                else
                {
                    ThrowIfImmediateAbort(token);
                    _currentMessage = $"Checking VRChat avatar record for {avatarName}...";
                    NotifyChanged();
                    VRCAvatar existing = default;
                    var found = false;
                    try
                    {
                        existing = await VRCApi.GetAvatar(blueprintId, true, token);
                        found = !string.IsNullOrWhiteSpace(existing.ID);
                    }
                    catch (ApiErrorException ex) when (ex.StatusCode == HttpStatusCode.NotFound)
                    {
                        found = false;
                    }
                    ThrowIfImmediateAbort(token);

                    if (!found)
                    {
                        if (!hasThumbnail)
                        {
                            result.message =
                                $"The VRChat avatar record '{blueprintId}' was not found, and a thumbnail image is required to create a new avatar.";
                            return result;
                        }

                        _currentMessage = $"Avatar record was not found; creating a new record for {avatarName}...";
                        NotifyChanged();
                        var createInfo = new VRCAvatar
                        {
                            Name = avatarName,
                            Description = description,
                            Tags = new List<string>(tags),
                            ReleaseStatus = releaseStatus
                        };
                        vrcAvatar = await VRCApi.CreateAvatarRecord(createInfo, cancellationToken: token);
                        ThrowIfImmediateAbort(token);
                        if (string.IsNullOrWhiteSpace(vrcAvatar.ID))
                        {
                            result.message = "VRChat did not return an avatar ID for the new avatar record.";
                            return result;
                        }

                        blueprintId = vrcAvatar.ID;
                        pm.blueprintId = blueprintId;
                        EditorUtility.SetDirty(pm);
                        result.blueprintId = blueprintId;
                        PersistBlueprintIdSafe(scope, blueprintId);
                    }
                    else
                    {
                        var currentUser = APIUser.CurrentUser;
                        if (currentUser == null || existing.AuthorId != currentUser.id)
                        {
                            result.message =
                                "This avatar belongs to a different VRChat user. Clear the blueprint ID in the PipelineManager to upload it as a new avatar.";
                            return result;
                        }

                        uploadTags = MergeServerManagedTags(existing.Tags, tags);
                        vrcAvatar = existing;
                    }
                }

                ThrowIfImmediateAbort(token);

                vrcAvatar.ID = blueprintId;
                vrcAvatar.Name = avatarName;
                vrcAvatar.Description = description;
                vrcAvatar.Tags = new List<string>(uploadTags);
                vrcAvatar.ReleaseStatus = releaseStatus;
                vrcAvatar.Styles = new VRCAvatar.AvatarStyles { Primary = primaryStyle, Secondary = secondaryStyle };

                _currentMessage = $"Confirming copyright agreement for {avatarName}...";
                NotifyChanged();
                ThrowIfImmediateAbort(token);
                await EnsureCopyrightAgreementAsync(blueprintId);
                ThrowIfImmediateAbort(token);

                _currentMessage = $"Building {avatarName} for {platformName}...";
                NotifyChanged();
                scope.RemoveUploadSettingsFromBuildTarget();
                ThrowIfImmediateAbort(token);
                var bundlePath = await BuildAvatarAsync(builder, scope, pm, token);
                // Let an in-progress SDK build finish, then stop before starting any upload.
                ThrowIfImmediateAbort(token);

                if (hasThumbnail)
                {
                    _currentMessage = $"Uploading thumbnail for {avatarName}...";
                    NotifyChanged();
                    ThrowIfImmediateAbort(token);
                    try
                    {
                        vrcAvatar = await WithUploadRetryAsync(
                            () => VRCApi.UpdateAvatarImage(blueprintId, vrcAvatar, tempThumbnailPath!, cancellationToken: token),
                            "Thumbnail upload",
                            token);
                    }
                    catch (UploadException ex) when (ex.Message == "This file was already uploaded")
                    {
                        Utils.Log(LogPrefix, $"Thumbnail for '{avatarName}' is already uploaded; skipping.");
                    }
                    ThrowIfImmediateAbort(token);
                }

                _currentMessage = $"Uploading avatar bundle for {avatarName} to {platformName}...";
                NotifyChanged();
                ThrowIfImmediateAbort(token);
                try
                {
                    vrcAvatar = await WithUploadRetryAsync(
                        () => VRCApi.UpdateAvatarBundle(blueprintId, vrcAvatar, bundlePath, cancellationToken: token),
                        "Bundle upload",
                        token);
                }
                catch (UploadException ex) when (ex.Message == "This file was already uploaded")
                {
                    Utils.Log(LogPrefix, $"Avatar bundle for '{avatarName}' is already uploaded; skipping.");
                }
                ThrowIfImmediateAbort(token);

                _currentMessage = $"Updating avatar metadata for {avatarName}...";
                NotifyChanged();
                vrcAvatar.ID = blueprintId;
                vrcAvatar.Name = avatarName;
                vrcAvatar.Description = description;
                vrcAvatar.Tags = new List<string>(uploadTags);
                vrcAvatar.ReleaseStatus = releaseStatus;
                vrcAvatar.Styles = new VRCAvatar.AvatarStyles { Primary = primaryStyle, Secondary = secondaryStyle };
                ThrowIfImmediateAbort(token);
                await WithUploadRetryAsync(
                    () => VRCApi.UpdateAvatarInfo(blueprintId, vrcAvatar, token),
                    "Avatar metadata update",
                    token);

                // The final metadata call succeeded; let this job finish as successful and stop before the next job.
                scope.RefreshSourceRegistry();
                result.success = true;
                result.skipped = false;
                result.blueprintId = blueprintId;
                result.message = $"Uploaded to {platformName}.";
                return result;
            }
            catch (OperationCanceledException)
            {
                throw;
            }
            catch (Exception ex)
            {
                var message = GetErrorMessage(ex);
                Utils.LogWarning(LogPrefix, $"Upload failed for '{result.avatarName}' on {GetPlatformDisplayName(platform)}: {message}");
                result.success = false;
                result.skipped = false;
                result.message = message;
                return result;
            }
            finally
            {
                DeleteTempFile(tempThumbnailPath);
                if (scope != null)
                {
                    try { scope.Dispose(); }
                    catch (Exception ex) { Utils.LogWarning(LogPrefix, "Failed to clean up the upload target: " + ex.Message); }
                }
            }
        }

        private static async UniTask<string> BuildAvatarAsync(
            IVRCSdkAvatarBuilderApi builder,
            UploadScope scope,
            PipelineManager pipelineManager,
            CancellationToken token)
        {
            ThrowIfImmediateAbort(token);
            if (builder == null) throw new BuilderException("VRChat SDK avatar builder is not available.");
            if (builder.UploadState == SdkUploadState.Uploading)
                throw new UploadException("Another VRChat SDK upload is currently in progress.");
            if (builder.BuildState == SdkBuildState.Building)
                throw new BuilderException("Another VRChat SDK build is currently in progress.");

            var blueprintId = pipelineManager.blueprintId;
            scope.RemoveUploadSettingsFromBuildTarget();
            string bundlePath;
            using (new SetBlueprintIdEveryFrame(pipelineManager, blueprintId, scope.MarkTargetSceneNeedsSave))
            {
                VRC_SdkBuilder.ActiveBuildType = VRC_SdkBuilder.BuildType.Publish;
                try
                {
                    bundlePath = await builder.Build(scope.AvatarObject);
                }
                finally
                {
                    VRC_SdkBuilder.ActiveBuildType = VRC_SdkBuilder.BuildType.None;
                }
            }

            if (string.IsNullOrWhiteSpace(bundlePath) || !File.Exists(bundlePath))
                throw new BuilderException("Avatar build failed: the asset bundle was not produced.");
            return bundlePath;
        }

        private static void PersistBlueprintIdSafe(UploadScope scope, string blueprintId)
        {
            try
            {
                scope.PersistBlueprintId(blueprintId);
            }
            catch (Exception ex)
            {
                Utils.LogWarning(LogPrefix, "Failed to persist blueprint ID to the avatar source: " + ex.Message);
            }
        }

        private static string GetCachedAvatarName(string entryId)
        {
            try
            {
                var registry = AvatarUploadRegistryStore.EnsureRegistry();
                var entry = registry?.entries?.FirstOrDefault(e => e != null && e.id == entryId);
                if (entry != null && !string.IsNullOrWhiteSpace(entry.cachedAvatarName))
                    return entry.cachedAvatarName;
            }
            catch (Exception) { }
            return entryId;
        }

        private static void DeleteTempFile(string? path)
        {
            if (string.IsNullOrWhiteSpace(path)) return;
            try
            {
                var normalized = path!.Replace('\\', '/');
                if (normalized.StartsWith("Assets/", StringComparison.OrdinalIgnoreCase))
                {
                    AssetDatabase.DeleteAsset(normalized);
                }
                else if (File.Exists(path))
                {
                    File.Delete(path);
                }
            }
            catch (Exception ex)
            {
                Utils.LogWarning(LogPrefix, "Failed to delete temporary thumbnail file: " + ex.Message);
            }
        }



        private static async UniTask<T> WithUploadRetryAsync<T>(
            Func<Task<T>> action,
            string operation,
            CancellationToken token)
        {
            // When deferred retries are enabled, each job is attempted once per pass/round and failures are queued
            // for a later retry round instead of retrying the API operation immediately.
            var deferred = _state != null && _state.deferFailedRetries;
            var maxRetries = _state != null && !deferred ? Math.Max(0, _state.retryCount) : 0;
            var retryDelay = _state != null ? Math.Max(0, _state.delayMilliseconds) : 0;

            for (var attempt = 0; ; attempt++)
            {
                ThrowIfImmediateAbort(token);
                try
                {
                    return await action();
                }
                catch (OperationCanceledException)
                {
                    throw;
                }
                catch (Exception ex) when (attempt < maxRetries && IsRetryableUploadException(ex, token))
                {
                    Utils.LogWarning(LogPrefix,
                        $"{operation} failed (attempt {attempt + 1}/{maxRetries + 1}), retrying: {GetErrorMessage(ex)}");
                    ThrowIfImmediateAbort(token);
                    if (retryDelay > 0) await DelayWithAbortAsync(retryDelay, token);
                    ThrowIfImmediateAbort(token);
                }
            }
        }

        private static bool IsRetryableUploadException(Exception ex, CancellationToken token)
        {
            switch (ex)
            {
                case OperationCanceledException _:
                    return !token.IsCancellationRequested && !_abortImmediate;
                case OwnershipException _:
                case BuilderException _:
                case BuildBlockedException _:
                case ValidationException _:
                case CopyrightOwnershipAgreementException _:
                case ApiModeratedException _:
                    return false;
                case ApiErrorException apiError:
                    return IsTransientStatusCode(apiError.StatusCode);
                case RequestFailedException requestFailed:
                    return requestFailed.StatusCode == 0 || IsTransientStatusCode(requestFailed.StatusCode);
                case UploadException uploadException:
                    if (uploadException.Message == "This file was already uploaded") return false;
                    if (uploadException.InnerException != null)
                        return IsRetryableUploadException(uploadException.InnerException, token);
                    return true;
                case HttpRequestException _:
                case IOException _:
                case TimeoutException _:
                    return true;
                default:
                    return false;
            }
        }

        private static bool IsTransientStatusCode(HttpStatusCode code)
        {
            var value = (int)code;
            if (value == 0) return true;
            if (value == 408 || value == 425 || value == 429) return true;
            return value >= 500 && value <= 599;
        }

        private static string GetErrorMessage(Exception ex)
        {
            if (ex == null) return "Unknown error.";
            if (ex is ApiErrorException apiError)
            {
                var status = (int)apiError.StatusCode;
                var apiMessage = string.IsNullOrWhiteSpace(apiError.ErrorMessage) ? apiError.Message : apiError.ErrorMessage;
                return status > 0 ? $"VRChat API error ({status}): {apiMessage}" : "VRChat API error: " + apiMessage;
            }

            var message = ex.Message ?? ex.GetType().Name;
            if (ex is ValidationException validation && validation.Errors != null && validation.Errors.Count > 0)
            {
                message += ": " + string.Join("; ", validation.Errors);
            }
            else if (ex.InnerException != null &&
                     !string.IsNullOrWhiteSpace(ex.InnerException.Message) &&
                     !message.Contains(ex.InnerException.Message))
            {
                message += " (" + ex.InnerException.Message + ")";
            }

            return string.IsNullOrWhiteSpace(message) ? ex.GetType().Name : message;
        }

        #endregion
    }
}
#endif
