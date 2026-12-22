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
        #region Resume across domain reloads and scene persistence

        private static void ResumePendingIfAny()
        {
            if (_taskRunning) return;
            if (EditorApplication.isPlayingOrWillChangePlaymode || EditorApplication.isCompiling || EditorApplication.isUpdating)
            {
                EditorApplication.delayCall += ResumePendingIfAny;
                return;
            }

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

            string json;
            try
            {
                json = SessionState.GetString(SessionKey, "");
            }
            catch (Exception ex)
            {
                Utils.LogWarning(LogPrefix, "Failed to read pending upload state: " + ex.Message);
                json = "";
            }

            if (!string.IsNullOrEmpty(json))
            {
                PendingState? state;
                try
                {
                    state = JsonUtility.FromJson<PendingState>(json);
                }
                catch (Exception ex)
                {
                    Utils.LogWarning(LogPrefix, "Failed to read pending upload state: " + ex.Message);
                    ClearPendingSessionState();
                    TryDeleteCrashStateFile();
                    return;
                }

                if (!IsValidPendingState(state))
                {
                    ClearPendingSessionState();
                    TryDeleteCrashStateFile();
                    return;
                }

                if (IsStateStale(state!))
                {
                    Utils.LogWarning(LogPrefix, "Discarding stale pending upload state.");
                    ClearPendingSessionState();
                    TryDeleteCrashStateFile();
                    return;
                }

                ActivateResumedState(state!);
                return;
            }

            if (_resumeDialogShowing) return;
            PromptCrashResumeIfAny();
        }

        private static bool IsValidPendingState(PendingState? state)
        {
            if (state == null || state.version != StateVersion || state.entryIds == null ||
                state.platforms == null || state.entryIds.Count == 0 || state.platforms.Count == 0)
                return false;
            return state.phase == PhaseUpload || state.phase == PhaseRetry || state.phase == PhaseRollback;
        }

        private static void ActivateResumedState(PendingState state)
        {
            _state = state;
            _results = state.results ?? new List<AvatarUploadItemResult>();
            state.results = _results;
            state.autoCapturedEntryIds ??= new List<string>();
            _totalCount = CountSupportedJobs(state);
            _completedCount = Math.Min(_results.Count, _totalCount);
            _status = AvatarBatchUploadStatus.Running;
            _currentMessage = "Resuming upload...";
            _currentAvatarName = "";
            _currentPlatformDisplayName = GetResumePlatformDisplayName(state);
            _active = true;
            _suspendedForSwitch = false;
            _activeBuilder = null;
            _abortAfterCurrent = state.abortAfterCurrent;
            _abortImmediate = state.abortImmediate;
            if (_abortImmediate) _status = AvatarBatchUploadStatus.Cancelling;
            RefreshVrcPlatformCache();
            try { _cts?.Dispose(); }
            catch (Exception) { }
            _cts = new CancellationTokenSource();
            SaveState();
            NotifyChanged();
            LaunchRun();
        }

        private static void PromptCrashResumeIfAny()
        {
            string path;
            try
            {
                path = CrashStateFilePath;
                if (!File.Exists(path)) return;
            }
            catch (Exception ex)
            {
                Utils.LogWarning(LogPrefix, "Failed to check the crash-recovery upload state file: " + ex.Message);
                return;
            }

            PendingState? state = null;
            try
            {
                var json = File.ReadAllText(path);
                if (!string.IsNullOrWhiteSpace(json)) state = JsonUtility.FromJson<PendingState>(json);
            }
            catch (Exception ex)
            {
                Utils.LogWarning(LogPrefix, "Failed to read the crash-recovery upload state file: " + ex.Message);
                TryDeleteCrashStateFile();
                return;
            }

            if (!IsValidPendingState(state) || IsStateStale(state!))
            {
                Utils.LogWarning(LogPrefix, "Discarding invalid or stale crash-recovery upload state.");
                TryDeleteCrashStateFile();
                return;
            }

            _resumeDialogShowing = true;
            ShowCrashResumeDialogAsync(state!).Forget();
        }

        private static async UniTask ShowCrashResumeDialogAsync(PendingState state)
        {
            var resume = false;
            try
            {
                var title = AvatarUploaderText.L("label.avatar_uploader.resume.title", "Resume Upload");
                var total = CountSupportedJobs(state);
                var processed = state.results != null ? Math.Min(state.results.Count, total) : 0;
                var message = AvatarUploaderText.Lf(
                    "label.avatar_uploader.resume.message",
                    "An unfinished avatar upload was found from a previous session ({0}/{1} jobs processed).\n\nResume the upload?",
                    processed,
                    total);
                resume = await EditorUtils.DisplayDialogAsync(
                    title,
                    message,
                    AvatarUploaderText.L("label.avatar_uploader.resume.ok", "Resume"),
                    AvatarUploaderText.L("label.avatar_uploader.resume.cancel", "Discard"));
            }
            catch (Exception ex)
            {
                Utils.LogWarning(LogPrefix, "Failed to show the crash-recovery dialog: " + ex.Message);
            }
            finally
            {
                _resumeDialogShowing = false;
            }

            if (_active || _taskRunning) return;

            if (resume)
            {
                Utils.Log(LogPrefix, "Resuming unfinished avatar upload from crash-recovery state.");
                ActivateResumedState(state);
            }
            else
            {
                Utils.Log(LogPrefix, "Discarded crash-recovery upload state.");
                ClearPendingSessionState();
                TryDeleteCrashStateFile();
                _state = null;
            }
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
            if (state.phase != PhaseUpload && state.phase != PhaseRetry) return "";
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

        private static string CrashStateFilePath =>
            Path.GetFullPath(Path.Combine("Library", "YKYToolkit", "AvatarUploader", "pending-upload.json"));

        private static void SaveState()
        {
            if (_state == null) return;
            try
            {
                _state.results = _results;
                _state.abortAfterCurrent = _abortAfterCurrent;
                _state.abortImmediate = _abortImmediate;
                _state.updatedAtUtcTicks = DateTime.UtcNow.Ticks;
                var json = JsonUtility.ToJson(_state);
                SessionState.SetString(SessionKey, json);
                SaveCrashStateFile(json);
            }
            catch (Exception ex)
            {
                Utils.LogWarning(LogPrefix, "Failed to save pending upload state: " + ex.Message);
            }
        }

        private static void SaveCrashStateFile(string json)
        {
            try
            {
                var path = CrashStateFilePath;
                var directory = Path.GetDirectoryName(path);
                if (!string.IsNullOrEmpty(directory)) Directory.CreateDirectory(directory);
                File.WriteAllText(path, json);
            }
            catch (Exception ex)
            {
                Utils.LogWarning(LogPrefix, "Failed to save the crash-recovery upload state file: " + ex.Message);
            }
        }

        private static void TryDeleteCrashStateFile()
        {
            try
            {
                var path = CrashStateFilePath;
                if (File.Exists(path)) File.Delete(path);
            }
            catch (Exception ex)
            {
                Utils.LogWarning(LogPrefix, "Failed to delete the crash-recovery upload state file: " + ex.Message);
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



        private static void ReleaseMemoryAfterSceneChange()
        {
            if (Thread.CurrentThread.ManagedThreadId != MainThreadId)
            {
                EditorApplication.delayCall += ReleaseMemoryAfterSceneChange;
                return;
            }

            try { EditorUtility.UnloadUnusedAssetsImmediate(); }
            catch (Exception) { }

            try
            {
                GC.Collect();
                GC.WaitForPendingFinalizers();
                GC.Collect();
            }
            catch (Exception) { }
        }

        private static void SaveDirtyLoadedScenesBeforeModification()
        {
            var sceneCount = SceneManager.sceneCount;
            for (var i = 0; i < sceneCount; i++)
            {
                Scene scene;
                try { scene = SceneManager.GetSceneAt(i); }
                catch (Exception) { continue; }
                if (!scene.IsValid() || !scene.isLoaded || !scene.isDirty) continue;
                if (string.IsNullOrEmpty(scene.path) || scene.isSubScene) continue;

                try
                {
                    if (EditorSceneManager.IsPreviewScene(scene)) continue;
                }
                catch (Exception)
                {
                    continue;
                }

                try
                {
                    if (!EditorSceneManager.SaveScene(scene))
                        Utils.LogWarning(LogPrefix,
                            $"Failed to save scene '{scene.path}' before modifying the avatar upload target.");
                }
                catch (Exception ex)
                {
                    Utils.LogWarning(LogPrefix,
                        $"Failed to save scene '{scene.path}' before modifying the avatar upload target: {ex.Message}");
                }
            }
        }

        #endregion
    }
}
#endif
