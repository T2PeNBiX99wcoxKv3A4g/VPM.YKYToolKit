#if YKYTOOLKIT_VRC_AVATARS
using System;
using System.Collections.Generic;
using System.Reflection;
using io.github.ykysnk.utils;
using UnityEditor;
using UnityEditor.UIElements;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.UIElements;

namespace io.github.ykysnk.ykyToolkit.Editor
{
    /// <summary>
    ///     UI Toolkit Inspector for <see cref="AvatarUploadSettings" />. Edits avatar metadata, VRChat tags, project tags
    ///     and the thumbnail/capture camera while keeping the project registry in sync.
    /// </summary>
    [CustomEditor(typeof(AvatarUploadSettings))]
    public sealed partial class AvatarUploadSettingsEditor : UnityEditor.Editor
    {
        private const string KeyPrefix = "label.avatar_upload_settings.";
        private const string ThumbnailCameraName = "Avatar Upload Thumbnail Camera";

        [SerializeField] private VisualTreeAsset? uxml;
        [SerializeField] private VisualTreeAsset? captureWhitelistRowUxml;

        private static readonly Color WarningColor = new(0.96f, 0.70f, 0.24f, 1f);
        private static readonly Color ErrorColor = new(0.97f, 0.36f, 0.36f, 1f);
        private static readonly Color MutedColor = new(0.62f, 0.66f, 0.72f, 1f);

        private AvatarUploadSettings? _settings;
        private VisualElement? _root;
        private Label? _nameHint;
        private Button? _refreshStylesButton;
        private Label? _stylesLoadingLabel;
        private PopupField<string>? _primaryStylePopup;
        private PopupField<string>? _secondaryStylePopup;
        private Label? _secondaryHint;
        private Foldout? _contentWarningsFoldout;
        private Toggle[] _contentWarningToggles = Array.Empty<Toggle>();
        private Label? _vrchatTagsCountLabel;
        private VisualElement? _vrchatTagRows;
        private TextField? _vrchatTagInput;
        private Button? _vrchatTagAddButton;
        private VisualElement? _projectAssignedRows;
        private VisualElement? _projectAvailableRows;
        private TextField? _projectTagInput;
        private Button? _projectTagAddButton;
        private Image? _thumbnailImage;
        private Label? _thumbnailPlaceholder;
        private Label? _thumbnailPathLabel;
        private Button? _captureButton;
        private Button? _clearButton;
        private HelpBox? _cameraInfo;
        private HelpBox? _cameraInsideAvatarWarning;
        private HelpBox? _avatarRootWarning;
        private Label? _thumbnailMessageLabel;
        private ObjectField? _cameraField;
        private VisualElement? _captureWhitelistRows;
        private Label? _captureWhitelistEmptyLabel;
        private ObjectField? _captureWhitelistField;
        private Button? _captureWhitelistAddButton;
        private Button? _captureWhitelistAutoDetectButton;
        private Label? _captureWhitelistMessageLabel;
        private VisualElement? _backgroundColorRow;
        private ColorField? _backgroundColorField;
        private Toggle? _fillBackgroundToggle;

        private string _newVrchatTag = string.Empty;
        private string _newProjectTag = string.Empty;
        private string _thumbnailMessage = string.Empty;
        private MessageType _thumbnailMessageType = MessageType.None;
        private string _captureWhitelistMessage = string.Empty;
        private MessageType _captureWhitelistMessageType = MessageType.None;
        private List<string> _primaryStyleLabels = new();
        private List<string> _primaryStyleIds = new();
        private List<string> _secondaryStyleLabels = new();
        private List<string> _secondaryStyleIds = new();
        private List<string> _visibilityLabels = new();
        private bool _updatingStylePopups;
        private bool _built;

    }
}
#endif
