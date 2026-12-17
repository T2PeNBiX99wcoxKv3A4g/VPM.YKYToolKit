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
using io.github.ykysnk.utils;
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
using Object = UnityEngine.Object;

namespace io.github.ykysnk.ykyToolkit.Editor
{
    internal enum AvatarUploadPlatform
    {
        Windows = 0,
        Android = 1,
        iOS = 2
    }

    internal enum AvatarBatchUploadStatus
    {
        Idle,
        Running,
        Cancelling,
        Completed,
        Failed
    }

    [Serializable]
    internal sealed class AvatarUploadItemResult
    {
        public string entryId = "";
        public string avatarName = "";
        public AvatarUploadPlatform platform;
        public bool success;
        public bool skipped;
        public string message = "";
        public string blueprintId = "";
    }

    internal sealed class AvatarBatchUploadOptions
    {
        public List<string> entryIds = new();
        public List<AvatarUploadPlatform> platforms = new();
        public bool continueUploadOnError = true;
        public bool rollbackPlatform = true;
        public int retryCount = 2;
        public int delayMilliseconds = 1000;
        [NonSerialized] public string? originalBuildTargetHint;
    }

    /// <summary>
    ///     Cross-scene, cross-platform avatar upload engine. Uploads the selected registry entries through the VRChat
    ///     SDK avatar builder, persists blueprint IDs back to the source prefab or scene, and keeps its queue in
    ///     SessionState so a build target switch (domain reload) resumes automatically where it left off.
    /// </summary>
    [InitializeOnLoad]
    internal static class AvatarBatchUploadService
    {
        private const string LogPrefix = "AvatarBatchUpload";
        private const string SessionKey = "io.github.ykysnk.yky-toolkit.avatar-batch-upload.pending";
        private const int StateVersion = 1;
        private const int PhaseUpload = 0;
        private const int PhaseRollback = 1;
        private const int MaxRollbackAttempts = 2;
        private const int MaxSdkReadyWaitSeconds = 30;
        private static readonly TimeSpan StaleStateTimeout = TimeSpan.FromHours(12);
        private static readonly string TempSceneFolder = AvatarUploadRegistry.FolderPath + "/Temp";

        private static readonly int MainThreadId;
        private static bool _active;
        private static bool _taskRunning;
        private static bool _suspendedForSwitch;
        private static long _runId;
        private static AvatarBatchUploadStatus _status = AvatarBatchUploadStatus.Idle;
        private static string _currentMessage = "";
        private static string _currentAvatarName = "";
        private static string _currentPlatformDisplayName = "";
        private static int _completedCount;
        private static int _totalCount;
        private static List<AvatarUploadItemResult> _results = new();
        private static PendingState? _state;
        private static CancellationTokenSource? _cts;
        private static IVRCSdkAvatarBuilderApi? _activeBuilder;
        private static Func<BuildTarget, bool>? _isPlatformSupportLoaded;
        private static FieldInfo? _vrcPlatformField;
        private static bool _vrcPlatformWarningLogged;

        static AvatarBatchUploadService()
        {
            MainThreadId = Thread.CurrentThread.ManagedThreadId;
            EditorApplication.delayCall += ResumePendingIfAny;
        }

        internal static bool IsUploading => _active || _taskRunning;
        internal static AvatarBatchUploadStatus Status => _status;
        internal static string CurrentMessage => _currentMessage;
        internal static string CurrentAvatarName => _currentAvatarName;
        internal static string CurrentPlatformDisplayName => _currentPlatformDisplayName;
        internal static int CompletedCount => _completedCount;
        internal static int TotalCount => _totalCount;
        internal static float Progress => _totalCount <= 0 ? 0f : Mathf.Clamp01((float)_completedCount / _totalCount);
        internal static IReadOnlyList<AvatarUploadItemResult> Results => _results;
        internal static event Action? Changed;

        internal static bool IsLoggedIn
        {
            get
            {
                try { return APIUser.IsLoggedIn; }
                catch (Exception) { return false; }
            }
        }

        internal static bool IsControlPanelOpen
        {
            get
            {
                try { return VRCSdkControlPanel.window != null; }
                catch (Exception) { return false; }
            }
        }

        internal static string ActiveBuildTargetPlatformName
        {
            get
            {
                try
                {
                    var platform = GetActivePlatform();
                    return platform.HasValue ? GetPlatformDisplayName(platform.Value) : "Other";
                }
                catch (Exception) { return "Other"; }
            }
        }

        #region Public control API

        internal static void Start(AvatarBatchUploadOptions options)
        {
            if (options == null)
            {
                Utils.LogError(LogPrefix, "Cannot start upload: options are null.");
                return;
            }

            if (IsUploading)
            {
                Utils.LogError(LogPrefix, "Cannot start upload: an upload is already in progress.");
                return;
            }

            var entryIds = new List<string>();
            if (options.entryIds != null)
            {
                foreach (var id in options.entryIds)
                {
                    if (string.IsNullOrWhiteSpace(id)) continue;
                    var trimmed = id.Trim();
                    if (!entryIds.Contains(trimmed)) entryIds.Add(trimmed);
                }
            }

            var platforms = new List<AvatarUploadPlatform>();
            if (options.platforms != null)
            {
                foreach (var platform in options.platforms)
                {
                    switch (platform)
                    {
                        case AvatarUploadPlatform.Windows:
                        case AvatarUploadPlatform.Android:
                        case AvatarUploadPlatform.iOS:
                            if (!platforms.Contains(platform)) platforms.Add(platform);
                            break;
                    }
                }
            }

            ClearPendingSessionState();
            _state = null;
            _activeBuilder = null;
            _suspendedForSwitch = false;
            _currentAvatarName = "";
            _currentPlatformDisplayName = "";
            _results = new List<AvatarUploadItemResult>();
            _completedCount = 0;

            var activePlatform = GetActivePlatform();
            CleanupOrphanedTempScenes();

            if (entryIds.Count == 0 || platforms.Count == 0)
            {
                _totalCount = 0;
                ResetInactiveState();
                _status = AvatarBatchUploadStatus.Failed;
                _currentMessage = entryIds.Count == 0
                    ? "No avatars selected for upload."
                    : "No platforms selected for upload.";
                NotifyChanged();
                return;
            }

            try { _cts?.Dispose(); }
            catch (Exception) { }
            _cts = new CancellationTokenSource();

            _totalCount = entryIds.Count * platforms.Count;
            RefreshVrcPlatformCache();

            var currentTarget = EditorUserBuildSettings.activeBuildTarget;
            var currentGroup = EditorUserBuildSettings.selectedBuildTargetGroup;
            var targetGroup = BuildPipeline.GetBuildTargetGroup(currentTarget);
            if (targetGroup == BuildTargetGroup.Unknown) targetGroup = currentGroup;

            if (activePlatform.HasValue)
            {
                var index = platforms.IndexOf(activePlatform.Value);
                if (index > 0)
                {
                    // Start with the active platform, then process the remaining platforms in their selected order.
                    platforms = platforms.Skip(index).Concat(platforms.Take(index)).ToList();
                }
            }

            var state = new PendingState
            {
                version = StateVersion,
                entryIds = entryIds,
                platforms = platforms.Select(p => (int)p).ToList(),
                continueUploadOnError = options.continueUploadOnError,
                rollbackPlatform = options.rollbackPlatform,
                retryCount = Math.Max(0, options.retryCount),
                delayMilliseconds = Math.Max(0, options.delayMilliseconds),
                originalBuildTarget = (int)currentTarget,
                originalBuildTargetGroup = (int)targetGroup,
                hasOriginalTarget = true,
                phase = PhaseUpload,
                currentPlatformIndex = 0,
                currentEntryIndex = 0,
                results = _results,
                rollbackAttempts = 0,
                finalStatus = (int)AvatarBatchUploadStatus.Completed,
                finalMessage = "",
                createdAtUtcTicks = DateTime.UtcNow.Ticks,
                updatedAtUtcTicks = DateTime.UtcNow.Ticks
            };
            _state = state;
            options.originalBuildTargetHint = GetPlatformDisplayNameFromTarget(currentTarget);

            _currentPlatformDisplayName = GetPlatformDisplayName(platforms[0]);
            _currentMessage = "Starting upload...";
            _status = AvatarBatchUploadStatus.Running;
            _active = true;
            SaveState();
            NotifyChanged();
            LaunchRun();
        }

        internal static void Cancel()
        {
            if (!_active) return;
            if (_status == AvatarBatchUploadStatus.Cancelling) return;

            _status = AvatarBatchUploadStatus.Cancelling;
            _currentMessage = "Cancelling upload...";
            NotifyChanged();

            try { _cts?.Cancel(); }
            catch (Exception) { }

            if (_taskRunning || !_suspendedForSwitch) return;

            // Suspended while Unity switches the active build target; no async task is running to observe the
            // cancellation, so finalize here. If a platform rollback is needed it is persisted and completes after
            // the pending domain reload.
            if (_state == null)
            {
                Complete(AvatarBatchUploadStatus.Completed, "Upload cancelled.", true);
                return;
            }

            if (_state.phase == PhaseRollback)
            {
                // Already restoring the build target; let the pending resume complete normally.
                return;
            }

            MarkAllRemainingSkipped("Cancelled.", true);
            _state.finalStatus = (int)AvatarBatchUploadStatus.Completed;
            _state.finalMessage = BuildCompletionMessage("Upload cancelled");
            _state.rollbackAttempts = 0;

            var rollbackNeeded = NeedsRollback();
            if (!rollbackNeeded && _state.rollbackPlatform && _state.hasOriginalTarget &&
                _state.currentPlatformIndex >= 0 && _state.currentPlatformIndex < _state.platforms.Count)
            {
                // A build target switch is already in flight; the requested target is still pending.
                var pendingTarget = GetBuildTarget((AvatarUploadPlatform)_state.platforms[_state.currentPlatformIndex]);
                rollbackNeeded = pendingTarget != (BuildTarget)_state.originalBuildTarget;
            }

            if (rollbackNeeded)
            {
                _state.phase = PhaseRollback;
                SaveState();
            }
            else
            {
                Complete(AvatarBatchUploadStatus.Completed, _state.finalMessage, true);
            }
        }

        internal static bool PlatformSupported(AvatarUploadPlatform platform)
        {
            BuildTarget target;
            BuildTargetGroup group;
            try
            {
                target = GetBuildTarget(platform);
                group = GetBuildTargetGroup(platform);
            }
            catch (ArgumentOutOfRangeException)
            {
                return false;
            }

            try
            {
                if (_isPlatformSupportLoaded == null)
                {
                    var moduleManagerType = typeof(UnityEditor.Editor).Assembly.GetType("UnityEditor.Modules.ModuleManager");
                    var method = moduleManagerType?.GetMethod(
                        "IsPlatformSupportLoadedByBuildTarget",
                        BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic,
                        null,
                        new[] { typeof(BuildTarget) },
                        null);
                    if (method != null)
                    {
                        _isPlatformSupportLoaded = (Func<BuildTarget, bool>)Delegate.CreateDelegate(
                            typeof(Func<BuildTarget, bool>), method);
                    }
                }

                if (_isPlatformSupportLoaded != null) return _isPlatformSupportLoaded(target);
                return BuildPipeline.IsBuildTargetSupported(group, target);
            }
            catch (Exception ex)
            {
                Utils.LogWarning(LogPrefix, "Failed to check build support for " + GetPlatformDisplayName(platform) + ": " + ex.Message);
                try { return BuildPipeline.IsBuildTargetSupported(group, target); }
                catch (Exception) { return false; }
            }
        }

        #endregion

        #region Run loop and state machine

        private static void LaunchRun()
        {
            _runId++;
            _taskRunning = true;
            _ = RunSafelyAsync(_runId);
        }

        private static async Task RunSafelyAsync(long runId)
        {
            try
            {
                await RunAsync();
            }
            catch (Exception ex)
            {
                Utils.LogError(LogPrefix, "Fatal error in avatar batch upload: " + ex);
                try
                {
                    if (_runId != runId) return;
                    if (_state != null)
                    {
                        MarkAllRemainingSkipped("Upload failed: " + ex.Message, false);
                        await FinishWithRollbackAsync(AvatarBatchUploadStatus.Failed, "Upload failed: " + ex.Message);
                    }
                    else
                    {
                        Complete(AvatarBatchUploadStatus.Failed, "Upload failed: " + ex.Message, true);
                    }
                }
                catch (Exception inner)
                {
                    Utils.LogError(LogPrefix, "Failed to finalize avatar upload after an error: " + inner.Message);
                    if (_runId == runId) ForceResetToFailed("Upload failed: " + ex.Message);
                }
            }
            finally
            {
                if (_runId == runId) _taskRunning = false;
            }
        }

        private static async Task RunAsync()
        {
            var token = _cts?.Token ?? CancellationToken.None;
            try
            {
                if (_state == null) return;

                if (_state.phase == PhaseRollback)
                {
                    await ProcessRollbackAsync();
                    return;
                }

                _currentMessage = "Preparing VRChat SDK...";
                NotifyChanged();
                var readyError = await EnsureSdkReadyAsync(token);
                if (!string.IsNullOrEmpty(readyError))
                {
                    Utils.LogError(LogPrefix, readyError);
                    MarkAllRemainingSkipped(readyError!, false);
                    await FinishWithRollbackAsync(AvatarBatchUploadStatus.Failed, "Upload failed: " + readyError);
                    return;
                }

                var builder = _activeBuilder;
                if (builder == null)
                {
                    const string message = "VRChat SDK avatar builder is not available.";
                    MarkAllRemainingSkipped(message, false);
                    await FinishWithRollbackAsync(AvatarBatchUploadStatus.Failed, "Upload failed: " + message);
                    return;
                }

                while (_state != null && _state.phase == PhaseUpload)
                {
                    if (_state.currentPlatformIndex >= _state.platforms.Count)
                    {
                        await FinishWithRollbackAsync(
                            AvatarBatchUploadStatus.Completed,
                            BuildCompletionMessage("Upload finished"));
                        return;
                    }

                    token.ThrowIfCancellationRequested();

                    var platform = (AvatarUploadPlatform)_state.platforms[_state.currentPlatformIndex];
                    var platformName = GetPlatformDisplayName(platform);
                    var target = GetBuildTarget(platform);
                    _currentPlatformDisplayName = platformName;

                    if (!PlatformSupported(platform))
                    {
                        _currentMessage = $"Build support for {platformName} is not installed; skipping.";
                        MarkRemainingPlatformSkipped(platform, $"Build support for {platformName} is not installed.", true);
                        AdvancePlatform();
                        SaveState();
                        NotifyChanged();
                        continue;
                    }

                    if (EditorUserBuildSettings.activeBuildTarget != target)
                    {
                        _currentMessage = $"Switching build target to {platformName}...";
                        _currentAvatarName = "";
                        NotifyChanged();
                        SaveState();

                        if (!TrySwitchActiveBuildTarget(platform))
                        {
                            MarkRemainingPlatformSkipped(
                                platform,
                                $"Failed to switch the active build target to {platformName}.",
                                false);
                            AdvancePlatform();
                            SaveState();
                            NotifyChanged();
                            continue;
                        }

                        if (EditorUserBuildSettings.activeBuildTarget != target)
                        {
                            // The switch is asynchronous and triggers a domain reload. Pending state is persisted;
                            // InitializeOnLoad/IActiveBuildTargetChanged resumes after the reload.
                            _currentMessage = $"Waiting for Unity to switch the build target to {platformName}...";
                            _suspendedForSwitch = true;
                            SaveState();
                            NotifyChanged();
                            return;
                        }
                    }

                    // The active build target now matches the platform being uploaded. Clear VRC.Tools' cached
                    // platform string so VRCApi calls use the right platform even without a domain reload.
                    RefreshVrcPlatformCache();

                    if (_state.currentEntryIndex < 0) _state.currentEntryIndex = 0;
                    if (_state.currentEntryIndex >= _state.entryIds.Count)
                    {
                        AdvancePlatform();
                        SaveState();
                        continue;
                    }

                    _currentPlatformDisplayName = platformName;
                    while (_state.currentEntryIndex < _state.entryIds.Count)
                    {
                        token.ThrowIfCancellationRequested();

                        var entryId = _state.entryIds[_state.currentEntryIndex];
                        var cachedName = GetCachedAvatarName(entryId);
                        _currentAvatarName = cachedName;
                        _currentMessage = $"Uploading {cachedName} for {platformName}...";
                        NotifyChanged();

                        AvatarUploadItemResult result;
                        try
                        {
                            result = await UploadItemAsync(entryId, platform, builder, token);
                        }
                        catch (OperationCanceledException)
                        {
                            var cancelled = CreateSkippedResult(entryId, cachedName, platform, "Cancelled.", true);
                            AppendResultAndAdvance(cancelled);
                            SaveState();
                            NotifyChanged();
                            throw;
                        }
                        catch (Exception ex)
                        {
                            result = CreateSkippedResult(entryId, cachedName, platform, GetErrorMessage(ex), false);
                        }

                        if (token.IsCancellationRequested && !result.success)
                        {
                            result.skipped = true;
                            result.message = "Cancelled.";
                        }

                        AppendResultAndAdvance(result);
                        SaveState();
                        NotifyChanged();

                        if (token.IsCancellationRequested) throw new OperationCanceledException(token);

                        if (!result.success && !result.skipped && !_state.continueUploadOnError)
                        {
                            MarkAllRemainingSkipped("Skipped because a previous upload failed.", true);
                            SaveState();
                            await FinishWithRollbackAsync(
                                AvatarBatchUploadStatus.Failed,
                                BuildCompletionMessage("Upload stopped after an error"));
                            return;
                        }

                        if (_state.delayMilliseconds > 0 && _state.currentEntryIndex < _state.entryIds.Count)
                        {
                            await Task.Delay(_state.delayMilliseconds, token);
                        }
                    }

                    AdvancePlatform();
                    SaveState();
                }
            }
            catch (OperationCanceledException)
            {
                await HandleCancelledAsync();
            }
            catch (Exception ex)
            {
                await HandleUnexpectedErrorAsync(ex);
            }
        }

        private static async Task HandleCancelledAsync()
        {
            if (_state == null)
            {
                Complete(AvatarBatchUploadStatus.Completed, "Upload cancelled.", true);
                return;
            }

            MarkAllRemainingSkipped("Cancelled.", true);
            SaveState();
            await FinishWithRollbackAsync(AvatarBatchUploadStatus.Completed, BuildCompletionMessage("Upload cancelled"));
        }

        private static async Task HandleUnexpectedErrorAsync(Exception ex)
        {
            Utils.LogError(LogPrefix, "Unexpected error during avatar upload: " + ex);
            if (_state == null)
            {
                Complete(AvatarBatchUploadStatus.Failed, "Upload failed: " + ex.Message, true);
                return;
            }

            MarkAllRemainingSkipped("Upload failed: " + ex.Message, false);
            SaveState();
            await FinishWithRollbackAsync(AvatarBatchUploadStatus.Failed, "Upload failed: " + ex.Message);
        }

        private static async Task FinishWithRollbackAsync(AvatarBatchUploadStatus finalStatus, string finalMessage)
        {
            if (_state == null)
            {
                Complete(finalStatus, finalMessage, true);
                return;
            }

            _state.finalStatus = (int)finalStatus;
            _state.finalMessage = finalMessage ?? string.Empty;
            _state.updatedAtUtcTicks = DateTime.UtcNow.Ticks;
            if (NeedsRollback())
            {
                _state.phase = PhaseRollback;
                _state.rollbackAttempts = 0;
                SaveState();
                await ProcessRollbackAsync();
                return;
            }

            Complete(finalStatus, finalMessage, true);
        }

        private static Task ProcessRollbackAsync()
        {
            RefreshVrcPlatformCache();
            if (_state == null)
            {
                Complete(AvatarBatchUploadStatus.Completed, "", true);
                return Task.CompletedTask;
            }

            var finalStatus = (AvatarBatchUploadStatus)_state.finalStatus;
            var finalMessage = _state.finalMessage ?? string.Empty;
            var originalTarget = (BuildTarget)_state.originalBuildTarget;

            _currentAvatarName = "";
            _currentPlatformDisplayName = "";
            _currentMessage = "Restoring original build target...";
            NotifyChanged();

            if (!_state.hasOriginalTarget || EditorUserBuildSettings.activeBuildTarget == originalTarget)
            {
                Complete(finalStatus, finalMessage, true);
                return Task.CompletedTask;
            }

            if (_state.rollbackAttempts >= MaxRollbackAttempts)
            {
                Utils.LogWarning(LogPrefix, "Could not restore the original build target.");
                Complete(finalStatus, AppendMessage(finalMessage, "Could not restore the original build target."), true);
                return Task.CompletedTask;
            }

            _state.rollbackAttempts++;
            SaveState();

            var originalGroup = (BuildTargetGroup)_state.originalBuildTargetGroup;
            if (originalGroup == BuildTargetGroup.Unknown)
                originalGroup = BuildPipeline.GetBuildTargetGroup(originalTarget);

            bool switching;
            try
            {
                switching = EditorUserBuildSettings.SwitchActiveBuildTargetAsync(originalGroup, originalTarget);
            }
            catch (Exception ex)
            {
                Utils.LogWarning(LogPrefix, "Failed to restore the original build target: " + ex.Message);
                switching = false;
            }

            if (!switching)
            {
                Complete(finalStatus, AppendMessage(finalMessage, "Could not restore the original build target."), true);
                return Task.CompletedTask;
            }

            if (EditorUserBuildSettings.activeBuildTarget != originalTarget)
            {
                _suspendedForSwitch = true;
                SaveState();
                return Task.CompletedTask;
            }

            Complete(finalStatus, finalMessage, true);
            return Task.CompletedTask;
        }

        private static bool NeedsRollback()
        {
            if (_state == null || !_state.rollbackPlatform || !_state.hasOriginalTarget) return false;
            try
            {
                return EditorUserBuildSettings.activeBuildTarget != (BuildTarget)_state.originalBuildTarget;
            }
            catch (Exception)
            {
                return false;
            }
        }

        private static void Complete(AvatarBatchUploadStatus status, string message, bool clearPending)
        {
            RefreshVrcPlatformCache();
            _status = status;
            _currentMessage = message ?? string.Empty;
            _currentAvatarName = "";
            _currentPlatformDisplayName = "";
            _active = false;
            _suspendedForSwitch = false;
            _taskRunning = false;
            _activeBuilder = null;
            if (clearPending)
            {
                ClearPendingSessionState();
                _state = null;
            }

            try { _cts?.Dispose(); }
            catch (Exception) { }
            _cts = null;
            NotifyChanged();
        }

        private static void ForceResetToFailed(string message)
        {
            _active = false;
            _taskRunning = false;
            _suspendedForSwitch = false;
            _activeBuilder = null;
            _state = null;
            ClearPendingSessionState();
            try { _cts?.Dispose(); }
            catch (Exception) { }
            _cts = null;
            _status = AvatarBatchUploadStatus.Failed;
            _currentMessage = message ?? "Upload failed.";
            _currentAvatarName = "";
            _currentPlatformDisplayName = "";
            NotifyChanged();
        }

        private static void ResetInactiveState()
        {
            _active = false;
            _taskRunning = false;
            _suspendedForSwitch = false;
            _activeBuilder = null;
            _state = null;
            _currentAvatarName = "";
            _currentPlatformDisplayName = "";
            ClearPendingSessionState();
            try { _cts?.Dispose(); }
            catch (Exception) { }
            _cts = null;
        }

        private static void AdvancePlatform()
        {
            if (_state == null) return;
            _state.currentPlatformIndex++;
            _state.currentEntryIndex = 0;
        }

        private static void AppendResultAndAdvance(AvatarUploadItemResult result)
        {
            _results.Add(result);
            _completedCount = _results.Count;
            if (_state != null)
            {
                _state.results = _results;
                _state.currentEntryIndex++;
            }
        }

        private static void MarkRemainingPlatformSkipped(AvatarUploadPlatform platform, string message, bool skipped)
        {
            if (_state == null) return;
            for (var i = _state.currentEntryIndex; i < _state.entryIds.Count; i++)
            {
                var id = _state.entryIds[i];
                if (ContainsResult(platform, id)) continue;
                _results.Add(CreateSkippedResult(id, GetCachedAvatarName(id), platform, message, skipped));
            }
            _completedCount = _results.Count;
            _state.results = _results;
        }

        private static void MarkAllRemainingSkipped(string message, bool skipped)
        {
            if (_state == null) return;
            var startPlatform = _state.currentPlatformIndex;
            var startEntry = _state.currentEntryIndex;
            for (var pi = startPlatform; pi < _state.platforms.Count; pi++)
            {
                var platform = (AvatarUploadPlatform)_state.platforms[pi];
                var firstEntry = pi == startPlatform ? startEntry : 0;
                for (var ei = firstEntry; ei < _state.entryIds.Count; ei++)
                {
                    var id = _state.entryIds[ei];
                    if (ContainsResult(platform, id)) continue;
                    _results.Add(CreateSkippedResult(id, GetCachedAvatarName(id), platform, message, skipped));
                }
            }
            _completedCount = _results.Count;
            _state.results = _results;
            _state.currentPlatformIndex = _state.platforms.Count;
            _state.currentEntryIndex = 0;
        }

        private static bool ContainsResult(AvatarUploadPlatform platform, string entryId)
        {
            for (var i = 0; i < _results.Count; i++)
            {
                var r = _results[i];
                if (r != null && r.platform == platform && r.entryId == entryId) return true;
            }
            return false;
        }

        private static AvatarUploadItemResult CreateSkippedResult(
            string entryId,
            string avatarName,
            AvatarUploadPlatform platform,
            string message,
            bool skipped)
        {
            return new AvatarUploadItemResult
            {
                entryId = entryId,
                avatarName = string.IsNullOrWhiteSpace(avatarName) ? entryId : avatarName,
                platform = platform,
                success = false,
                skipped = skipped,
                message = message ?? string.Empty,
                blueprintId = ""
            };
        }

        private static List<string> MergeServerManagedTags(List<string>? existingTags, List<string> desiredTags)
        {
            var result = new List<string>();
            if (existingTags != null)
            {
                foreach (var tag in existingTags)
                {
                    if (string.IsNullOrWhiteSpace(tag)) continue;
                    if (tag.StartsWith("content_", StringComparison.OrdinalIgnoreCase)) continue;
                    if (tag.StartsWith(AvatarUploaderMetadata.AuthorTagPrefix, StringComparison.OrdinalIgnoreCase)) continue;
                    if (!result.Contains(tag)) result.Add(tag);
                }
            }

            foreach (var tag in desiredTags)
            {
                if (string.IsNullOrWhiteSpace(tag)) continue;
                if (!result.Contains(tag)) result.Add(tag);
            }

            return result;
        }

        private static string BuildCompletionMessage(string prefix)
        {
            var uploaded = 0;
            var failed = 0;
            var skipped = 0;
            foreach (var r in _results)
            {
                if (r == null) continue;
                if (r.success) uploaded++;
                else if (r.skipped) skipped++;
                else failed++;
            }
            return $"{prefix}: {uploaded} uploaded, {failed} failed, {skipped} skipped.";
        }

        private static string AppendMessage(string message, string suffix)
        {
            if (string.IsNullOrWhiteSpace(suffix)) return message ?? string.Empty;
            if (string.IsNullOrWhiteSpace(message)) return suffix;
            return message + " " + suffix;
        }

        #endregion

        #region Resume across domain reloads

        private static void ResumePendingIfAny()
        {
            if (_taskRunning) return;
            if (_active)
            {
                if (_suspendedForSwitch && _state != null)
                {
                    _suspendedForSwitch = false;
                    RefreshVrcPlatformCache();
                    _currentMessage = "Resuming upload...";
                    NotifyChanged();
                    LaunchRun();
                }
                return;
            }

            CleanupOrphanedTempScenes();

            PendingState? state;
            try
            {
                var json = SessionState.GetString(SessionKey, "");
                if (string.IsNullOrEmpty(json)) return;
                state = JsonUtility.FromJson<PendingState>(json);
            }
            catch (Exception ex)
            {
                Utils.LogWarning(LogPrefix, "Failed to read pending upload state: " + ex.Message);
                ClearPendingSessionState();
                return;
            }

            if (state == null || state.version != StateVersion || state.entryIds == null || state.platforms == null ||
                state.entryIds.Count == 0 || state.platforms.Count == 0)
            {
                ClearPendingSessionState();
                return;
            }

            if (IsStateStale(state))
            {
                Utils.LogWarning(LogPrefix, "Discarding stale pending upload state.");
                ClearPendingSessionState();
                return;
            }

            _state = state;
            _results = state.results ?? new List<AvatarUploadItemResult>();
            state.results = _results;
            _totalCount = state.entryIds.Count * state.platforms.Count;
            _completedCount = _results.Count;
            _status = AvatarBatchUploadStatus.Running;
            _currentMessage = "Resuming upload...";
            _currentAvatarName = "";
            _currentPlatformDisplayName = GetResumePlatformDisplayName(state);
            _active = true;
            _suspendedForSwitch = false;
            _activeBuilder = null;
            RefreshVrcPlatformCache();
            try { _cts?.Dispose(); }
            catch (Exception) { }
            _cts = new CancellationTokenSource();
            NotifyChanged();
            LaunchRun();
        }

        private static void CleanupOrphanedTempScenes()
        {
            try
            {
                var prefix = TempSceneFolder + "/";
                var toClose = new List<Scene>();
                for (var i = 0; i < SceneManager.sceneCount; i++)
                {
                    var scene = SceneManager.GetSceneAt(i);
                    if (!scene.IsValid() || !scene.isLoaded) continue;
                    var path = (scene.path ?? "").Replace('\\', '/');
                    if (path.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)) toClose.Add(scene);
                }

                foreach (var scene in toClose)
                {
                    if (SceneManager.sceneCount <= 1) break;
                    var path = scene.path;
                    try
                    {
                        if (scene.isLoaded) EditorSceneManager.CloseScene(scene, true);
                    }
                    catch (Exception) { }
                    try
                    {
                        if (!string.IsNullOrEmpty(path) && AssetDatabase.LoadAssetAtPath<SceneAsset>(path) != null)
                            AssetDatabase.DeleteAsset(path);
                    }
                    catch (Exception) { }
                }
            }
            catch (Exception) { }
        }

        private static string GetResumePlatformDisplayName(PendingState state)
        {
            if (state.phase != PhaseUpload) return "";
            if (state.platforms == null || state.currentPlatformIndex < 0 || state.currentPlatformIndex >= state.platforms.Count)
                return "";
            return GetPlatformDisplayName((AvatarUploadPlatform)state.platforms[state.currentPlatformIndex]);
        }

        private static bool IsStateStale(PendingState state)
        {
            var updated = state.updatedAtUtcTicks > 0 ? state.updatedAtUtcTicks : state.createdAtUtcTicks;
            if (updated <= 0) return true;
            return DateTime.UtcNow.Ticks - updated > StaleStateTimeout.Ticks;
        }

        private static void SaveState()
        {
            if (_state == null) return;
            try
            {
                _state.results = _results;
                _state.updatedAtUtcTicks = DateTime.UtcNow.Ticks;
                SessionState.SetString(SessionKey, JsonUtility.ToJson(_state));
            }
            catch (Exception ex)
            {
                Utils.LogWarning(LogPrefix, "Failed to save pending upload state: " + ex.Message);
            }
        }

        private static void ClearPendingSessionState()
        {
            try { SessionState.SetString(SessionKey, ""); }
            catch (Exception) { }
        }

        private static void NotifyChanged()
        {
            if (Thread.CurrentThread.ManagedThreadId != MainThreadId)
            {
                EditorApplication.delayCall += NotifyChanged;
                return;
            }

            var handler = Changed;
            if (handler == null) return;
            foreach (var d in handler.GetInvocationList())
            {
                try { ((Action)d)(); }
                catch (Exception ex) { Utils.LogWarning(LogPrefix, "Changed handler threw an exception: " + ex.Message); }
            }
        }

        private class ActiveBuildTargetChangedCallback : IActiveBuildTargetChanged
        {
            public int callbackOrder => int.MaxValue;

            public void OnActiveBuildTargetChanged(BuildTarget previousTarget, BuildTarget newTarget)
            {
                Utils.Log(LogPrefix, $"Active build target changed from {previousTarget} to {newTarget}.");
                EditorApplication.delayCall += ResumePendingIfAny;
            }
        }

        #endregion

        #region Platform helpers

        /// <summary>
        ///     Clears the cached platform string inside VRC.Tools (VRCCore-Editor). VRC.Tools.Platform computes the
        ///     platform string once from EditorUserBuildSettings.activeBuildTarget and keeps it in a private static field,
        ///     so after a build target switch without a domain reload the VRChat API would otherwise keep uploading as
        ///     the previous platform.
        /// </summary>
        private static void RefreshVrcPlatformCache()
        {
            try
            {
                var field = _vrcPlatformField;
                if (field == null)
                {
                    Type? toolsType = null;
                    try
                    {
                        var assemblies = AppDomain.CurrentDomain.GetAssemblies();
                        foreach (var assembly in assemblies)
                        {
                            if (assembly == null) continue;
                            try
                            {
                                toolsType = assembly.GetType("VRC.Tools", false);
                            }
                            catch (Exception)
                            {
                                toolsType = null;
                            }
                            if (toolsType != null) break;
                        }
                    }
                    catch (Exception)
                    {
                        toolsType = null;
                    }

                    if (toolsType == null)
                    {
                        try { toolsType = Type.GetType("VRC.Tools, VRCCore-Editor", false); }
                        catch (Exception) { toolsType = null; }
                    }

                    if (toolsType == null)
                    {
                        WarnVrcPlatformCacheOnce("Could not find VRC.Tools to refresh the cached VRChat platform.");
                        return;
                    }

                    field = toolsType.GetField("_platform", BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public);
                    if (field == null || field.FieldType.IsValueType)
                    {
                        WarnVrcPlatformCacheOnce("Could not find VRC.Tools._platform to refresh the cached VRChat platform.");
                        return;
                    }

                    _vrcPlatformField = field;
                }

                field.SetValue(null, null);
            }
            catch (Exception ex)
            {
                WarnVrcPlatformCacheOnce("Failed to refresh the cached VRChat platform: " + ex.Message);
            }
        }

        private static void WarnVrcPlatformCacheOnce(string message)
        {
            if (_vrcPlatformWarningLogged) return;
            _vrcPlatformWarningLogged = true;
            Utils.LogWarning(LogPrefix, message);
        }

        private static AvatarUploadPlatform? GetActivePlatform()
        {
            switch (EditorUserBuildSettings.activeBuildTarget)
            {
                case BuildTarget.StandaloneWindows:
                case BuildTarget.StandaloneWindows64:
                    return AvatarUploadPlatform.Windows;
                case BuildTarget.Android:
                    return AvatarUploadPlatform.Android;
                case BuildTarget.iOS:
                    return AvatarUploadPlatform.iOS;
                default:
                    return null;
            }
        }

        private static BuildTarget GetBuildTarget(AvatarUploadPlatform platform)
        {
            switch (platform)
            {
                case AvatarUploadPlatform.Windows: return BuildTarget.StandaloneWindows64;
                case AvatarUploadPlatform.Android: return BuildTarget.Android;
                case AvatarUploadPlatform.iOS: return BuildTarget.iOS;
                default: throw new ArgumentOutOfRangeException(nameof(platform), platform, null);
            }
        }

        private static BuildTargetGroup GetBuildTargetGroup(AvatarUploadPlatform platform)
        {
            switch (platform)
            {
                case AvatarUploadPlatform.Windows: return BuildTargetGroup.Standalone;
                case AvatarUploadPlatform.Android: return BuildTargetGroup.Android;
                case AvatarUploadPlatform.iOS: return BuildTargetGroup.iOS;
                default: throw new ArgumentOutOfRangeException(nameof(platform), platform, null);
            }
        }

        private static string GetPlatformDisplayName(AvatarUploadPlatform platform)
        {
            switch (platform)
            {
                case AvatarUploadPlatform.Windows: return "Windows";
                case AvatarUploadPlatform.Android: return "Android";
                case AvatarUploadPlatform.iOS: return "iOS";
                default: return platform.ToString();
            }
        }

        private static string GetPlatformDisplayNameFromTarget(BuildTarget target)
        {
            switch (target)
            {
                case BuildTarget.StandaloneWindows:
                case BuildTarget.StandaloneWindows64:
                    return "Windows";
                case BuildTarget.Android:
                    return "Android";
                case BuildTarget.iOS:
                    return "iOS";
                default:
                    return "Other";
            }
        }

        private static bool TrySwitchActiveBuildTarget(AvatarUploadPlatform platform)
        {
            try
            {
                var group = GetBuildTargetGroup(platform);
                var target = GetBuildTarget(platform);
                EditorUserBuildSettings.selectedBuildTargetGroup = group;
                return EditorUserBuildSettings.SwitchActiveBuildTargetAsync(group, target);
            }
            catch (Exception ex)
            {
                Utils.LogError(LogPrefix, "Failed to switch build target to " +
                                          GetPlatformDisplayName(platform) + ": " + ex.Message);
                return false;
            }
        }

        #endregion

        #region VRChat SDK readiness

        private static async Task<string?> EnsureSdkReadyAsync(CancellationToken token)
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
                token.ThrowIfCancellationRequested();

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

                await Task.Delay(100, token);
            }
        }

        private static async Task<string?> FetchCurrentUserAsync(CancellationToken token)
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
                        if (token.IsCancellationRequested) throw;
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

        private static async Task EnsureCopyrightAgreementAsync(string blueprintId)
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

        #region Single item upload

        private static async Task<AvatarUploadItemResult> UploadItemAsync(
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
            token.ThrowIfCancellationRequested();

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

                var description = settings.description ?? string.Empty;
                var tags = AvatarUploaderMetadata.BuildVrchatTags(settings);
                var uploadTags = new List<string>(tags);
                var releaseStatus = AvatarUploaderMetadata.GetReleaseStatus(settings.visibility);
                var primaryStyle = string.IsNullOrWhiteSpace(settings.primaryStyleId) ? null : settings.primaryStyleId.Trim();
                var secondaryStyle = string.IsNullOrWhiteSpace(settings.secondaryStyleId) ? null : settings.secondaryStyleId.Trim();
                var platformName = GetPlatformDisplayName(platform);

                token.ThrowIfCancellationRequested();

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

                token.ThrowIfCancellationRequested();

                vrcAvatar.ID = blueprintId;
                vrcAvatar.Name = avatarName;
                vrcAvatar.Description = description;
                vrcAvatar.Tags = new List<string>(uploadTags);
                vrcAvatar.ReleaseStatus = releaseStatus;
                vrcAvatar.Styles = new VRCAvatar.AvatarStyles { Primary = primaryStyle, Secondary = secondaryStyle };

                _currentMessage = $"Confirming copyright agreement for {avatarName}...";
                NotifyChanged();
                await EnsureCopyrightAgreementAsync(blueprintId);
                token.ThrowIfCancellationRequested();

                _currentMessage = $"Building {avatarName} for {platformName}...";
                NotifyChanged();
                scope.RemoveUploadSettingsFromBuildTarget();
                var bundlePath = await BuildAvatarAsync(builder, scope, pm, token);
                token.ThrowIfCancellationRequested();

                if (hasThumbnail)
                {
                    _currentMessage = $"Uploading thumbnail for {avatarName}...";
                    NotifyChanged();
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
                    token.ThrowIfCancellationRequested();
                }

                _currentMessage = $"Uploading avatar bundle for {avatarName} to {platformName}...";
                NotifyChanged();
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
                token.ThrowIfCancellationRequested();

                _currentMessage = $"Updating avatar metadata for {avatarName}...";
                NotifyChanged();
                vrcAvatar.ID = blueprintId;
                vrcAvatar.Name = avatarName;
                vrcAvatar.Description = description;
                vrcAvatar.Tags = new List<string>(uploadTags);
                vrcAvatar.ReleaseStatus = releaseStatus;
                vrcAvatar.Styles = new VRCAvatar.AvatarStyles { Primary = primaryStyle, Secondary = secondaryStyle };
                await WithUploadRetryAsync(
                    () => VRCApi.UpdateAvatarInfo(blueprintId, vrcAvatar, token),
                    "Avatar metadata update",
                    token);

                token.ThrowIfCancellationRequested();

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

        private static async Task<string> BuildAvatarAsync(
            IVRCSdkAvatarBuilderApi builder,
            UploadScope scope,
            PipelineManager pipelineManager,
            CancellationToken token)
        {
            token.ThrowIfCancellationRequested();
            if (builder == null) throw new BuilderException("VRChat SDK avatar builder is not available.");
            if (builder.UploadState == SdkUploadState.Uploading)
                throw new UploadException("Another VRChat SDK upload is currently in progress.");
            if (builder.BuildState == SdkBuildState.Building)
                throw new BuilderException("Another VRChat SDK build is currently in progress.");

            var blueprintId = pipelineManager.blueprintId;
            scope.RemoveUploadSettingsFromBuildTarget();
            string bundlePath;
            using (new SetBlueprintIdEveryFrame(pipelineManager, blueprintId))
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

        #endregion

        #region Upload retry and errors

        private static async Task<T> WithUploadRetryAsync<T>(
            Func<Task<T>> action,
            string operation,
            CancellationToken token)
        {
            var maxRetries = _state != null ? Math.Max(0, _state.retryCount) : 0;
            var retryDelay = _state != null ? Math.Max(0, _state.delayMilliseconds) : 0;

            for (var attempt = 0; ; attempt++)
            {
                token.ThrowIfCancellationRequested();
                try
                {
                    return await action();
                }
                catch (OperationCanceledException) when (token.IsCancellationRequested)
                {
                    throw;
                }
                catch (Exception ex) when (attempt < maxRetries && IsRetryableUploadException(ex, token))
                {
                    Utils.LogWarning(LogPrefix,
                        $"{operation} failed (attempt {attempt + 1}/{maxRetries + 1}), retrying: {GetErrorMessage(ex)}");
                    if (retryDelay > 0) await Task.Delay(retryDelay, token);
                }
            }
        }

        private static bool IsRetryableUploadException(Exception ex, CancellationToken token)
        {
            switch (ex)
            {
                case OperationCanceledException _:
                    return !token.IsCancellationRequested;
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

        #region Source loading and cleanup

        private sealed class UploadScope : IDisposable
        {
            private readonly AvatarUploadRegistryEntry _entry;
            private readonly List<(GameObject go, bool active)> _previousActiveStates = new();
            private GameObject? _clone;
            private Scene _tempScene;
            private string _tempScenePath = "";
            private Scene _previousActiveScene;
            private Scene _openedScene;
            private bool _openedSceneByUs;
            private IDisposable? _suppression;
            private bool _disposed;
            private string _persistedSourceBlueprintId = "";

            public AvatarUploadSettings Settings { get; private set; } = null!;
            public AvatarUploadSettings SourceSettings { get; private set; } = null!;
            public GameObject AvatarObject { get; private set; } = null!;
            public PipelineManager AvatarPipelineManager { get; private set; } = null!;
            public bool IsPrefab { get; private set; }
            public string SourcePrefabPath { get; private set; } = "";

            private UploadScope(AvatarUploadRegistryEntry entry)
            {
                _entry = entry;
            }

            public static UploadScope Create(AvatarUploadRegistryEntry entry)
            {
                var scope = new UploadScope(entry);
                try
                {
                    scope.Initialize();
                    return scope;
                }
                catch
                {
                    try { scope.Dispose(); }
                    catch (Exception) { }
                    throw;
                }
            }

            private void Initialize()
            {
                if (_entry == null) throw new InvalidOperationException("Avatar registry entry is missing.");

                if (_entry.sourceKind == AvatarUploadSourceKind.PrefabAsset)
                {
                    if (string.IsNullOrWhiteSpace(_entry.assetPath))
                        throw new InvalidOperationException("Avatar registry entry has no asset path.");
                    InitializePrefab();
                }
                else
                {
                    InitializeScene();
                }
            }

            private void InitializePrefab()
            {
                var prefabPath = _entry.assetPath;
                var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(prefabPath);
                if (prefab == null)
                    throw new InvalidOperationException($"Avatar prefab was not found at '{prefabPath}'.");

                var sourceSettings = ResolveSourceSettings(_entry) ?? FindSettingsComponent(prefab, _entry.id);
                if (sourceSettings == null)
                    throw new InvalidOperationException($"Avatar upload settings were not found in prefab '{prefabPath}'.");

                var sourcePipelineManager = prefab.GetComponent<PipelineManager>();
                _persistedSourceBlueprintId = sourcePipelineManager != null ? sourcePipelineManager.blueprintId ?? "" : "";

                SourcePrefabPath = prefabPath;
                IsPrefab = true;
                SourceSettings = sourceSettings;
                // Metadata, thumbnail and registry reads always use the source component; the build clone has its
                // AvatarUploadSettings removed because the VRChat SDK rejects custom MonoBehaviours on avatars.
                Settings = sourceSettings;
                _previousActiveScene = SceneManager.GetActiveScene();

                _suppression = AvatarUploadRegistryStore.SuppressRegistration();
                _tempScene = EditorSceneManager.NewScene(NewSceneSetup.DefaultGameObjects, NewSceneMode.Additive);
                if (!_tempScene.IsValid())
                    throw new InvalidOperationException("Failed to create a temporary upload scene.");
                SceneManager.SetActiveScene(_tempScene);

                _clone = Object.Instantiate(prefab);
                _clone.name = prefab.name;
                MoveCloneToTempScene();
                EnsureActiveHierarchy(_clone.transform);
                DestroyUploadSettingsOnClone();
                SaveTempScene();

                var pm = _clone.GetComponent<PipelineManager>();
                if (pm == null) pm = _clone.AddComponent<PipelineManager>();
                if (string.IsNullOrEmpty(pm.blueprintId) && !string.IsNullOrEmpty(_persistedSourceBlueprintId))
                    pm.blueprintId = _persistedSourceBlueprintId;

                AvatarPipelineManager = pm;
                AvatarObject = _clone;
            }

            private void InitializeScene()
            {
                var scenePath = _entry.assetPath ?? "";
                _previousActiveScene = SceneManager.GetActiveScene();

                var sourceSettings = ResolveSourceSettings(_entry);
                if (sourceSettings == null)
                {
                    if (string.IsNullOrWhiteSpace(scenePath))
                        throw new InvalidOperationException("Avatar registry entry has no scene path.");

                    var loadedScene = FindLoadedScene(scenePath);
                    if (!loadedScene.IsValid())
                    {
                        if (!SceneAssetExists(scenePath))
                            throw new InvalidOperationException($"Avatar scene was not found at '{scenePath}'.");

                        _openedScene = EditorSceneManager.OpenScene(scenePath, OpenSceneMode.Additive);
                        if (!_openedScene.IsValid())
                            throw new InvalidOperationException($"Failed to open avatar scene '{scenePath}'.");
                        _openedSceneByUs = true;
                    }

                    sourceSettings = ResolveSourceSettings(_entry);
                    if (sourceSettings == null && !string.IsNullOrEmpty(_entry.globalObjectId) &&
                        GlobalObjectId.TryParse(_entry.globalObjectId, out var globalObjectId))
                    {
                        try
                        {
                            sourceSettings = GlobalObjectId.GlobalObjectIdentifierToObjectSlow(globalObjectId) as AvatarUploadSettings;
                        }
                        catch (Exception)
                        {
                            sourceSettings = null;
                        }
                    }

                    if (sourceSettings == null)
                    {
                        var scene = _openedSceneByUs ? _openedScene : FindLoadedScene(scenePath);
                        if (scene.IsValid() && scene.isLoaded)
                        {
                            foreach (var rootObject in scene.GetRootGameObjects())
                            {
                                sourceSettings = FindSettingsComponent(rootObject, _entry.id);
                                if (sourceSettings != null) break;
                            }
                        }
                    }

                    if (sourceSettings == null)
                        throw new InvalidOperationException($"Avatar upload settings were not found in scene '{scenePath}'.");
                }

                SourceSettings = sourceSettings;
                Settings = sourceSettings;
                IsPrefab = false;

                // Scene objects are built in place (AvatarUploadSettings implements IEditorOnly and is stripped by
                // the SDK build). Never destroy components on the user's scene object.
                var descriptor = sourceSettings.GetComponentInParent<VRCAvatarDescriptor>(true);
                var avatarRoot = descriptor != null ? descriptor.gameObject : sourceSettings.gameObject;
                AvatarObject = avatarRoot;
                ActivateHierarchyForUpload();

                var pm = avatarRoot.GetComponent<PipelineManager>();
                if (pm == null) pm = sourceSettings.GetComponent<PipelineManager>();
                if (pm == null) pm = avatarRoot.AddComponent<PipelineManager>();
                AvatarPipelineManager = pm;
                _persistedSourceBlueprintId = pm.blueprintId ?? "";
            }

            private void ActivateHierarchyForUpload()
            {
                if (AvatarObject == null) return;
                var chain = new List<Transform>();
                for (var t = AvatarObject.transform; t != null; t = t.parent) chain.Add(t);
                for (var i = chain.Count - 1; i >= 0; i--)
                {
                    var go = chain[i].gameObject;
                    var wasActive = go.activeSelf;
                    _previousActiveStates.Add((go, wasActive));
                    if (!wasActive) go.SetActive(true);
                }
            }

            private void MoveCloneToTempScene()
            {
                if (_clone == null || !_tempScene.IsValid()) return;
                if (_clone.scene != _tempScene && _clone.scene.IsValid())
                    SceneManager.MoveGameObjectToScene(_clone, _tempScene);
            }

            private void SaveTempScene()
            {
                EnsureAssetFolder(TempSceneFolder);
                _tempScenePath = TempSceneFolder + "/upload-" + Guid.NewGuid().ToString("N") + ".unity";
                if (!EditorSceneManager.SaveScene(_tempScene, _tempScenePath))
                    throw new InvalidOperationException("Failed to save the temporary upload scene.");
            }

            private void DestroyUploadSettingsOnClone()
            {
                if (_clone == null) return;
                DestroyUploadSettingsComponents(_clone);
            }

            /// <summary>
            ///     Removes every AvatarUploadSettings from the object tree that will be built. Safe to call multiple times
            ///     and guaranteed to run before the VRChat SDK build so validation never sees the custom component.
            /// </summary>
            public void RemoveUploadSettingsFromBuildTarget()
            {
                // Only the prefab build clone may be stripped here. Scene objects are the user's own objects and
                // AvatarUploadSettings is an IEditorOnly component, which the SDK strips during the build.
                if (!IsPrefab || AvatarObject == null) return;
                using (AvatarUploadRegistryStore.SuppressRegistration())
                {
                    DestroyUploadSettingsComponents(AvatarObject);
                }
            }

            private static void DestroyUploadSettingsComponents(GameObject root)
            {
                if (root == null) return;
                AvatarUploadSettings[] components;
                try
                {
                    components = root.GetComponentsInChildren<AvatarUploadSettings>(true);
                }
                catch (Exception)
                {
                    return;
                }

                if (components == null) return;
                foreach (var component in components)
                {
                    if (component == null) continue;
                    try { Object.DestroyImmediate(component); }
                    catch (Exception ex) { Utils.LogWarning(LogPrefix, "Failed to remove AvatarUploadSettings from the build clone: " + ex.Message); }
                }
            }

            public void PersistBlueprintId(string blueprintId)
            {
                if (string.IsNullOrEmpty(blueprintId)) return;

                if (!IsPrefab)
                {
                    if (AvatarPipelineManager == null)
                        throw new InvalidOperationException("PipelineManager is not available for the scene avatar.");

                    var changed = AvatarPipelineManager.blueprintId != blueprintId ||
                                  _persistedSourceBlueprintId != blueprintId;
                    if (!changed)
                    {
                        _persistedSourceBlueprintId = blueprintId;
                        return;
                    }

                    AvatarPipelineManager.blueprintId = blueprintId;
                    EditorUtility.SetDirty(AvatarPipelineManager);
                    PrefabUtility.RecordPrefabInstancePropertyModifications(AvatarPipelineManager);

                    var scene = AvatarPipelineManager.gameObject.scene;
                    if (scene.IsValid())
                    {
                        EditorSceneManager.MarkSceneDirty(scene);
                        if (scene.isLoaded && !string.IsNullOrEmpty(scene.path))
                        {
                            if (!EditorSceneManager.SaveScene(scene))
                                Utils.LogWarning(LogPrefix, $"Failed to save scene '{scene.path}' after assigning the blueprint ID.");
                        }
                    }

                    _persistedSourceBlueprintId = blueprintId;
                    return;
                }

                // Keep the prefab build clone in sync as well.
                if (AvatarPipelineManager != null && AvatarPipelineManager.blueprintId != blueprintId)
                {
                    AvatarPipelineManager.blueprintId = blueprintId;
                    EditorUtility.SetDirty(AvatarPipelineManager);
                }

                if (string.IsNullOrEmpty(SourcePrefabPath)) return;
                if (_persistedSourceBlueprintId == blueprintId) return;

                IDisposable? nestedSuppression = _suppression == null ? AvatarUploadRegistryStore.SuppressRegistration() : null;
                GameObject? root = null;
                try
                {
                    root = PrefabUtility.LoadPrefabContents(SourcePrefabPath);
                    if (root == null)
                    {
                        Utils.LogWarning(LogPrefix, $"Failed to load prefab contents for '{SourcePrefabPath}'.");
                        return;
                    }

                    var pm = root.GetComponent<PipelineManager>();
                    if (pm == null) pm = root.AddComponent<PipelineManager>();
                    pm.blueprintId = blueprintId;
                    EditorUtility.SetDirty(pm);
                    PrefabUtility.SaveAsPrefabAsset(root, SourcePrefabPath);
                    _persistedSourceBlueprintId = blueprintId;
                }
                catch (Exception ex)
                {
                    Utils.LogWarning(LogPrefix,
                        $"Failed to persist blueprint ID to prefab '{SourcePrefabPath}': {ex.Message}");
                }
                finally
                {
                    if (root != null)
                    {
                        try { PrefabUtility.UnloadPrefabContents(root); }
                        catch (Exception) { }
                    }
                    try { nestedSuppression?.Dispose(); }
                    catch (Exception) { }
                }
            }

            public void RefreshSourceRegistry()
            {
                ReleaseSuppression();
                try
                {
                    var fresh = ResolveSourceSettings(_entry);
                    if (fresh == null && IsPrefab)
                    {
                        var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(SourcePrefabPath);
                        if (prefab != null) fresh = FindSettingsComponent(prefab, _entry.id);
                    }
                    if (fresh == null && SourceSettings != null) fresh = SourceSettings;
                    if (fresh != null) AvatarUploadRegistryStore.Register(fresh);
                }
                catch (Exception ex)
                {
                    Utils.LogWarning(LogPrefix, "Failed to update the avatar registry after upload: " + ex.Message);
                }
            }

            private void ReleaseSuppression()
            {
                if (_suppression == null) return;
                try { _suppression.Dispose(); }
                catch (Exception) { }
                _suppression = null;
            }

            public void Dispose()
            {
                if (_disposed) return;
                _disposed = true;

                try { ReleaseSuppression(); }
                catch (Exception) { }

                using (AvatarUploadRegistryStore.SuppressRegistration())
                {
                    for (var i = _previousActiveStates.Count - 1; i >= 0; i--)
                    {
                        var (go, active) = _previousActiveStates[i];
                        try
                        {
                            if (go != null && go.activeSelf != active) go.SetActive(active);
                        }
                        catch (Exception) { }
                    }
                    _previousActiveStates.Clear();

                    try
                    {
                        if (_clone != null) Object.DestroyImmediate(_clone);
                    }
                    catch (Exception ex)
                    {
                        Utils.LogWarning(LogPrefix, "Failed to destroy temporary avatar clone: " + ex.Message);
                    }
                    _clone = null;

                    try
                    {
                        if (_tempScene.IsValid())
                        {
                            if (_previousActiveScene.IsValid() && _previousActiveScene.isLoaded &&
                                _previousActiveScene != _tempScene)
                            {
                                SceneManager.SetActiveScene(_previousActiveScene);
                            }
                            if (_tempScene.isLoaded) EditorSceneManager.CloseScene(_tempScene, true);
                        }
                    }
                    catch (Exception ex)
                    {
                        Utils.LogWarning(LogPrefix, "Failed to close temporary upload scene: " + ex.Message);
                    }

                    try
                    {
                        if (!string.IsNullOrEmpty(_tempScenePath) &&
                            AssetDatabase.LoadAssetAtPath<SceneAsset>(_tempScenePath) != null)
                        {
                            AssetDatabase.DeleteAsset(_tempScenePath);
                        }
                    }
                    catch (Exception ex)
                    {
                        Utils.LogWarning(LogPrefix, "Failed to delete temporary upload scene asset: " + ex.Message);
                    }

                    if (_openedSceneByUs && _openedScene.IsValid() && _openedScene.isLoaded)
                    {
                        try
                        {
                            if (SceneManager.GetActiveScene() == _openedScene &&
                                _previousActiveScene.IsValid() && _previousActiveScene.isLoaded &&
                                _previousActiveScene != _tempScene)
                            {
                                SceneManager.SetActiveScene(_previousActiveScene);
                            }
                            if (SceneManager.sceneCount > 1)
                                EditorSceneManager.CloseScene(_openedScene, true);
                        }
                        catch (Exception ex)
                        {
                            Utils.LogWarning(LogPrefix, "Failed to close the temporarily opened avatar scene: " + ex.Message);
                        }
                    }
                }
            }

            private static AvatarUploadSettings? ResolveSourceSettings(AvatarUploadRegistryEntry entry)
            {
                try
                {
                    return AvatarUploadRegistryStore.ResolveEntry(entry);
                }
                catch (Exception ex)
                {
                    Utils.LogWarning(LogPrefix, "Failed to resolve avatar registry entry: " + ex.Message);
                    return null;
                }
            }

            private static AvatarUploadSettings? FindSettingsComponent(GameObject root, string uploaderId)
            {
                if (root == null) return null;
                var all = root.GetComponentsInChildren<AvatarUploadSettings>(true);
                if (all == null || all.Length == 0) return null;
                if (!string.IsNullOrEmpty(uploaderId))
                {
                    foreach (var settings in all)
                    {
                        if (settings != null && settings.uploaderId == uploaderId) return settings;
                    }
                }
                return all[0];
            }

            private static void EnsureActiveHierarchy(Transform transform)
            {
                for (var t = transform; t != null; t = t.parent)
                {
                    if (!t.gameObject.activeSelf) t.gameObject.SetActive(true);
                }
            }

            private static Scene FindLoadedScene(string scenePath)
            {
                var normalized = NormalizePath(scenePath);
                for (var i = 0; i < SceneManager.sceneCount; i++)
                {
                    var scene = SceneManager.GetSceneAt(i);
                    if (!scene.IsValid() || !scene.isLoaded) continue;
                    if (string.Equals(NormalizePath(scene.path), normalized, StringComparison.OrdinalIgnoreCase))
                        return scene;
                }
                return default;
            }

            private static bool SceneAssetExists(string scenePath)
            {
                if (string.IsNullOrEmpty(scenePath)) return false;
                try
                {
                    if (AssetDatabase.LoadAssetAtPath<SceneAsset>(scenePath) != null) return true;
                }
                catch (Exception) { }

                if (File.Exists(scenePath)) return true;
                try
                {
                    var projectRoot = Path.GetDirectoryName(Application.dataPath);
                    return !string.IsNullOrEmpty(projectRoot) && File.Exists(Path.Combine(projectRoot!, scenePath));
                }
                catch (Exception)
                {
                    return false;
                }
            }

            private static string NormalizePath(string? path)
            {
                return (path ?? string.Empty).Replace('\\', '/');
            }

            private static void EnsureAssetFolder(string folder)
            {
                folder = NormalizePath(folder).TrimEnd('/');
                if (string.IsNullOrEmpty(folder)) return;
                if (AssetDatabase.IsValidFolder(folder)) return;

                var lastSlash = folder.LastIndexOf('/');
                if (lastSlash <= 0)
                {
                    AssetDatabase.CreateFolder("Assets", folder);
                    return;
                }

                var parent = folder.Substring(0, lastSlash);
                var name = folder.Substring(lastSlash + 1);
                EnsureAssetFolder(parent);
                if (!AssetDatabase.IsValidFolder(folder))
                    AssetDatabase.CreateFolder(parent, name);
            }
        }

        private sealed class SetBlueprintIdEveryFrame : IDisposable
        {
            private readonly PipelineManager? _pipelineManager;
            private readonly string _blueprintId;

            public SetBlueprintIdEveryFrame(PipelineManager pipelineManager, string blueprintId)
            {
                _pipelineManager = pipelineManager;
                _blueprintId = blueprintId ?? "";
                EditorApplication.update += OnUpdate;
            }

            private void OnUpdate()
            {
                if (_pipelineManager == null) return;
                if (_pipelineManager.blueprintId == _blueprintId) return;
                _pipelineManager.blueprintId = _blueprintId;
                EditorUtility.SetDirty(_pipelineManager);
                PrefabUtility.RecordPrefabInstancePropertyModifications(_pipelineManager);
            }

            public void Dispose()
            {
                EditorApplication.update -= OnUpdate;
            }
        }

        #endregion

        #region Persisted state

        [Serializable]
        private sealed class PendingState
        {
            public int version = StateVersion;
            public List<string> entryIds = new();
            public List<int> platforms = new();
            public bool continueUploadOnError = true;
            public bool rollbackPlatform = true;
            public int retryCount = 2;
            public int delayMilliseconds = 1000;
            public int originalBuildTarget;
            public int originalBuildTargetGroup;
            public bool hasOriginalTarget;
            public int phase = PhaseUpload;
            public int currentPlatformIndex;
            public int currentEntryIndex;
            public List<AvatarUploadItemResult> results = new();
            public int rollbackAttempts;
            public int finalStatus = (int)AvatarBatchUploadStatus.Completed;
            public string finalMessage = "";
            public long createdAtUtcTicks;
            public long updatedAtUtcTicks;
        }

        #endregion
    }
}
#endif
