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
        #region Retry and platform preparation

        private static void ApplyRetryResult(
            int index,
            AvatarUploadItemResult retryResult,
            string entryId,
            string fallbackAvatarName,
            AvatarUploadPlatform platform)
        {
            if (_state == null || index < 0 || index >= _results.Count) return;
            var existing = _results[index];
            if (existing == null) return;
            var avatarName = string.IsNullOrWhiteSpace(retryResult.avatarName)
                ? fallbackAvatarName
                : retryResult.avatarName;
            existing.entryId = entryId;
            existing.avatarName = string.IsNullOrWhiteSpace(avatarName) ? entryId : avatarName;
            existing.platform = platform;
            existing.success = retryResult.success;
            existing.skipped = retryResult.skipped;
            if (!string.IsNullOrEmpty(retryResult.blueprintId)) existing.blueprintId = retryResult.blueprintId;

            if (retryResult.success)
            {
                var suffix = $"(succeeded on retry round {_state.retryRound}/{_state.retryCount})";
                existing.message = string.IsNullOrWhiteSpace(retryResult.message)
                    ? suffix
                    : retryResult.message + " " + suffix;
            }
            else if (!retryResult.skipped && _state.retryRound >= _state.retryCount)
            {
                existing.message = _state.retryCount == 1
                    ? "Failed after 1 retry: " + retryResult.message
                    : $"Failed after {_state.retryCount} retries: " + retryResult.message;
            }
            else
            {
                existing.message = retryResult.message;
            }

            _state.results = _results;
        }

        private enum PlatformPrepResult
        {
            Ready,
            Suspended,
            Unavailable
        }

        private static PlatformPrepResult PreparePlatformForUpload(int platformIndex, bool retryPhase)
        {
            if (_state == null) return PlatformPrepResult.Unavailable;
            var platform = (AvatarUploadPlatform)_state.platforms[platformIndex];
            var platformName = GetPlatformDisplayName(platform);
            var target = GetBuildTarget(platform);
            _currentPlatformDisplayName = platformName;

            if (!PlatformSupported(platform))
            {
                _currentMessage = $"Build support for {platformName} is not installed; skipping.";
                MarkPlatformJobsSkipped(platform, $"Build support for {platformName} is not installed.", retryPhase, true);
                return PlatformPrepResult.Unavailable;
            }

            if (EditorUserBuildSettings.activeBuildTarget != target)
            {
                _currentMessage = $"Switching build target to {platformName}...";
                _currentAvatarName = "";
                NotifyChanged();
                SaveState();

                SaveDirtyLoadedScenesBeforeModification();
                ReleaseMemoryAfterSceneChange();
                if (!TrySwitchActiveBuildTarget(platform))
                {
                    MarkPlatformJobsSkipped(
                        platform,
                        $"Failed to switch the active build target to {platformName}.",
                        retryPhase,
                        false);
                    return PlatformPrepResult.Unavailable;
                }

                if (EditorUserBuildSettings.activeBuildTarget != target)
                {
                    // The switch is asynchronous and triggers a domain reload. Pending state is persisted;
                    // InitializeOnLoad/IActiveBuildTargetChanged resumes after the reload.
                    _currentMessage = $"Waiting for Unity to switch the build target to {platformName}...";
                    _suspendedForSwitch = true;
                    SaveState();
                    NotifyChanged();
                    return PlatformPrepResult.Suspended;
                }

                ReleaseMemoryAfterSceneChange();
            }

            // The active build target now matches the platform being uploaded. Clear VRC.Tools' cached platform
            // string so VRCApi calls use the right platform even without a domain reload.
            RefreshVrcPlatformCache();
            return PlatformPrepResult.Ready;
        }

        private static void MarkPlatformJobsSkipped(
            AvatarUploadPlatform platform,
            string message,
            bool retryPhase,
            bool skipped)
        {
            if (_state == null) return;
            if (!retryPhase)
            {
                MarkRemainingPlatformSkipped(platform, message, skipped);
                return;
            }

            for (var i = _state.currentEntryIndex; i < _state.entryIds.Count; i++)
            {
                if (!IsPlatformEnabledInState(i, platform)) continue;
                var index = FindResultIndex(platform, _state.entryIds[i]);
                if (index < 0) continue;
                var result = _results[index];
                if (result == null || result.success || result.skipped) continue;
                result.skipped = true;
                result.message = message;
            }
            _state.results = _results;
        }

        private static async UniTask FinishAfterPhasesAsync()
        {
            if (_state != null && _state.stoppedOnError)
            {
                await FinishWithRollbackAsync(
                    AvatarBatchUploadStatus.Failed,
                    BuildCompletionMessage("Upload stopped after an error"));
                return;
            }

            await FinishWithRollbackAsync(
                AvatarBatchUploadStatus.Completed,
                BuildCompletionMessage("Upload finished"));
        }

        private static async UniTask AbortNowAsync()
        {
            var immediate = _abortImmediate;
            if (_state == null)
            {
                Complete(
                    AvatarBatchUploadStatus.Completed,
                    immediate ? "Upload cancelled." : "Upload aborted after current avatar.",
                    true);
                return;
            }

            var skipMessage = immediate ? "Cancelled." : "Aborted.";
            if (_state.phase == PhaseRetry) MarkPendingRetryJobsSkipped(skipMessage);
            MarkAllRemainingSkipped(skipMessage, true);
            UpdateCompletedCount();
            _state.results = _results;
            SaveState();

            var baseMessage = immediate ? "Upload cancelled" : "Upload aborted after current avatar";
            await FinishWithRollbackAsync(AvatarBatchUploadStatus.Completed, BuildCompletionMessage(baseMessage));
        }

        private static bool HasPendingRetryFailures()
        {
            for (var i = 0; i < _results.Count; i++)
            {
                var result = _results[i];
                if (result != null && !result.success && !result.skipped) return true;
            }
            return false;
        }

        private static void MarkPendingRetryJobsSkipped(string message)
        {
            if (_state == null || _state.platforms == null || _state.entryIds == null) return;
            for (var pi = Math.Max(0, _state.currentPlatformIndex); pi < _state.platforms.Count; pi++)
            {
                var platform = (AvatarUploadPlatform)_state.platforms[pi];
                var firstEntry = pi == _state.currentPlatformIndex ? Math.Max(0, _state.currentEntryIndex) : 0;
                for (var ei = firstEntry; ei < _state.entryIds.Count; ei++)
                {
                    if (!IsPlatformEnabledInState(ei, platform)) continue;
                    var index = FindResultIndex(platform, _state.entryIds[ei]);
                    if (index < 0) continue;
                    var result = _results[index];
                    if (result == null || result.success || result.skipped) continue;
                    result.skipped = true;
                    result.message = message;
                }
            }
            _state.results = _results;
        }

        private static async UniTask DelayWithAbortAsync(int milliseconds, CancellationToken token)
        {
            var remaining = Math.Max(0, milliseconds);
            while (remaining > 0)
            {
                ThrowIfImmediateAbort(token);
                if (_abortAfterCurrent) return;
                var slice = Math.Min(remaining, 100);
                await UniTask.Delay(slice, DelayType.Realtime, PlayerLoopTiming.Update, token);
                remaining -= slice;
            }
            ThrowIfImmediateAbort(token);
        }

        private static void ThrowIfImmediateAbort(CancellationToken token)
        {
            if (_abortImmediate || token.IsCancellationRequested)
                throw new OperationCanceledException(token);
        }

        private static async UniTask HandleCancelledAsync()
        {
            if (_state == null)
            {
                Complete(AvatarBatchUploadStatus.Completed, "Upload cancelled.", true);
                return;
            }

            if (_state.phase == PhaseRetry) MarkPendingRetryJobsSkipped("Cancelled.");
            MarkAllRemainingSkipped("Cancelled.", true);
            UpdateCompletedCount();
            _state.results = _results;
            SaveState();
            await FinishWithRollbackAsync(AvatarBatchUploadStatus.Completed, BuildCompletionMessage("Upload cancelled"));
        }

        private static async UniTask HandleUnexpectedErrorAsync(Exception ex)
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

        #endregion
    }
}
#endif
