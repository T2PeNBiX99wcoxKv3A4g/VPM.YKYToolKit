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
        #region VRChat SDK readiness

        private static async UniTask<string?> EnsureSdkReadyAsync(CancellationToken token)
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode)
                return "Cannot upload avatars while in Play Mode. Exit Play Mode and try again.";

            try
            {
                if (!ConfigManager.RemoteConfig.IsInitialized())
                {
                    API.SetOnlineMode(true);
                    ConfigManager.RemoteConfig.Init();
                }
            }
            catch (Exception ex)
            {
                Utils.LogWarning(LogPrefix, "Failed to initialize VRChat remote config: " + ex.Message);
            }

            try
            {
                if (!APIUser.IsLoggedIn)
                {
                    if (!ApiCredentials.Load())
                        return "Not logged in to VRChat SDK. Sign in from the VRChat SDK control panel and try again.";
                    var fetchError = await FetchCurrentUserAsync(token);
                    if (!string.IsNullOrEmpty(fetchError)) return fetchError;
                }
                else if (APIUser.CurrentUser == null)
                {
                    var fetchError = await FetchCurrentUserAsync(token);
                    if (!string.IsNullOrEmpty(fetchError)) return fetchError;
                }

                if (!APIUser.IsLoggedIn || APIUser.CurrentUser == null)
                    return "Not logged in to VRChat SDK. Sign in from the VRChat SDK control panel and try again.";

                if (!APIUser.CurrentUser.canPublishAvatars)
                    return "The current VRChat user does not have permission to upload avatars.";
            }
            catch (OperationCanceledException)
            {
                throw;
            }
            catch (Exception ex)
            {
                return "Failed to sign in to VRChat SDK: " + ex.Message;
            }

            try
            {
                if (VRCSdkControlPanel.window == null)
                {
                    EditorWindow.GetWindow(typeof(VRCSdkControlPanel));
                }
            }
            catch (Exception ex)
            {
                return "Failed to open the VRChat SDK control panel: " + ex.Message;
            }

            var deadline = DateTime.UtcNow.AddSeconds(MaxSdkReadyWaitSeconds);
            while (true)
            {
                ThrowIfImmediateAbort(token);

                IVRCSdkAvatarBuilderApi? builder = null;
                try
                {
                    if (VRCSdkControlPanel.window != null &&
                        VRCSdkControlPanel.TryGetBuilder<IVRCSdkAvatarBuilderApi>(out var candidate) &&
                        candidate != null)
                    {
                        builder = candidate;
                    }
                }
                catch (Exception ex)
                {
                    Utils.LogWarning(LogPrefix, "Waiting for the VRChat SDK avatar builder: " + ex.Message);
                }

                if (builder != null &&
                    builder.UploadState != SdkUploadState.Uploading &&
                    builder.BuildState != SdkBuildState.Building)
                {
                    _activeBuilder = builder;
                    return null;
                }

                if (DateTime.UtcNow >= deadline)
                {
                    return builder != null
                        ? "Another VRChat SDK build or upload is currently in progress."
                        : "VRChat SDK avatar builder is not available. Open the VRChat SDK control panel and try again.";
                }

                await UniTask.Delay(100, DelayType.Realtime, PlayerLoopTiming.Update, token);
            }
        }

        private static async UniTask<string?> FetchCurrentUserAsync(CancellationToken token)
        {
            var tcs = new TaskCompletionSource<bool>();
            try
            {
                APIUser.InitialFetchCurrentUser(
                    _ => tcs.TrySetResult(true),
                    error => tcs.TrySetException(new Exception(error?.Error ?? "Unknown error")));
            }
            catch (Exception ex)
            {
                return "Failed to load VRChat user information: " + ex.Message;
            }

            using (var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(token))
            {
                timeoutCts.CancelAfter(TimeSpan.FromSeconds(MaxSdkReadyWaitSeconds));
                using (timeoutCts.Token.Register(() => tcs.TrySetCanceled(timeoutCts.Token)))
                {
                    try
                    {
                        await tcs.Task;
                    }
                    catch (OperationCanceledException)
                    {
                        if (token.IsCancellationRequested || _abortImmediate) throw;
                        return "Timed out while loading VRChat user information.";
                    }
                    catch (Exception ex)
                    {
                        return "Failed to load VRChat user information: " + ex.Message;
                    }
                }
            }

            return null;
        }

        private static async UniTask EnsureCopyrightAgreementAsync(string blueprintId)
        {
            if (string.IsNullOrWhiteSpace(blueprintId)) return;

            const string agreementCode = "content.copyright.owned";
            const int agreementVersion = 1;

            var check = await VRCApi.CheckContentUploadConsent(new VRCAgreementCheckRequest
            {
                AgreementCode = agreementCode,
                ContentId = blueprintId,
                Version = agreementVersion
            });

            if (!check.Agreed)
            {
                await VRCApi.ContentUploadConsent(new VRCAgreement
                {
                    AgreementCode = agreementCode,
                    AgreementFulltext = VRCCopyrightAgreement.AgreementText,
                    ContentId = blueprintId,
                    Version = agreementVersion
                });
            }

            try
            {
                const string key = "VRCSdkControlPanel.CopyrightAgreement.ContentList";
                var text = SessionState.GetString(key, "");
                var list = string.IsNullOrEmpty(text) ? new List<string>() : text.Split(';').ToList();
                if (!list.Contains(blueprintId))
                {
                    list.Add(blueprintId);
                    SessionState.SetString(key, string.Join(";", list));
                }
            }
            catch (Exception) { }
        }

        #endregion
    }
}
#endif
