#if YKYTOOLKIT_VRC_AVATARS
using System;
using System.Linq;
using io.github.ykysnk.Localization.Editor;
using io.github.ykysnk.utils;
using io.github.ykysnk.utils.NonUdon;
using UnityEditor;
using UnityEngine;
using UnityEngine.UIElements;

namespace io.github.ykysnk.ykyToolkit.Editor
{
    /// <summary>
    ///     Small floating utility window shown while a batch upload is running. It keeps the two abort controls on top
    ///     of the editor so they stay reachable while the VRChat SDK build progress is shown, and closes automatically
    ///     when the batch finishes.
    /// </summary>
    [InitializeOnLoad]
    internal sealed class AvatarUploadAbortWindow : EditorWindow
    {
        private const float WindowWidth = 460f;
        private const float WindowHeight = 128f;
        private const string TitleKey = "label.avatar_uploader.abort_window.title";
        private const string TitleFallback = "Avatar Upload Running";

        [SerializeField] private VisualTreeAsset? uxml;

        private static readonly Action<EditorWindow>? RepaintImmediatelyAction = CreateRepaintImmediatelyAction();

        private static AvatarUploadAbortWindow? _instance;
        private static bool _nativeWindowActive;

        private Label? _statusLabel;
        private Button? _abortAfterCurrentButton;
        private Button? _abortImmediateButton;
        private bool _uiBuilt;

        static AvatarUploadAbortWindow()
        {
            AvatarBatchUploadService.Changed += SyncVisibility;
            AssemblyReloadEvents.beforeAssemblyReload += Shutdown;
            EditorApplication.quitting += Shutdown;
            EditorApplication.delayCall += SyncVisibility;
        }

        private static void Shutdown()
        {
            if (_nativeWindowActive)
            {
                AvatarUploadAbortNativeWindow.Close();
                _nativeWindowActive = false;
            }
            CloseIfOpen();
        }

        private static void SyncVisibility()
        {
            if (Application.isBatchMode) return;
            if (AvatarBatchUploadService.IsUploading)
            {
                if (AvatarUploadAbortNativeWindow.IsSupported)
                {
                    if (!_nativeWindowActive)
                    {
                        _nativeWindowActive = AvatarUploadAbortNativeWindow.TryStart(
                            AvatarUploaderText.L(TitleKey, TitleFallback),
                            AvatarUploaderText.L("label.avatar_uploader.action.abort_after_current",
                                "Abort After Current"),
                            AvatarUploaderText.L("label.avatar_uploader.action.abort_immediate",
                                "Abort Immediately"),
                            BuildStatusText(),
                            TitleFallback,
                            "Abort After Current",
                            "Abort Immediately");
                    }
                    if (_nativeWindowActive)
                    {
                        CloseIfOpen();
                        return;
                    }
                }

                EnsureShown();
            }
            else
            {
                if (_nativeWindowActive)
                {
                    AvatarUploadAbortNativeWindow.Close();
                    _nativeWindowActive = false;
                }
                CloseIfOpen();
            }
        }

        private static string BuildStatusText()
        {
            var message = AvatarBatchUploadService.CurrentMessage ?? string.Empty;
            var avatar = AvatarBatchUploadService.CurrentAvatarName ?? string.Empty;
            return string.IsNullOrWhiteSpace(avatar) ? message : avatar + ": " + message;
        }

        private static void EnsureShown()
        {
            if (_instance == null)
            {
                _instance = Resources.FindObjectsOfTypeAll<AvatarUploadAbortWindow>()
                    .FirstOrDefault(window => window != null);
            }

            if (_instance != null)
            {
                _instance.UpdateUiState();
                _instance.RepaintNow();
                return;
            }

            var window = CreateInstance<AvatarUploadAbortWindow>();
            _instance = window;
            window.titleContent = new GUIContent(AvatarUploaderText.L(TitleKey, TitleFallback));
            window.minSize = new Vector2(340f, 96f);
            window.maxSize = new Vector2(900f, 260f);

            try
            {
                var main = EditorGUIUtility.GetMainWindowPosition();
                var x = main.width > 0f ? main.x + (main.width - WindowWidth) * 0.5f : 100f;
                var y = main.height > 0f ? main.y + 80f : 100f;
                window.position = new Rect(x, y, WindowWidth, WindowHeight);
            }
            catch (Exception)
            {
                window.position = new Rect(100f, 100f, WindowWidth, WindowHeight);
            }

            window.ShowUtility();
            window.UpdateUiState();
            window.RepaintNow();
        }

        private static void CloseIfOpen()
        {
            var window = _instance;
            _instance = null;
            if (window != null) window.Close();
        }

        private void OnEnable()
        {
            _instance = this;
            AvatarBatchUploadService.Changed += OnServiceChanged;
            EditorApplication.update += OnEditorUpdate;
        }

        private void OnDisable()
        {
            AvatarBatchUploadService.Changed -= OnServiceChanged;
            EditorApplication.update -= OnEditorUpdate;
            if (_instance == this) _instance = null;
            _uiBuilt = false;
        }

        private void OnServiceChanged()
        {
            if (this == null) return;
            UpdateUiState();
            RepaintNow();
        }

        private void OnEditorUpdate()
        {
            if (!AvatarBatchUploadService.IsUploading)
            {
                Close();
                return;
            }
        }

        private void CreateGUI()
        {
            rootVisualElement.Clear();

            var tree = uxml!.CloneTree();
            tree.UILocalize(false);
            tree.style.flexGrow = 1f;
            YkyTheme.Apply(tree);
            rootVisualElement.Add(tree);

            _statusLabel = tree.Q<Label>("statusLabel");
            _abortAfterCurrentButton = tree.Q<Button>("abortAfterCurrentButton");
            _abortImmediateButton = tree.Q<Button>("abortImmediateButton");

            if (_abortAfterCurrentButton != null)
                _abortAfterCurrentButton.clicked += RequestAbortAfterCurrent;
            if (_abortImmediateButton != null)
                _abortImmediateButton.clicked += RequestAbortImmediate;

            _uiBuilt = true;
            UpdateUiState();
            RepaintNow();
        }

        private void UpdateUiState()
        {
            if (!_uiBuilt) return;
            var busy = AvatarBatchUploadService.IsUploading;
            var abortRequested = AvatarBatchUploadService.AbortRequested;
            var immediateRequested = AvatarBatchUploadService.ImmediateAbortRequested;

            if (_statusLabel != null) _statusLabel.text = BuildStatusText();

            if (_abortAfterCurrentButton != null)
                _abortAfterCurrentButton.SetEnabled(busy && !abortRequested && !immediateRequested);
            if (_abortImmediateButton != null)
                _abortImmediateButton.SetEnabled(busy && !immediateRequested);
        }

        private void RequestAbortAfterCurrent()
        {
            try
            {
                AvatarBatchUploadService.RequestAbortAfterCurrent();
            }
            catch (Exception exception)
            {
                Utils.LogError(nameof(AvatarUploadAbortWindow),
                    $"Failed to request abort after current avatar: {exception.Message}");
            }
            UpdateUiState();
            RepaintNow();
        }

        private void RequestAbortImmediate()
        {
            try
            {
                AvatarBatchUploadService.RequestAbortImmediate();
            }
            catch (Exception exception)
            {
                Utils.LogError(nameof(AvatarUploadAbortWindow),
                    $"Failed to request immediate abort: {exception.Message}");
            }
            UpdateUiState();
            RepaintNow();
        }

        private static Action<EditorWindow>? CreateRepaintImmediatelyAction()
        {
            try
            {
                return ReflectionWrapper.GetDelegate<Action<EditorWindow>>(typeof(EditorWindow),
                    "RepaintImmediately");
            }
            catch (Exception)
            {
                return null;
            }
        }

        private void RepaintNow()
        {
            try
            {
                if (RepaintImmediatelyAction != null)
                {
                    RepaintImmediatelyAction(this);
                    return;
                }
            }
            catch (Exception)
            {
                // Fall back to the regular repaint below.
            }
            Repaint();
        }
    }
}
#endif
