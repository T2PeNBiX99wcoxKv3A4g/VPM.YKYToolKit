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
        public bool deferFailedRetries = true;
        public bool autoCaptureThumbnail = true;
        [NonSerialized] public string? originalBuildTargetHint;
    }

    internal struct AvatarUploadPlatformSupport
    {
        public bool windows;
        public bool android;
        public bool ios;

        public static AvatarUploadPlatformSupport All => new AvatarUploadPlatformSupport
        {
            windows = true,
            android = true,
            ios = true
        };

        public static AvatarUploadPlatformSupport FromSettings(AvatarUploadSettings? settings)
        {
            if (settings == null) return All;
            return new AvatarUploadPlatformSupport
            {
                windows = settings.supportWindows,
                android = settings.supportAndroid,
                ios = settings.supportIOS
            };
        }

        public bool Supports(AvatarUploadPlatform platform) => platform switch
        {
            AvatarUploadPlatform.Windows => windows,
            AvatarUploadPlatform.Android => android,
            AvatarUploadPlatform.iOS => ios,
            _ => true
        };
    }

    /// <summary>
    ///     Cross-scene, cross-platform avatar upload engine. Uploads the selected registry entries through the VRChat
    ///     SDK avatar builder, persists blueprint IDs back to the source scene object, and keeps its queue in
    ///     SessionState so a build target switch (domain reload) resumes automatically where it left off.
    /// </summary>
    [InitializeOnLoad]
    internal static class AvatarBatchUploadService
    {
        private const string LogPrefix = "AvatarBatchUpload";
        private const string SessionKey = "io.github.ykysnk.yky-toolkit.avatar-batch-upload.pending";
        private const int StateVersion = 1;
        private const int PhaseUpload = 0;
        private const int PhaseRetry = 1;
        private const int PhaseRollback = 2;
        private const int MaxRollbackAttempts = 2;
        private const int MaxSdkReadyWaitSeconds = 30;
        private static readonly TimeSpan StaleStateTimeout = TimeSpan.FromHours(12);
        private static readonly string TempSceneFolder = AvatarUploadRegistry.FolderPath + "/Temp";

        private static readonly int MainThreadId;
        private static readonly Dictionary<string, AvatarUploadPlatformSupport> PlatformSupportCache = new();
        private static volatile bool _active;
        private static volatile bool _taskRunning;
        private static bool _suspendedForSwitch;
        private static long _runId;
        private static AvatarBatchUploadStatus _status = AvatarBatchUploadStatus.Idle;
        private static volatile string _currentMessage = "";
        private static volatile string _currentAvatarName = "";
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
        private static volatile bool _abortAfterCurrent;
        private static volatile bool _abortImmediate;
        private static bool _resumeDialogShowing;
        private static int _pendingBackgroundAbortRequest;

        static AvatarBatchUploadService()
        {
            MainThreadId = Thread.CurrentThread.ManagedThreadId;
            EditorApplication.delayCall += ResumePendingIfAny;
            EditorApplication.update += ProcessBackgroundAbortRequests;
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
        internal static bool AbortRequested => _abortAfterCurrent || _abortImmediate;
        internal static bool ImmediateAbortRequested => _abortImmediate;
        internal static event Action? Changed;

        internal static bool IsLoggedIn
        {
            get
            {
                try
                {
                    if (APIUser.IsLoggedIn || APIUser.CurrentUser != null) return true;
                    // The SDK stores the login session in ApiCredentials; APIUser.IsLoggedIn becomes true only after
                    // the current user is fetched. Treat saved credentials as signed in so the header is not stale.
                    return ApiCredentials.Load();
                }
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

        #region Per-avatar platform support

        private static int PlatformBit(AvatarUploadPlatform platform) => 1 << (int)platform;

        private static bool IsPlatformEnabledInState(int entryIndex, AvatarUploadPlatform platform)
        {
            if (_state?.entryPlatformMasks == null) return true;
            if (entryIndex < 0 || entryIndex >= _state.entryPlatformMasks.Count) return true;
            return (_state.entryPlatformMasks[entryIndex] & PlatformBit(platform)) != 0;
        }

        private static int CountSupportedJobs(List<int>? entryPlatformMasks)
        {
            if (entryPlatformMasks == null) return 0;
            var count = 0;
            foreach (var mask in entryPlatformMasks)
            {
                var value = mask;
                while (value != 0)
                {
                    value &= value - 1;
                    count++;
                }
            }
            return count;
        }

        private static int CountSupportedJobs(PendingState? state)
        {
            if (state?.entryIds == null || state.platforms == null) return 0;
            if (state.entryPlatformMasks == null || state.entryPlatformMasks.Count != state.entryIds.Count)
                return state.entryIds.Count * state.platforms.Count;
            var selectedMask = 0;
            foreach (var raw in state.platforms) selectedMask |= 1 << raw;
            var count = 0;
            foreach (var rawMask in state.entryPlatformMasks)
            {
                var value = rawMask & selectedMask;
                while (value != 0)
                {
                    value &= value - 1;
                    count++;
                }
            }
            return count;
        }

        private static bool SupportsPlatform(AvatarUploadSettings? settings, AvatarUploadPlatform platform)
        {
            return AvatarUploadPlatformSupport.FromSettings(settings).Supports(platform);
        }

        private static AvatarUploadPlatformSupport GetPlatformSupport(string entryId)
        {
            if (PlatformSupportCache.TryGetValue(entryId, out var cached)) return cached;

            var support = AvatarUploadPlatformSupport.All;
            try
            {
                var registry = AvatarUploadRegistryStore.EnsureRegistry();
                var entry = registry?.entries?.FirstOrDefault(e => e != null && e.id == entryId);
                if (entry != null)
                {
                    var settings = ResolveSettingsForPlatformSupportCheck(entry);
                    if (settings != null) support = AvatarUploadPlatformSupport.FromSettings(settings);
                }
            }
            catch (Exception ex)
            {
                Utils.LogWarning(LogPrefix, "Failed to read avatar platform support: " + ex.Message);
            }

            PlatformSupportCache[entryId] = support;
            return support;
        }

        private static AvatarUploadSettings? ResolveSettingsForPlatformSupportCheck(AvatarUploadRegistryEntry entry)
        {
            var settings = AvatarUploadRegistryStore.ResolveEntry(entry);
            if (settings != null) return settings;

            var scenePath = (entry.assetPath ?? string.Empty).Replace('\\', '/');
            if (string.IsNullOrWhiteSpace(scenePath)) return null;

            var scene = FindLoadedSceneByPath(scenePath);
            if (scene.IsValid() && scene.isLoaded)
            {
                settings = AvatarUploadRegistryStore.ResolveEntry(entry);
                return settings ?? FindSettingsInScene(scene, entry.id);
            }

            if (!SceneAssetExists(scenePath)) return null;

            var previousActiveScene = SceneManager.GetActiveScene();
            Scene openedScene;
            try
            {
                openedScene = EditorSceneManager.OpenScene(scenePath, OpenSceneMode.Additive);
            }
            catch (Exception)
            {
                return null;
            }
            if (!openedScene.IsValid() || !openedScene.isLoaded) return null;

            try
            {
                settings = AvatarUploadRegistryStore.ResolveEntry(entry);
                if (settings == null) settings = FindSettingsInScene(openedScene, entry.id);
                return settings;
            }
            finally
            {
                try
                {
                    if (previousActiveScene.IsValid() && previousActiveScene.isLoaded &&
                        SceneManager.GetActiveScene() == openedScene)
                        SceneManager.SetActiveScene(previousActiveScene);
                }
                catch (Exception) { }
                try
                {
                    if (SceneManager.sceneCount > 1 && openedScene.isLoaded)
                        EditorSceneManager.CloseScene(openedScene, true);
                }
                catch (Exception) { }
                ReleaseMemoryAfterSceneChange();
            }
        }

        private static Scene FindLoadedSceneByPath(string scenePath)
        {
            var normalized = (scenePath ?? string.Empty).Replace('\\', '/');
            for (var i = 0; i < SceneManager.sceneCount; i++)
            {
                var scene = SceneManager.GetSceneAt(i);
                if (!scene.IsValid() || !scene.isLoaded) continue;
                if (string.Equals((scene.path ?? string.Empty).Replace('\\', '/'), normalized,
                        StringComparison.OrdinalIgnoreCase))
                    return scene;
            }
            return default;
        }

        private static AvatarUploadSettings? FindSettingsInScene(Scene scene, string uploaderId)
        {
            if (!scene.IsValid() || !scene.isLoaded) return null;
            foreach (var root in scene.GetRootGameObjects())
            {
                if (root == null) continue;
                var all = root.GetComponentsInChildren<AvatarUploadSettings>(true);
                if (all == null || all.Length == 0) continue;
                if (!string.IsNullOrEmpty(uploaderId))
                {
                    foreach (var settings in all)
                        if (settings != null && settings.uploaderId == uploaderId) return settings;
                }
                return all[0];
            }
            return null;
        }

        private static bool SceneAssetExists(string scenePath)
        {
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

        private static string PlatformNotSupportedMessage(string platformName)
        {
            return $"Skipped: {platformName} is not enabled in Avatar Upload Settings.";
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

                if (_abortAfterCurrent || _abortImmediate)
                {
                    await AbortNowAsync();
                    return;
                }

                _currentMessage = "Preparing VRChat SDK...";
                NotifyChanged();
                var readyError = await EnsureSdkReadyAsync(token);
                ThrowIfImmediateAbort(token);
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

                if (_abortAfterCurrent || _abortImmediate)
                {
                    await AbortNowAsync();
                    return;
                }

                if (_state.phase == PhaseUpload)
                {
                    var firstPassComplete = await RunUploadPhaseAsync(builder, token);
                    if (!firstPassComplete || _state == null) return;

                    if (_state.deferFailedRetries && _state.retryCount > 0 && HasPendingRetryFailures())
                    {
                        // All first-pass jobs across all selected platforms have been attempted once. Failures are
                        // retried only now, in deferred retry rounds of retryCount.
                        _state.phase = PhaseRetry;
                        _state.retryRound = 1;
                        _state.currentPlatformIndex = 0;
                        _state.currentEntryIndex = 0;
                        _currentAvatarName = "";
                        _currentPlatformDisplayName = "";
                        _currentMessage = $"Retrying failed uploads (round 1/{_state.retryCount})...";
                        SaveState();
                        NotifyChanged();
                    }
                }

                if (_state.phase == PhaseRetry)
                {
                    await RunRetryPhaseAsync(builder, token);
                    return;
                }

                if (_state.phase == PhaseRollback)
                {
                    await ProcessRollbackAsync();
                    return;
                }

                await FinishAfterPhasesAsync();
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

        /// <summary>
        ///     Runs the first pass: every selected avatar x platform job is attempted exactly once. With
        ///     <see cref="PendingState.deferFailedRetries" /> failures are recorded and deferred to the retry phase.
        ///     When <see cref="PendingState.continueUploadOnError" /> is false, remaining first-pass jobs are skipped as
        ///     soon as one fails, but the deferred retry rounds still run for the jobs that already failed.
        /// </summary>
        private static async Task<bool> RunUploadPhaseAsync(IVRCSdkAvatarBuilderApi builder, CancellationToken token)
        {
            while (_state != null && _state.phase == PhaseUpload)
            {
                if (_abortAfterCurrent || _abortImmediate)
                {
                    await AbortNowAsync();
                    return false;
                }

                if (_state.currentPlatformIndex >= _state.platforms.Count) return true;

                ThrowIfImmediateAbort(token);

                var platformIndex = _state.currentPlatformIndex;
                var platform = (AvatarUploadPlatform)_state.platforms[platformIndex];
                var platformName = GetPlatformDisplayName(platform);

                if (_state.currentEntryIndex < 0) _state.currentEntryIndex = 0;
                if (_state.currentEntryIndex >= _state.entryIds.Count)
                {
                    AdvancePlatform();
                    SaveState();
                    continue;
                }

                // Check the per-avatar platform switches before switching Unity's build target or touching the
                // VRChat API, so a platform with nothing enabled on the selected avatars is skipped cleanly.
                var anySupportedForPlatform = false;
                for (var ei = _state.currentEntryIndex; ei < _state.entryIds.Count; ei++)
                {
                    if (!IsPlatformEnabledInState(ei, platform)) continue;
                    anySupportedForPlatform = true;
                    break;
                }

                if (!anySupportedForPlatform)
                {
                    _currentPlatformDisplayName = platformName;
                    _currentMessage = $"Skipping avatars for {platformName}: platform is not enabled in Avatar Upload Settings.";
                    NotifyChanged();
                    _state.currentEntryIndex = _state.entryIds.Count;
                    AdvancePlatform();
                    SaveState();
                    NotifyChanged();
                    continue;
                }

                var prep = PreparePlatformForUpload(platformIndex, false);
                if (prep == PlatformPrepResult.Unavailable)
                {
                    AdvancePlatform();
                    SaveState();
                    NotifyChanged();
                    continue;
                }
                if (prep == PlatformPrepResult.Suspended) return false;

                _currentPlatformDisplayName = platformName;
                while (_state.currentEntryIndex < _state.entryIds.Count)
                {
                    if (_abortAfterCurrent || _abortImmediate)
                    {
                        await AbortNowAsync();
                        return false;
                    }

                    ThrowIfImmediateAbort(token);

                    var entryIndex = _state.currentEntryIndex;
                    var entryId = _state.entryIds[entryIndex];
                    if (!IsPlatformEnabledInState(entryIndex, platform))
                    {
                        _state.currentEntryIndex++;
                        continue;
                    }

                    var cachedName = GetCachedAvatarName(entryId);
                    AvatarUploadItemResult result;
                    _currentAvatarName = cachedName;
                    _currentMessage = $"Uploading {cachedName} for {platformName}...";
                    NotifyChanged();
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

                    AppendResultAndAdvance(result);
                    SaveState();
                    NotifyChanged();

                    if (_abortAfterCurrent || _abortImmediate)
                    {
                        await AbortNowAsync();
                        return false;
                    }

                    if (!result.success && !result.skipped)
                    {
                        if (!_state.deferFailedRetries)
                        {
                            if (!_state.continueUploadOnError)
                            {
                                MarkAllRemainingSkipped("Skipped because a previous upload failed.", true);
                                SaveState();
                                await FinishWithRollbackAsync(
                                    AvatarBatchUploadStatus.Failed,
                                    BuildCompletionMessage("Upload stopped after an error"));
                                return false;
                            }
                        }
                        else if (!_state.continueUploadOnError)
                        {
                            _state.stoppedOnError = true;
                            MarkAllRemainingSkipped("Skipped because a previous upload failed.", true);
                            SaveState();
                            NotifyChanged();
                            return true;
                        }
                    }

                    if (_state.delayMilliseconds > 0 && _state.currentEntryIndex < _state.entryIds.Count)
                    {
                        await DelayWithAbortAsync(_state.delayMilliseconds, token);
                    }
                }

                AdvancePlatform();
                SaveState();
            }

            return true;
        }

        /// <summary>
        ///     Runs deferred retry rounds. Each round scans platforms and entries in deterministic order and retries
        ///     every job whose result is still a non-skipped failure once. Results are updated in place, never appended.
        /// </summary>
        private static async Task RunRetryPhaseAsync(IVRCSdkAvatarBuilderApi builder, CancellationToken token)
        {
            while (_state != null && _state.phase == PhaseRetry)
            {
                if (_abortAfterCurrent || _abortImmediate)
                {
                    await AbortNowAsync();
                    return;
                }

                if (_state.currentPlatformIndex >= _state.platforms.Count)
                {
                    if (HasPendingRetryFailures() && _state.retryRound < _state.retryCount)
                    {
                        _state.retryRound++;
                        _state.currentPlatformIndex = 0;
                        _state.currentEntryIndex = 0;
                        _currentAvatarName = "";
                        _currentPlatformDisplayName = "";
                        _currentMessage = $"Retrying failed uploads (round {_state.retryRound}/{_state.retryCount})...";
                        SaveState();
                        NotifyChanged();
                        continue;
                    }

                    SaveState();
                    await FinishAfterPhasesAsync();
                    return;
                }

                ThrowIfImmediateAbort(token);

                var platformIndex = _state.currentPlatformIndex;
                var platform = (AvatarUploadPlatform)_state.platforms[platformIndex];
                var platformName = GetPlatformDisplayName(platform);

                var prep = PreparePlatformForUpload(platformIndex, true);
                if (prep == PlatformPrepResult.Unavailable)
                {
                    AdvancePlatform();
                    SaveState();
                    NotifyChanged();
                    continue;
                }
                if (prep == PlatformPrepResult.Suspended) return;

                if (_state.currentEntryIndex < 0) _state.currentEntryIndex = 0;
                _currentPlatformDisplayName = platformName;
                while (_state.currentEntryIndex < _state.entryIds.Count)
                {
                    if (_abortAfterCurrent || _abortImmediate)
                    {
                        await AbortNowAsync();
                        return;
                    }

                    ThrowIfImmediateAbort(token);

                    var entryIndex = _state.currentEntryIndex;
                    if (!IsPlatformEnabledInState(entryIndex, platform))
                    {
                        _state.currentEntryIndex++;
                        continue;
                    }
                    var entryId = _state.entryIds[entryIndex];
                    var existingIndex = FindResultIndex(platform, entryId);
                    if (existingIndex < 0)
                    {
                        _state.currentEntryIndex++;
                        continue;
                    }

                    var existing = _results[existingIndex];
                    if (existing == null || existing.success || existing.skipped)
                    {
                        _state.currentEntryIndex++;
                        continue;
                    }

                    var cachedName = GetCachedAvatarName(entryId);
                    _currentAvatarName = cachedName;
                    _currentMessage =
                        $"Retrying {cachedName} for {platformName} (round {_state.retryRound}/{_state.retryCount})...";
                    NotifyChanged();

                    AvatarUploadItemResult retryResult;
                    try
                    {
                        retryResult = await UploadItemAsync(entryId, platform, builder, token);
                    }
                    catch (OperationCanceledException)
                    {
                        existing.success = false;
                        existing.skipped = true;
                        existing.message = "Cancelled.";
                        _state.currentEntryIndex++;
                        SaveState();
                        NotifyChanged();
                        throw;
                    }
                    catch (Exception ex)
                    {
                        retryResult = CreateSkippedResult(entryId, cachedName, platform, GetErrorMessage(ex), false);
                    }

                    ApplyRetryResult(existingIndex, retryResult, entryId, cachedName, platform);
                    _state.currentEntryIndex++;
                    SaveState();
                    NotifyChanged();

                    if (_abortAfterCurrent || _abortImmediate)
                    {
                        await AbortNowAsync();
                        return;
                    }

                    if (_state.delayMilliseconds > 0 && _state.currentEntryIndex < _state.entryIds.Count)
                    {
                        await DelayWithAbortAsync(_state.delayMilliseconds, token);
                    }
                }

                AdvancePlatform();
                SaveState();
            }
        }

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

        private static async Task FinishAfterPhasesAsync()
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

        private static async Task AbortNowAsync()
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

        private static async Task DelayWithAbortAsync(int milliseconds, CancellationToken token)
        {
            var remaining = Math.Max(0, milliseconds);
            while (remaining > 0)
            {
                ThrowIfImmediateAbort(token);
                if (_abortAfterCurrent) return;
                var slice = Math.Min(remaining, 100);
                await Task.Delay(slice, token);
                remaining -= slice;
            }
            ThrowIfImmediateAbort(token);
        }

        private static void ThrowIfImmediateAbort(CancellationToken token)
        {
            if (_abortImmediate || token.IsCancellationRequested)
                throw new OperationCanceledException(token);
        }

        private static async Task HandleCancelledAsync()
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
                return Task.CompletedTask;
            }

            if (EditorUserBuildSettings.activeBuildTarget != originalTarget)
            {
                _suspendedForSwitch = true;
                SaveState();
                return Task.CompletedTask;
            }

            ReleaseMemoryAfterSceneChange();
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

        private static void Complete(AvatarBatchUploadStatus status, string message, bool clearPending)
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

        #endregion

        #region Resume across domain reloads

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
            _ = ShowCrashResumeDialogAsync(state!);
        }

        private static async Task ShowCrashResumeDialogAsync(PendingState state)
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

        #endregion

        #region Editor memory and scene persistence helpers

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

                if (_state != null && _state.autoCaptureThumbnail && settings.thumbnailCamera != null &&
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

        private static async Task<string> BuildAvatarAsync(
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

        #endregion

        #region Upload retry and errors

        private static async Task<T> WithUploadRetryAsync<T>(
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

        #region Source loading and cleanup

        private sealed class UploadScope : IDisposable
        {
            private readonly AvatarUploadRegistryEntry _entry;
            private readonly List<(GameObject go, bool active)> _previousActiveStates = new();
            private Scene _previousActiveScene;
            private Scene _openedScene;
            private bool _openedSceneByUs;
            private Scene _targetScene;
            private bool _targetSceneNeedsSave;
            private bool _disposed;
            private string _persistedSourceBlueprintId = "";

            public AvatarUploadSettings Settings { get; private set; } = null!;
            public AvatarUploadSettings SourceSettings { get; private set; } = null!;
            public GameObject AvatarObject { get; private set; } = null!;
            public PipelineManager AvatarPipelineManager { get; private set; } = null!;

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
                InitializeScene();
            }

            private void InitializeScene()
            {
                // Never lose unsaved scene edits when the upload target is loaded, activated or modified.
                SaveDirtyLoadedScenesBeforeModification();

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

                // Scene objects are built in place (AvatarUploadSettings implements IEditorOnly and is stripped by
                // the SDK build). Never destroy components on the user's scene object.
                var descriptor = sourceSettings.GetComponentInParent<VRCAvatarDescriptor>(true);
                var avatarRoot = descriptor != null ? descriptor.gameObject : sourceSettings.gameObject;
                AvatarObject = avatarRoot;
                ActivateHierarchyForUpload();

                var pm = avatarRoot.GetComponent<PipelineManager>();
                if (pm == null) pm = sourceSettings.GetComponent<PipelineManager>();
                if (pm == null)
                {
                    pm = avatarRoot.AddComponent<PipelineManager>();
                    EditorUtility.SetDirty(pm);
                    PrefabUtility.RecordPrefabInstancePropertyModifications(pm);
                    _targetScene = avatarRoot.scene;
                    MarkTargetSceneNeedsSave();
                }

                AvatarPipelineManager = pm;
                _targetScene = avatarRoot.scene.IsValid() ? avatarRoot.scene : pm.gameObject.scene;
                _persistedSourceBlueprintId = pm.blueprintId ?? "";
            }

            private void ActivateHierarchyForUpload()
            {
                if (AvatarObject == null) return;
                var chain = new List<Transform>();
                for (var t = AvatarObject.transform; t != null; t = t.parent) chain.Add(t);
                var changedActiveState = false;
                for (var i = chain.Count - 1; i >= 0; i--)
                {
                    var go = chain[i].gameObject;
                    var wasActive = go.activeSelf;
                    _previousActiveStates.Add((go, wasActive));
                    if (!wasActive)
                    {
                        go.SetActive(true);
                        changedActiveState = true;
                    }
                }

                // SetActive marks the scene dirty; save it again after the original active states are restored in
                // Dispose so the temporary activation is never left as a pending unsaved change.
                if (changedActiveState)
                {
                    _targetScene = AvatarObject.scene;
                    MarkTargetSceneNeedsSave();
                }
            }

            public void MarkTargetSceneNeedsSave()
            {
                _targetSceneNeedsSave = true;
                try
                {
                    var scene = AvatarPipelineManager != null
                        ? AvatarPipelineManager.gameObject.scene
                        : _targetScene;
                    if (scene.IsValid()) EditorSceneManager.MarkSceneDirty(scene);
                }
                catch (Exception) { }
            }

            /// <summary>
            ///     Scene avatars are built in place. AvatarUploadSettings implements IEditorOnly and is stripped by the
            ///     VRChat SDK build, so nothing is removed from the user's scene object here.
            /// </summary>
            public void RemoveUploadSettingsFromBuildTarget()
            {
            }

            public void PersistBlueprintId(string blueprintId)
            {
                if (string.IsNullOrEmpty(blueprintId)) return;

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
                MarkTargetSceneNeedsSave();

                // The scene is saved in Dispose after temporary active states are restored, so a temporary
                // active-state change can never be written instead of the user's real hierarchy state.
                _persistedSourceBlueprintId = blueprintId;
            }

            public void RefreshSourceRegistry()
            {
                try
                {
                    var fresh = ResolveSourceSettings(_entry);
                    if (fresh == null && SourceSettings != null) fresh = SourceSettings;
                    if (fresh != null) AvatarUploadRegistryStore.Register(fresh);
                }
                catch (Exception ex)
                {
                    Utils.LogWarning(LogPrefix, "Failed to update the avatar registry after upload: " + ex.Message);
                }
            }

            private void SaveTargetSceneIfNeeded()
            {
                if (!_targetSceneNeedsSave) return;

                var scene = _targetScene;
                if (AvatarPipelineManager != null)
                {
                    var pmScene = AvatarPipelineManager.gameObject.scene;
                    if (pmScene.IsValid()) scene = pmScene;
                }
                if (!scene.IsValid() || !scene.isLoaded) return;
                if (string.IsNullOrEmpty(scene.path))
                {
                    Utils.LogWarning(LogPrefix,
                        "Avatar scene has no asset path; the updated blueprint ID could not be saved.");
                    return;
                }

                try
                {
                    EditorSceneManager.MarkSceneDirty(scene);
                    if (!EditorSceneManager.SaveScene(scene))
                        Utils.LogWarning(LogPrefix,
                            $"Failed to save scene '{scene.path}' after modifying the avatar upload target.");
                    else
                        _targetSceneNeedsSave = false;
                }
                catch (Exception ex)
                {
                    Utils.LogWarning(LogPrefix,
                        $"Failed to save scene '{scene.path}' after modifying the avatar upload target: {ex.Message}");
                }
            }

            public void Dispose()
            {
                if (_disposed) return;
                _disposed = true;

                var closedOpenedScene = false;
                using (AvatarUploadRegistryStore.SuppressRegistration())
                {
                    // Restore temporary active states first so the final scene write contains the user's real state.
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

                    SaveTargetSceneIfNeeded();

                    if (_openedSceneByUs && _openedScene.IsValid() && _openedScene.isLoaded)
                    {
                        try
                        {
                            if (SceneManager.GetActiveScene() == _openedScene &&
                                _previousActiveScene.IsValid() && _previousActiveScene.isLoaded &&
                                _previousActiveScene != _openedScene)
                            {
                                SceneManager.SetActiveScene(_previousActiveScene);
                            }
                            if (SceneManager.sceneCount > 1)
                            {
                                EditorSceneManager.CloseScene(_openedScene, true);
                                closedOpenedScene = true;
                            }
                        }
                        catch (Exception ex)
                        {
                            Utils.LogWarning(LogPrefix, "Failed to close the temporarily opened avatar scene: " + ex.Message);
                        }
                    }
                }

                if (closedOpenedScene) ReleaseMemoryAfterSceneChange();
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
        }

        private sealed class SetBlueprintIdEveryFrame : IDisposable
        {
            private readonly PipelineManager? _pipelineManager;
            private readonly string _blueprintId;
            private readonly Action? _onModified;

            public SetBlueprintIdEveryFrame(PipelineManager pipelineManager, string blueprintId, Action? onModified = null)
            {
                _pipelineManager = pipelineManager;
                _blueprintId = blueprintId ?? "";
                _onModified = onModified;
                EditorApplication.update += OnUpdate;
            }

            private void OnUpdate()
            {
                if (_pipelineManager == null) return;
                if (_pipelineManager.blueprintId == _blueprintId) return;
                _pipelineManager.blueprintId = _blueprintId;
                EditorUtility.SetDirty(_pipelineManager);
                PrefabUtility.RecordPrefabInstancePropertyModifications(_pipelineManager);
                try
                {
                    var scene = _pipelineManager.gameObject.scene;
                    if (scene.IsValid()) EditorSceneManager.MarkSceneDirty(scene);
                }
                catch (Exception) { }
                _onModified?.Invoke();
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
