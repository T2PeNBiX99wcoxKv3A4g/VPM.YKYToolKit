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
            TryDeleteCrashStateFile();
            PlatformSupportCache.Clear();
            Interlocked.Exchange(ref _pendingBackgroundAbortRequest, 0);
            _state = null;
            _activeBuilder = null;
            _suspendedForSwitch = false;
            _abortAfterCurrent = false;
            _abortImmediate = false;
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

            // Resolve every avatar's platform switches once before any scene save, SDK preparation or build-target
            // switch. Avatars or platforms with no supported jobs are removed from the queue entirely.
            var supportedEntryIds = new List<string>();
            var entryPlatformMasks = new List<int>();
            var supportedPlatforms = new HashSet<AvatarUploadPlatform>();
            foreach (var id in entryIds)
            {
                var support = GetPlatformSupport(id);
                var mask = 0;
                foreach (var platform in platforms)
                {
                    if (!support.Supports(platform)) continue;
                    mask |= PlatformBit(platform);
                    supportedPlatforms.Add(platform);
                }
                if (mask == 0) continue;
                supportedEntryIds.Add(id);
                entryPlatformMasks.Add(mask);
            }

            if (supportedEntryIds.Count == 0 || supportedPlatforms.Count == 0)
            {
                _totalCount = 0;
                ResetInactiveState();
                _status = AvatarBatchUploadStatus.Failed;
                _currentMessage = "No avatars support the selected platforms.";
                NotifyChanged();
                return;
            }

            entryIds = supportedEntryIds;
            platforms = platforms.Where(platform => supportedPlatforms.Contains(platform)).ToList();

            // Save the scene the user is working in before any build-target switch or temporary scene handling, and
            // remember it so the editor can return there once the whole batch finishes.
            var initialActiveScene = SceneManager.GetActiveScene();
            var initialActiveScenePath = initialActiveScene.IsValid() && initialActiveScene.isLoaded
                ? (initialActiveScene.path ?? string.Empty)
                : string.Empty;
            SaveDirtyLoadedScenesBeforeModification();

            try { _cts?.Dispose(); }
            catch (Exception) { }
            _cts = new CancellationTokenSource();

            _totalCount = CountSupportedJobs(entryPlatformMasks);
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
                entryPlatformMasks = entryPlatformMasks,
                platforms = platforms.Select(p => (int)p).ToList(),
                continueUploadOnError = options.continueUploadOnError,
                rollbackPlatform = options.rollbackPlatform,
                retryCount = Math.Max(0, options.retryCount),
                delayMilliseconds = Math.Max(0, options.delayMilliseconds),
                deferFailedRetries = options.deferFailedRetries,
                autoCaptureThumbnail = options.autoCaptureThumbnail,
                originalBuildTarget = (int)currentTarget,
                originalBuildTargetGroup = (int)targetGroup,
                hasOriginalTarget = true,
                initialActiveScenePath = initialActiveScenePath,
                autoCapturedEntryIds = new List<string>(),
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

        /// <summary>
        ///     Requests a graceful abort: the avatar currently being built/uploaded completes normally, then no further
        ///     jobs, platforms or deferred retry rounds are started. Remaining jobs are marked as skipped.
        /// </summary>
        internal static void RequestAbortAfterCurrent()
        {
            if (!_active) return;
            _abortAfterCurrent = true;
            if (_taskRunning)
            {
                _currentMessage = "Stopping after the current avatar...";
                SaveState();
                NotifyChanged();
                return;
            }
            if (!_suspendedForSwitch) return;
            FinalizeSuspendedAbort(false);
        }

        /// <summary>
        ///     Thread-safe abort request used by the native abort window. Only flags and the cancellation token are
        ///     touched here; the main thread reacts on its next update tick or service checkpoint.
        /// </summary>
        internal static void RequestAbortFromBackground(bool immediate)
        {
            if (!IsUploading) return;
            if (immediate)
            {
                _abortImmediate = true;
                var cts = _cts;
                if (cts != null)
                {
                    try { cts.Cancel(); }
                    catch (Exception) { }
                }
            }
            else
            {
                _abortAfterCurrent = true;
            }

            var bit = immediate ? 2 : 1;
            while (true)
            {
                var current = Volatile.Read(ref _pendingBackgroundAbortRequest);
                if ((current & bit) != 0) break;
                if (Interlocked.CompareExchange(ref _pendingBackgroundAbortRequest, current | bit, current) == current)
                    break;
            }
        }

        private static void ProcessBackgroundAbortRequests()
        {
            if (Thread.CurrentThread.ManagedThreadId != MainThreadId) return;
            var pending = Interlocked.Exchange(ref _pendingBackgroundAbortRequest, 0);
            if (pending == 0) return;
            try
            {
                if ((pending & 2) != 0) RequestAbortImmediate();
                else if ((pending & 1) != 0) RequestAbortAfterCurrent();
            }
            catch (Exception ex)
            {
                Utils.LogWarning(LogPrefix, "Failed to process an abort request: " + ex.Message);
            }
        }

        /// <summary>
        ///     Requests an immediate cooperative abort. The flag is checked at safe checkpoints before/after awaited
        ///     SDK build and VRChat API/upload calls; in-progress blocking work is allowed to settle before the queue
        ///     is cancelled, cleaned up and rolled back.
        /// </summary>
        internal static void RequestAbortImmediate()
        {
            if (!_active) return;
            if (_abortImmediate && _status == AvatarBatchUploadStatus.Cancelling) return;
            _abortImmediate = true;
            _status = AvatarBatchUploadStatus.Cancelling;
            _currentMessage = "Cancelling upload...";
            var cts = _cts;
            if (cts != null)
            {
                try { cts.Cancel(); }
                catch (Exception) { }
            }
            SaveState();
            NotifyChanged();

            if (_taskRunning) return;
            if (!_suspendedForSwitch) return;
            FinalizeSuspendedAbort(true);
        }

        private static void FinalizeSuspendedAbort(bool immediate)
        {
            if (_state == null)
            {
                Complete(AvatarBatchUploadStatus.Completed,
                    immediate ? "Upload cancelled." : "Upload aborted after current avatar.", true);
                return;
            }

            if (_state.phase == PhaseRollback)
            {
                // Already restoring the build target; let the pending resume complete normally.
                return;
            }

            var pendingPlatformIndex = _state.currentPlatformIndex;
            var skipMessage = immediate ? "Cancelled." : "Aborted.";
            var finalPrefix = immediate ? "Upload cancelled" : "Upload aborted after current avatar";
            if (_state.phase == PhaseRetry) MarkPendingRetryJobsSkipped(skipMessage);
            MarkAllRemainingSkipped(skipMessage, true);
            UpdateCompletedCount();
            _state.finalStatus = (int)AvatarBatchUploadStatus.Completed;
            _state.finalMessage = BuildCompletionMessage(finalPrefix);
            _state.rollbackAttempts = 0;

            var rollbackNeeded = NeedsRollback();
            if (!rollbackNeeded && _state.rollbackPlatform && _state.hasOriginalTarget &&
                pendingPlatformIndex >= 0 && pendingPlatformIndex < _state.platforms.Count)
            {
                // A build target switch is already in flight; the requested target is still pending.
                var pendingTarget = GetBuildTarget((AvatarUploadPlatform)_state.platforms[pendingPlatformIndex]);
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
    }
}
#endif
