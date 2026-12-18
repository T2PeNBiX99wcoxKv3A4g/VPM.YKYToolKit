#if YKYTOOLKIT_VRC_AVATARS
using System;
using System.Linq;
using System.Reflection;
using io.github.ykysnk.Localization.Editor;
using io.github.ykysnk.utils;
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
        private const string ThemePath = "Packages/io.github.ykysnk.yky-toolkit/Editor/YkyToolkitTheme.uss";
        private const string TitleKey = "label.avatar_uploader.abort_window.title";
        private const string TitleFallback = "Avatar Upload Running";

        private static readonly MethodInfo? RepaintImmediatelyMethod = typeof(EditorWindow).GetMethod(
            "RepaintImmediately", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);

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
            rootVisualElement.UILocalize(false);

            var root = new VisualElement();
            root.AddToClassList("root");
            root.style.flexDirection = FlexDirection.Column;
            root.style.paddingTop = 10f;
            root.style.paddingBottom = 8f;
            root.style.paddingLeft = 10f;
            root.style.paddingRight = 10f;
            var theme = AssetDatabase.LoadAssetAtPath<StyleSheet>(ThemePath);
            if (theme != null) root.styleSheets.Add(theme);
            YkyTheme.Apply(root);
            rootVisualElement.Add(root);

            var title = new Label(AvatarUploaderText.L(TitleKey, TitleFallback));
            title.style.fontSize = 12f;
            title.style.unityFontStyleAndWeight = FontStyle.Bold;
            title.style.color = YkyTheme.Accent;
            title.style.marginTop = 0f;
            title.style.marginBottom = 3f;
            root.Add(title);

            _statusLabel = new Label();
            _statusLabel.AddToClassList("yky-hint");
            _statusLabel.style.whiteSpace = WhiteSpace.Normal;
            _statusLabel.style.marginLeft = 0f;
            _statusLabel.style.marginBottom = 6f;
            root.Add(_statusLabel);

            var buttonRow = new VisualElement();
            buttonRow.style.flexDirection = FlexDirection.Row;
            buttonRow.style.alignItems = Align.Center;
            buttonRow.style.marginTop = 0f;

            _abortAfterCurrentButton = new Button(RequestAbortAfterCurrent)
            {
                text = AvatarUploaderText.L("label.avatar_uploader.action.abort_after_current",
                    "Abort After Current")
            };
            _abortAfterCurrentButton.tooltip = AvatarUploaderText.L(
                "label.avatar_uploader.action.abort_after_current_tooltip",
                "Finish the current upload and stop before the next avatar");
            _abortAfterCurrentButton.style.flexGrow = 1f;
            _abortAfterCurrentButton.style.flexBasis = 0f;
            _abortAfterCurrentButton.style.flexShrink = 1f;
            _abortAfterCurrentButton.style.height = 26f;
            _abortAfterCurrentButton.style.marginTop = 0f;
            _abortAfterCurrentButton.style.marginBottom = 0f;
            _abortAfterCurrentButton.style.marginLeft = 0f;
            _abortAfterCurrentButton.style.marginRight = 3f;
            buttonRow.Add(_abortAfterCurrentButton);

            _abortImmediateButton = new Button(RequestAbortImmediate)
            {
                text = AvatarUploaderText.L("label.avatar_uploader.action.abort_immediate", "Abort Immediately")
            };
            _abortImmediateButton.tooltip = AvatarUploaderText.L(
                "label.avatar_uploader.action.abort_immediate_tooltip",
                "Stop at the next safe checkpoint without starting the next avatar");
            _abortImmediateButton.style.flexGrow = 1f;
            _abortImmediateButton.style.flexBasis = 0f;
            _abortImmediateButton.style.flexShrink = 1f;
            _abortImmediateButton.style.height = 26f;
            _abortImmediateButton.style.marginTop = 0f;
            _abortImmediateButton.style.marginBottom = 0f;
            _abortImmediateButton.style.marginLeft = 3f;
            _abortImmediateButton.style.marginRight = 0f;
            buttonRow.Add(_abortImmediateButton);

            root.Add(buttonRow);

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

        private void RepaintNow()
        {
            try
            {
                if (RepaintImmediatelyMethod != null)
                {
                    RepaintImmediatelyMethod.Invoke(this, null);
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
