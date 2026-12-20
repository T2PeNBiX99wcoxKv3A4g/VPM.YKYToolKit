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
    internal static partial class AvatarBatchUploadService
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

    }
}
#endif
