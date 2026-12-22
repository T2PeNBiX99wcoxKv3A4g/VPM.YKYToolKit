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
        #region Rollback, finalization and persisted state

        private static async UniTask FinishWithRollbackAsync(AvatarBatchUploadStatus finalStatus, string finalMessage)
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

        private static UniTask ProcessRollbackAsync()
        {
            RefreshVrcPlatformCache();
            if (_state == null)
            {
                Complete(AvatarBatchUploadStatus.Completed, "", true);
                return UniTask.CompletedTask;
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
                return UniTask.CompletedTask;
            }

            if (_state.rollbackAttempts >= MaxRollbackAttempts)
            {
                Utils.LogWarning(LogPrefix, "Could not restore the original build target.");
                Complete(finalStatus, AppendMessage(finalMessage, "Could not restore the original build target."), true);
                return UniTask.CompletedTask;
            }

            _state.rollbackAttempts++;
            SaveState();

            var originalGroup = (BuildTargetGroup)_state.originalBuildTargetGroup;
            if (originalGroup == BuildTargetGroup.Unknown)
                originalGroup = BuildPipeline.GetBuildTargetGroup(originalTarget);

            SaveDirtyLoadedScenesBeforeModification();
            ReleaseMemoryAfterSceneChange();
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
                return UniTask.CompletedTask;
            }

            if (EditorUserBuildSettings.activeBuildTarget != originalTarget)
            {
                _suspendedForSwitch = true;
                SaveState();
                return UniTask.CompletedTask;
            }

            ReleaseMemoryAfterSceneChange();
            Complete(finalStatus, finalMessage, true);
            return UniTask.CompletedTask;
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

        private static bool WasAutoCaptureAttempted(string entryId)
        {
            return _state?.autoCapturedEntryIds != null && _state.autoCapturedEntryIds.Contains(entryId);
        }

        private static void MarkAutoCaptureAttempted(string entryId)
        {
            if (_state == null) return;
            _state.autoCapturedEntryIds ??= new List<string>();
            if (_state.autoCapturedEntryIds.Contains(entryId)) return;
            _state.autoCapturedEntryIds.Add(entryId);
            SaveState();
        }

        private static void RestoreInitialActiveScene(string? scenePath)
        {
            if (string.IsNullOrEmpty(scenePath)) return;
            var normalized = scenePath!.Replace('\\', '/');
            try
            {
                for (var i = 0; i < SceneManager.sceneCount; i++)
                {
                    var scene = SceneManager.GetSceneAt(i);
                    if (!scene.IsValid() || !scene.isLoaded) continue;
                    if (!string.Equals((scene.path ?? string.Empty).Replace('\\', '/'), normalized,
                            StringComparison.OrdinalIgnoreCase)) continue;
                    if (SceneManager.GetActiveScene() != scene) SceneManager.SetActiveScene(scene);
                    return;
                }

                if (AssetDatabase.LoadAssetAtPath<SceneAsset>(scenePath) != null)
                {
                    var opened = EditorSceneManager.OpenScene(scenePath, OpenSceneMode.Additive);
                    if (opened.IsValid() && opened.isLoaded) SceneManager.SetActiveScene(opened);
                }
            }
            catch (Exception ex)
            {
                Utils.LogWarning(LogPrefix, $"Could not restore the initial active scene '{scenePath}': {ex.Message}");
            }
        }

        private static void Complete(AvatarBatchUploadStatus status, string? message, bool clearPending)
        {
            RefreshVrcPlatformCache();
            var initialActiveScenePath = _state != null ? _state.initialActiveScenePath : null;
            _status = status;
            _currentMessage = message ?? string.Empty;
            _currentAvatarName = "";
            _currentPlatformDisplayName = "";
            _active = false;
            _suspendedForSwitch = false;
            _taskRunning = false;
            _activeBuilder = null;
            _abortAfterCurrent = false;
            _abortImmediate = false;
            if (clearPending)
            {
                ClearPendingSessionState();
                TryDeleteCrashStateFile();
                _state = null;
            }

            try { _cts?.Dispose(); }
            catch (Exception) { }
            _cts = null;
            Interlocked.Exchange(ref _pendingBackgroundAbortRequest, 0);
            RestoreInitialActiveScene(initialActiveScenePath);
            ReleaseMemoryAfterSceneChange();
            NotifyChanged();
        }

        private static void ForceResetToFailed(string message)
        {
            var initialActiveScenePath = _state != null ? _state.initialActiveScenePath : null;
            _active = false;
            _taskRunning = false;
            _suspendedForSwitch = false;
            _activeBuilder = null;
            _abortAfterCurrent = false;
            _abortImmediate = false;
            _state = null;
            Interlocked.Exchange(ref _pendingBackgroundAbortRequest, 0);
            ClearPendingSessionState();
            TryDeleteCrashStateFile();
            try { _cts?.Dispose(); }
            catch (Exception) { }
            _cts = null;
            _status = AvatarBatchUploadStatus.Failed;
            _currentMessage = message ?? "Upload failed.";
            _currentAvatarName = "";
            _currentPlatformDisplayName = "";
            RestoreInitialActiveScene(initialActiveScenePath);
            NotifyChanged();
        }

        private static void ResetInactiveState()
        {
            _active = false;
            _taskRunning = false;
            _suspendedForSwitch = false;
            _activeBuilder = null;
            _abortAfterCurrent = false;
            _abortImmediate = false;
            _state = null;
            _currentAvatarName = "";
            _currentPlatformDisplayName = "";
            ClearPendingSessionState();
            TryDeleteCrashStateFile();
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
            UpdateCompletedCount();
            if (_state != null)
            {
                _state.results = _results;
                _state.currentEntryIndex++;
            }
        }

        private static void UpdateCompletedCount()
        {
            _completedCount = _totalCount > 0 ? Math.Min(_results.Count, _totalCount) : _results.Count;
        }

        private static int FindResultIndex(AvatarUploadPlatform platform, string entryId)
        {
            for (var i = 0; i < _results.Count; i++)
            {
                var r = _results[i];
                if (r != null && r.platform == platform && r.entryId == entryId) return i;
            }
            return -1;
        }

        private static void MarkRemainingPlatformSkipped(AvatarUploadPlatform platform, string message, bool skipped)
        {
            if (_state == null) return;
            for (var i = _state.currentEntryIndex; i < _state.entryIds.Count; i++)
            {
                if (!IsPlatformEnabledInState(i, platform)) continue;
                var id = _state.entryIds[i];
                if (ContainsResult(platform, id)) continue;
                _results.Add(CreateSkippedResult(id, GetCachedAvatarName(id), platform, message, skipped));
            }
            UpdateCompletedCount();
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
                    if (!IsPlatformEnabledInState(ei, platform)) continue;
                    var id = _state.entryIds[ei];
                    if (ContainsResult(platform, id)) continue;
                    _results.Add(CreateSkippedResult(id, GetCachedAvatarName(id), platform, message, skipped));
                }
            }
            UpdateCompletedCount();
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


        [Serializable]
        private sealed class PendingState
        {
            public int version = StateVersion;
            public List<string> entryIds = new();
            public List<int> entryPlatformMasks = new();
            public List<int> platforms = new();
            public bool continueUploadOnError = true;
            public bool rollbackPlatform = true;
            public int retryCount = 2;
            public int delayMilliseconds = 1000;
            public bool deferFailedRetries = true;
            public bool autoCaptureThumbnail = true;
            public bool abortAfterCurrent;
            public bool abortImmediate;
            public string initialActiveScenePath = "";
            public List<string> autoCapturedEntryIds = new();
            public int originalBuildTarget;
            public int originalBuildTargetGroup;
            public bool hasOriginalTarget;
            public int phase = PhaseUpload;
            public int retryRound;
            public bool stoppedOnError;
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
