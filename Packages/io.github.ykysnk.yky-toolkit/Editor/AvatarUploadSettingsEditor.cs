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
    public sealed class AvatarUploadSettingsEditor : UnityEditor.Editor
    {
        private const string KeyPrefix = "label.avatar_upload_settings.";
        private const string ThemePath = "Packages/io.github.ykysnk.yky-toolkit/Editor/YkyToolkitTheme.uss";
        private const string ThumbnailCameraName = "Avatar Upload Thumbnail Camera";
        private const float ThumbnailPreviewWidth = 220f;
        private const float ThumbnailPreviewHeight = 165f;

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
        private ObjectField? _captureWhitelistField;
        private Button? _captureWhitelistAddButton;
        private VisualElement? _backgroundColorRow;
        private ColorField? _backgroundColorField;
        private Toggle? _fillBackgroundToggle;

        private string _newVrchatTag = string.Empty;
        private string _newProjectTag = string.Empty;
        private string _thumbnailMessage = string.Empty;
        private MessageType _thumbnailMessageType = MessageType.None;
        private List<string> _primaryStyleLabels = new();
        private List<string> _primaryStyleIds = new();
        private List<string> _secondaryStyleLabels = new();
        private List<string> _secondaryStyleIds = new();
        private List<string> _visibilityLabels = new();
        private bool _updatingStylePopups;
        private bool _built;

        private void OnEnable()
        {
            AvatarUploadStyleCatalog.Changed += OnStylesChanged;
            AvatarUploadRegistryStore.Changed += OnRegistryChanged;
            if (!AvatarUploadStyleCatalog.Loaded && !AvatarUploadStyleCatalog.Loading)
                AvatarUploadStyleCatalog.RequestRefresh();
        }

        private void OnDisable()
        {
            AvatarUploadStyleCatalog.Changed -= OnStylesChanged;
            AvatarUploadRegistryStore.Changed -= OnRegistryChanged;
            _built = false;
        }

        private void OnRegistryChanged()
        {
            if (!_built || _settings == null) return;
            RebuildProjectTagRows();
        }

        public override VisualElement CreateInspectorGUI()
        {
            _settings = target as AvatarUploadSettings;
            _built = false;

            var root = new VisualElement();
            _root = root;
            var theme = AssetDatabase.LoadAssetAtPath<StyleSheet>(ThemePath);
            if (theme != null) root.styleSheets.Add(theme);
            root.AddToClassList("root");
            root.style.paddingTop = 8f;
            root.style.paddingBottom = 8f;
            root.style.paddingLeft = 8f;
            root.style.paddingRight = 8f;
            YkyTheme.Apply(root);

            if (_settings == null || _settings.gameObject == null) return root;

            serializedObject.Update();

            if (FindAvatarDescriptor(_settings.gameObject) == null)
            {
                _avatarRootWarning = new HelpBox(
                    T("warning.avatar_root",
                        "Attach this component to the avatar root with a VRCAvatarDescriptor. Some upload features require the descriptor on the same GameObject."),
                    HelpBoxMessageType.Warning);
                root.Add(_avatarRootWarning);
            }

            root.Add(CreateBasicCard());
            root.Add(CreateContentWarningsCard());
            root.Add(CreateContentCard());
            root.Add(CreateThumbnailCard());

            _built = true;
            RefreshStyleFields();
            RefreshDerivedFields();
            RebuildVrchatTagRows();
            RebuildProjectTagRows();
            RefreshThumbnailUi();
            root.AddToClassList("yky-inspector");
            YkyStyles.StyleHelpBoxes(root);
            return root;
        }

        // ---------- cards ----------

        private VisualElement CreateBasicCard()
        {
            var card = CreateCard();

            var nameField = new TextField(T("label.avatar_name", "Avatar Name"))
            {
                value = _settings!.avatarName ?? string.Empty
            };
            nameField.style.marginTop = 2f;
            nameField.style.marginBottom = 2f;
            nameField.RegisterValueChangedCallback(evt =>
            {
                var value = evt.newValue ?? string.Empty;
                ApplyChange(so => so.FindProperty("avatarName").stringValue = value);
                RefreshDerivedFields();
            });
            card.Add(nameField);

            _nameHint = CreateHintLabel();
            _nameHint.style.marginLeft = 2f;
            _nameHint.style.marginBottom = 4f;
            card.Add(_nameHint);

            _visibilityLabels = new List<string>
            {
                T("label.visibility.private", "Private"),
                T("label.visibility.public", "Public")
            };
            var visibilityIndex = _settings.visibility == AvatarUploadVisibility.Public ? 1 : 0;
            var visibilityPopup = new PopupField<string>(T("label.visibility", "Visibility"),
                _visibilityLabels, Mathf.Clamp(visibilityIndex, 0, _visibilityLabels.Count - 1));
            visibilityPopup.style.marginTop = 2f;
            visibilityPopup.style.marginBottom = 2f;
            visibilityPopup.RegisterValueChangedCallback(evt =>
            {
                var index = _visibilityLabels.IndexOf(evt.newValue);
                if (index < 0) return;
                ApplyChange(so => so.FindProperty("visibility").enumValueIndex = Mathf.Clamp(index, 0, 1));
            });
            card.Add(visibilityPopup);

            var platformTitle = CreateSectionTitle(T("label.upload_platforms", "Upload Platforms"), out _, out _);
            platformTitle.style.marginTop = 8f;
            card.Add(platformTitle);

            var platformRow = new VisualElement();
            platformRow.style.flexDirection = FlexDirection.Row;
            platformRow.style.flexWrap = Wrap.Wrap;
            platformRow.style.alignItems = Align.Center;
            platformRow.style.marginTop = 0f;
            platformRow.style.marginBottom = 2f;
            AddPlatformToggle(platformRow, "supportWindows", T("label.support_windows", "Windows"),
                _settings.supportWindows);
            AddPlatformToggle(platformRow, "supportAndroid", T("label.support_android", "Android"),
                _settings.supportAndroid);
            AddPlatformToggle(platformRow, "supportIOS", T("label.support_ios", "iOS"), _settings.supportIOS);
            card.Add(platformRow);
            card.Add(CreateHintLabel(T("label.upload_platforms.help",
                "Avatars are skipped when uploading to a platform that is not enabled here.")));

            _primaryStylePopup = new PopupField<string>(T("label.primary_style", "Primary Style"),
                new List<string> { T("label.style.not_specified", "Not Specified") }, 0);
            _primaryStylePopup.style.marginTop = 6f;
            _primaryStylePopup.style.marginBottom = 2f;
            _primaryStylePopup.RegisterValueChangedCallback(OnPrimaryStyleChanged);
            card.Add(_primaryStylePopup);

            _secondaryStylePopup = new PopupField<string>(T("label.secondary_style", "Secondary Style"),
                new List<string> { T("label.style.not_specified", "Not Specified") }, 0);
            _secondaryStylePopup.style.marginTop = 2f;
            _secondaryStylePopup.style.marginBottom = 2f;
            _secondaryStylePopup.RegisterValueChangedCallback(OnSecondaryStyleChanged);
            card.Add(_secondaryStylePopup);

            _secondaryHint = CreateHintLabel();
            _secondaryHint.style.marginLeft = 2f;
            card.Add(_secondaryHint);

            var styleActions = new VisualElement();
            styleActions.style.flexDirection = FlexDirection.Row;
            styleActions.style.alignItems = Align.Center;
            styleActions.style.marginTop = 4f;
            _refreshStylesButton = new Button(() => AvatarUploadStyleCatalog.RequestRefresh())
            {
                text = T("label.style.refresh", "Refresh Styles")
            };
            _refreshStylesButton.style.marginLeft = 0f;
            _refreshStylesButton.style.marginRight = 6f;
            styleActions.Add(_refreshStylesButton);

            _stylesLoadingLabel = CreateHintLabel();
            _stylesLoadingLabel.text = T("label.style.loading", "Loading VRChat avatar styles...");
            _stylesLoadingLabel.style.marginLeft = 0f;
            _stylesLoadingLabel.style.marginRight = 0f;
            _stylesLoadingLabel.style.flexShrink = 1f;
            styleActions.Add(_stylesLoadingLabel);
            card.Add(styleActions);

            return card;
        }

        private VisualElement CreateContentWarningsCard()
        {
            var card = new VisualElement();
            card.AddToClassList("yky-foldout-card");

            _contentWarningsFoldout = new Foldout
            {
                text = T("label.content_warnings", "Content Warnings"),
                value = false
            };
            _contentWarningsFoldout.style.marginTop = 0f;
            _contentWarningsFoldout.style.marginBottom = 0f;
            _contentWarningsFoldout.style.marginLeft = 0f;
            _contentWarningsFoldout.style.marginRight = 0f;

            var warningsHelp = CreateHintLabel(T("label.content_warnings.help",
                "Content warning tags are uploaded to VRChat with the avatar metadata."));
            warningsHelp.style.marginLeft = 0f;
            _contentWarningsFoldout.contentContainer.Add(warningsHelp);

            var toggleContainer = new VisualElement();
            toggleContainer.style.marginTop = 2f;
            toggleContainer.style.marginLeft = 2f;
            var warnings = AvatarUploaderMetadata.ContentWarnings;
            _contentWarningToggles = new Toggle[warnings.Length];
            for (var i = 0; i < warnings.Length; i++)
            {
                var warning = warnings[i].Warning;
                var label = warnings[i].Label;
                var toggle = new Toggle(label)
                {
                    value = (_settings!.contentWarnings & warning) != 0
                };
                toggle.style.marginTop = 0f;
                toggle.style.marginBottom = 1f;
                toggle.style.marginLeft = 0f;
                toggle.style.marginRight = 0f;
                toggle.RegisterValueChangedCallback(evt =>
                {
                    var selected = evt.newValue;
                    ApplyChange(so =>
                    {
                        var prop = so.FindProperty("contentWarnings");
                        var flags = (AvatarContentWarning)prop.intValue;
                        if (selected) flags |= warning;
                        else flags &= ~warning;
                        prop.intValue = (int)flags;
                    });
                    RefreshDerivedFields();
                });
                _contentWarningToggles[i] = toggle;
                toggleContainer.Add(toggle);
            }
            _contentWarningsFoldout.contentContainer.Add(toggleContainer);
            card.Add(_contentWarningsFoldout);
            return card;
        }

        private VisualElement CreateContentCard()
        {
            var card = CreateCard();

            card.Add(CreateSectionTitle(T("label.vrchat_tags", "VRChat Tags"), out var tagsTitleRow,
                out _vrchatTagsCountLabel));
            _vrchatTagsCountLabel!.style.fontSize = 10f;
            _vrchatTagsCountLabel.style.color = MutedColor;
            _vrchatTagsCountLabel.style.marginLeft = 6f;
            tagsTitleRow.Add(_vrchatTagsCountLabel);
            card.Add(CreateHintLabel(T("label.vrchat_tags.help",
                "Author tags are uploaded to VRChat as author_tag_<name>. Spaces become underscores.")));

            _vrchatTagRows = new VisualElement();
            _vrchatTagRows.style.marginTop = 2f;
            card.Add(_vrchatTagRows);

            var vrchatInputRow = CreateInputRow();
            _vrchatTagInput = new TextField
            {
                value = _newVrchatTag
            };
            _vrchatTagInput.AddToClassList("yky-input");
            _vrchatTagInput.style.flexGrow = 1f;
            _vrchatTagInput.style.flexShrink = 1f;
            _vrchatTagInput.style.marginTop = 0f;
            _vrchatTagInput.style.marginBottom = 0f;
            _vrchatTagInput.style.marginLeft = 0f;
            _vrchatTagInput.style.marginRight = 6f;
            _vrchatTagInput.RegisterValueChangedCallback(evt =>
            {
                _newVrchatTag = evt.newValue ?? string.Empty;
                RefreshAddButtonStates();
            });
            _vrchatTagInput.RegisterCallback<KeyDownEvent>(evt =>
            {
                if (evt.keyCode != KeyCode.Return && evt.keyCode != KeyCode.KeypadEnter) return;
                evt.StopPropagation();
                AddVrchatTagFromInput();
            });
            vrchatInputRow.Add(_vrchatTagInput);

            _vrchatTagAddButton = new Button(AddVrchatTagFromInput)
            {
                text = T("label.add", "Add")
            };
            _vrchatTagAddButton.style.minWidth = 58f;
            _vrchatTagAddButton.style.marginLeft = 0f;
            _vrchatTagAddButton.style.marginRight = 0f;
            vrchatInputRow.Add(_vrchatTagAddButton);
            card.Add(vrchatInputRow);

            card.Add(CreateDivider());

            card.Add(CreateSectionTitle(T("label.project_tags", "Project Tags"), out _, out _));
            card.Add(CreateHintLabel(T("label.project_tags.help",
                "Project tags are local categories saved in this project. They filter the batch uploader and are not uploaded to VRChat.")));

            var assignedHeader = new Label(T("label.project_tags.assigned", "Tags on this avatar"));
            assignedHeader.style.fontSize = 10f;
            assignedHeader.style.color = MutedColor;
            assignedHeader.style.marginTop = 4f;
            assignedHeader.style.marginBottom = 2f;
            card.Add(assignedHeader);

            _projectAssignedRows = new VisualElement();
            card.Add(_projectAssignedRows);

            var availableHeader = new Label(T("label.project_tags.available", "Project tags"));
            availableHeader.style.fontSize = 10f;
            availableHeader.style.color = MutedColor;
            availableHeader.style.marginTop = 6f;
            availableHeader.style.marginBottom = 2f;
            card.Add(availableHeader);

            _projectAvailableRows = new VisualElement();
            card.Add(_projectAvailableRows);

            var projectInputRow = CreateInputRow();
            _projectTagInput = new TextField
            {
                value = _newProjectTag
            };
            _projectTagInput.style.flexGrow = 1f;
            _projectTagInput.style.flexShrink = 1f;
            _projectTagInput.style.marginTop = 0f;
            _projectTagInput.style.marginBottom = 0f;
            _projectTagInput.style.marginLeft = 0f;
            _projectTagInput.style.marginRight = 6f;
            _projectTagInput.RegisterValueChangedCallback(evt =>
            {
                _newProjectTag = evt.newValue ?? string.Empty;
                RefreshAddButtonStates();
            });
            _projectTagInput.RegisterCallback<KeyDownEvent>(evt =>
            {
                if (evt.keyCode != KeyCode.Return && evt.keyCode != KeyCode.KeypadEnter) return;
                evt.StopPropagation();
                AddProjectTagFromInput();
            });
            projectInputRow.Add(_projectTagInput);

            _projectTagAddButton = new Button(AddProjectTagFromInput)
            {
                text = T("label.project_tags.add", "Add Project Tag")
            };
            _projectTagAddButton.style.marginLeft = 0f;
            _projectTagAddButton.style.marginRight = 0f;
            projectInputRow.Add(_projectTagAddButton);
            card.Add(projectInputRow);

            card.Add(CreateDivider());

            card.Add(CreateSectionTitle(T("label.description", "Description"), out _, out _));
            var descriptionField = new TextField
            {
                value = _settings!.description ?? string.Empty,
                multiline = true
            };
            descriptionField.style.minHeight = 72f;
            descriptionField.style.marginTop = 2f;
            descriptionField.style.marginBottom = 2f;
            descriptionField.style.marginLeft = 0f;
            descriptionField.style.marginRight = 0f;
            descriptionField.RegisterValueChangedCallback(evt =>
            {
                var value = evt.newValue ?? string.Empty;
                ApplyChange(so => so.FindProperty("description").stringValue = value);
            });
            card.Add(descriptionField);

            return card;
        }

        private VisualElement CreateThumbnailCard()
        {
            var card = CreateCard();

            card.Add(CreateSectionTitle(T("label.thumbnail", "Thumbnail"), out _, out _));

            var previewBox = new VisualElement();
            previewBox.style.width = ThumbnailPreviewWidth;
            previewBox.style.height = ThumbnailPreviewHeight;
            previewBox.style.alignSelf = Align.FlexStart;
            previewBox.style.alignItems = Align.Center;
            previewBox.style.justifyContent = Justify.Center;
            previewBox.style.backgroundColor = new Color(0f, 0f, 0f, 0.18f);
            previewBox.style.borderTopLeftRadius = 4f;
            previewBox.style.borderTopRightRadius = 4f;
            previewBox.style.borderBottomLeftRadius = 4f;
            previewBox.style.borderBottomRightRadius = 4f;
            previewBox.style.overflow = Overflow.Hidden;
            previewBox.style.marginTop = 2f;
            previewBox.style.marginBottom = 4f;

            _thumbnailImage = new Image
            {
                scaleMode = ScaleMode.ScaleToFit
            };
            _thumbnailImage.style.width = Length.Percent(100f);
            _thumbnailImage.style.height = Length.Percent(100f);
            _thumbnailImage.style.display = DisplayStyle.None;
            previewBox.Add(_thumbnailImage);

            _thumbnailPlaceholder = new Label(T("label.thumbnail.none", "No thumbnail"));
            _thumbnailPlaceholder.AddToClassList("yky-hint");
            _thumbnailPlaceholder.style.unityTextAlign = TextAnchor.MiddleCenter;
            _thumbnailPlaceholder.style.whiteSpace = WhiteSpace.Normal;
            previewBox.Add(_thumbnailPlaceholder);
            card.Add(previewBox);

            _thumbnailPathLabel = CreateHintLabel();
            _thumbnailPathLabel.style.marginLeft = 2f;
            _thumbnailPathLabel.style.marginBottom = 4f;
            card.Add(_thumbnailPathLabel);

            var buttonRow = new VisualElement();
            buttonRow.style.flexDirection = FlexDirection.Row;
            buttonRow.style.flexWrap = Wrap.Wrap;
            buttonRow.style.marginTop = 2f;
            buttonRow.style.marginBottom = 4f;

            var selectButton = new Button(() =>
            {
                FlushPendingChanges(_settings!);
                SelectThumbnailImage(_settings!);
                serializedObject.Update();
                RefreshThumbnailUi();
            })
            {
                text = T("label.thumbnail.select_image", "Select Image...")
            };
            StyleActionButton(selectButton);
            buttonRow.Add(selectButton);

            _captureButton = new Button(() =>
            {
                FlushPendingChanges(_settings!);
                if (AvatarUploadThumbnailUtility.CaptureFromScene(_settings!))
                    SetThumbnailMessage(string.Empty, MessageType.None);
                else
                    SetThumbnailMessage(T("label.thumbnail.capture_failed",
                        "Failed to capture the thumbnail. Check the Capture Camera and the Console for details."), MessageType.Error);
                serializedObject.Update();
                RefreshThumbnailUi();
            })
            {
                text = T("label.thumbnail.capture", "Capture In Scene")
            };
            StyleActionButton(_captureButton);
            buttonRow.Add(_captureButton);

            _clearButton = new Button(() =>
            {
                FlushPendingChanges(_settings!);
                AvatarUploadThumbnailUtility.ClearThumbnail(_settings!);
                SetThumbnailMessage(string.Empty, MessageType.None);
                serializedObject.Update();
                RefreshThumbnailUi();
            })
            {
                text = T("label.thumbnail.clear", "Clear")
            };
            StyleActionButton(_clearButton);
            buttonRow.Add(_clearButton);
            card.Add(buttonRow);

            _thumbnailMessageLabel = new Label();
            _thumbnailMessageLabel.style.whiteSpace = WhiteSpace.Normal;
            _thumbnailMessageLabel.style.fontSize = 10f;
            _thumbnailMessageLabel.style.marginTop = 2f;
            _thumbnailMessageLabel.style.marginBottom = 2f;
            _thumbnailMessageLabel.style.display = DisplayStyle.None;
            card.Add(_thumbnailMessageLabel);

            _cameraInfo = new HelpBox(
                T("label.thumbnail.camera_required",
                    "Assign a Capture Camera or create one in the scene outside the avatar before capturing."),
                HelpBoxMessageType.Info);
            _cameraInfo.style.marginTop = 4f;
            _cameraInfo.style.marginBottom = 4f;
            card.Add(_cameraInfo);

            _cameraField = new ObjectField
            {
                label = T("label.thumbnail.camera", "Capture Camera"),
                objectType = typeof(Camera),
                allowSceneObjects = true,
                value = _settings!.thumbnailCamera
            };
            _cameraField.style.marginTop = 2f;
            _cameraField.style.marginBottom = 2f;
            _cameraField.RegisterValueChangedCallback(evt =>
            {
                var camera = evt.newValue as Camera;
                ApplyChange(so => so.FindProperty("thumbnailCamera").objectReferenceValue = camera);
                RefreshThumbnailUi();
            });
            card.Add(_cameraField);

            _cameraInsideAvatarWarning = new HelpBox(
                T("label.thumbnail.camera_inside_avatar",
                    "This camera is inside the avatar and will be included in the uploaded avatar. Use a scene camera outside the avatar instead."),
                HelpBoxMessageType.Warning);
            _cameraInsideAvatarWarning.style.marginTop = 2f;
            _cameraInsideAvatarWarning.style.marginBottom = 4f;
            _cameraInsideAvatarWarning.style.display = DisplayStyle.None;
            card.Add(_cameraInsideAvatarWarning);

            var createCameraButton = new Button(() =>
            {
                FlushPendingChanges(_settings!);
                CreateSceneCaptureCamera(_settings!);
                serializedObject.Update();
                RefreshThumbnailUi();
            })
            {
                text = T("label.thumbnail.create_camera", "Create Scene Capture Camera")
            };
            createCameraButton.style.marginLeft = 0f;
            createCameraButton.style.marginRight = 0f;
            createCameraButton.style.marginTop = 4f;
            createCameraButton.style.marginBottom = 4f;
            card.Add(createCameraButton);

            var cameraNote = CreateHintLabel(T("label.thumbnail.camera_note",
                "The Capture Camera transform and the background/post-processing options are saved with this component. The capture camera can live in the scene outside the avatar; cameras inside the avatar are uploaded with it."));
            cameraNote.style.marginLeft = 0f;
            card.Add(cameraNote);

            card.Add(CreateDivider());

            card.Add(CreateSectionTitle(T("label.capture_whitelist", "Capture Whitelist"), out _, out _));
            card.Add(CreateHintLabel(T("label.capture_whitelist.help",
                "Non-avatar objects are hidden during Capture In Scene and auto capture. Add scene GameObjects here to keep them visible in the thumbnail. Click an entry to jump to its object. Directional Light objects in the same scene are added to the whitelist automatically when the component is added.")));

            _captureWhitelistRows = new VisualElement();
            card.Add(_captureWhitelistRows);

            var whitelistInputRow = CreateInputRow();
            _captureWhitelistField = new ObjectField
            {
                label = T("label.capture_whitelist.object", "Scene Object"),
                objectType = typeof(GameObject),
                allowSceneObjects = true,
                value = null
            };
            _captureWhitelistField.style.flexGrow = 1f;
            _captureWhitelistField.style.flexShrink = 1f;
            _captureWhitelistField.style.minWidth = 0f;
            _captureWhitelistField.style.marginTop = 0f;
            _captureWhitelistField.style.marginBottom = 0f;
            _captureWhitelistField.style.marginLeft = 0f;
            _captureWhitelistField.style.marginRight = 6f;
            _captureWhitelistField.RegisterValueChangedCallback(_ => RefreshCaptureWhitelistFieldState());
            whitelistInputRow.Add(_captureWhitelistField);

            _captureWhitelistAddButton = new Button(AddCaptureWhitelistFromField)
            {
                text = T("label.add", "Add")
            };
            StyleRowButton(_captureWhitelistAddButton);
            whitelistInputRow.Add(_captureWhitelistAddButton);
            card.Add(whitelistInputRow);

            card.Add(CreateDivider());

            _fillBackgroundToggle = new Toggle(T("label.fill_background", "Fill Background"))
            {
                value = _settings.fillBackground
            };
            _fillBackgroundToggle.style.marginTop = 2f;
            _fillBackgroundToggle.style.marginBottom = 2f;
            _fillBackgroundToggle.RegisterValueChangedCallback(evt =>
            {
                var value = evt.newValue;
                ApplyChange(so => so.FindProperty("fillBackground").boolValue = value);
                RefreshDerivedFields();
            });
            card.Add(_fillBackgroundToggle);

            _backgroundColorRow = new VisualElement();
            _backgroundColorRow.style.flexDirection = FlexDirection.Row;
            _backgroundColorRow.style.alignItems = Align.Center;
            _backgroundColorRow.style.marginTop = 2f;
            _backgroundColorRow.style.marginBottom = 2f;
            _backgroundColorRow.style.marginLeft = 12f;

            _backgroundColorField = new ColorField(T("label.background_color", "Background Color"))
            {
                showAlpha = false
            };
            _backgroundColorField.style.flexGrow = 1f;
            _backgroundColorField.style.marginTop = 0f;
            _backgroundColorField.style.marginBottom = 0f;
            var initialColor = _settings.backgroundColor;
            initialColor.a = 1f;
            _backgroundColorField.SetValueWithoutNotify(initialColor);
            _backgroundColorField.RegisterValueChangedCallback(evt =>
            {
                var color = evt.newValue;
                if (color.a != 1f)
                {
                    color.a = 1f;
                    _backgroundColorField.SetValueWithoutNotify(color);
                }
                ApplyChange(so => so.FindProperty("backgroundColor").colorValue = color);
            });
            _backgroundColorRow.Add(_backgroundColorField);
            card.Add(_backgroundColorRow);

            var postProcessingToggle = new Toggle(T("label.use_post_processing", "Use Post Processing"))
            {
                value = _settings.usePostProcessing
            };
            postProcessingToggle.style.marginTop = 4f;
            postProcessingToggle.style.marginBottom = 2f;
            postProcessingToggle.RegisterValueChangedCallback(evt =>
            {
                var value = evt.newValue;
                ApplyChange(so => so.FindProperty("usePostProcessing").boolValue = value);
            });
            card.Add(postProcessingToggle);

            return card;
        }

        // ---------- style fields ----------

        private void OnStylesChanged()
        {
            if (!_built) return;
            EditorApplication.delayCall += () =>
            {
                if (this == null || !_built || _root == null) return;
                RefreshStyleFields();
            };
        }

        private void RefreshStyleFields()
        {
            if (_settings == null) return;
            _updatingStylePopups = true;
            try
            {
                BuildStyleOptions(_settings.primaryStyleId, out _primaryStyleLabels, out _primaryStyleIds);
                if (_primaryStylePopup != null)
                {
                    _primaryStylePopup.choices = new List<string>(_primaryStyleLabels);
                    var primaryLabel = StyleLabelForId(_settings.primaryStyleId, _primaryStyleLabels, _primaryStyleIds);
                    _primaryStylePopup.SetValueWithoutNotify(primaryLabel);
                    _primaryStylePopup.SetEnabled(true);
                }

                BuildStyleOptions(_settings.secondaryStyleId, out _secondaryStyleLabels, out _secondaryStyleIds);
                if (_secondaryStylePopup != null)
                {
                    _secondaryStylePopup.choices = new List<string>(_secondaryStyleLabels);
                    var secondaryLabel = StyleLabelForId(_settings.secondaryStyleId, _secondaryStyleLabels, _secondaryStyleIds);
                    _secondaryStylePopup.SetValueWithoutNotify(secondaryLabel);
                    _secondaryStylePopup.SetEnabled(!string.IsNullOrEmpty(_settings.primaryStyleId));
                }
            }
            finally
            {
                _updatingStylePopups = false;
            }

            if (_refreshStylesButton != null) _refreshStylesButton.SetEnabled(!AvatarUploadStyleCatalog.Loading);
            if (_stylesLoadingLabel != null)
                _stylesLoadingLabel.style.display = AvatarUploadStyleCatalog.Loading
                    ? DisplayStyle.Flex
                    : DisplayStyle.None;
            if (_secondaryHint != null)
            {
                _secondaryHint.text = T("label.style.secondary_hint",
                    "Select a Primary Style first to choose a Secondary Style.");
                _secondaryHint.style.display = string.IsNullOrEmpty(_settings.primaryStyleId)
                    ? DisplayStyle.Flex
                    : DisplayStyle.None;
            }
        }

        private void OnPrimaryStyleChanged(ChangeEvent<string> evt)
        {
            if (_updatingStylePopups || _settings == null) return;
            var index = _primaryStyleLabels.IndexOf(evt.newValue);
            if (index < 0 || index >= _primaryStyleIds.Count) return;
            var newId = _primaryStyleIds[index];

            ApplyChange(so =>
            {
                so.FindProperty("primaryStyleId").stringValue = newId;
                if (string.IsNullOrEmpty(newId))
                    so.FindProperty("secondaryStyleId").stringValue = string.Empty;
            });
            // Reload from the serialized object so the cleared secondary style is reflected immediately.
            serializedObject.Update();
            RefreshStyleFields();
        }

        private void OnSecondaryStyleChanged(ChangeEvent<string> evt)
        {
            if (_updatingStylePopups || _settings == null) return;
            var index = _secondaryStyleLabels.IndexOf(evt.newValue);
            if (index < 0 || index >= _secondaryStyleIds.Count) return;
            if (string.IsNullOrEmpty(_settings.primaryStyleId))
            {
                RefreshStyleFields();
                return;
            }
            var newId = _secondaryStyleIds[index];
            ApplyChange(so => so.FindProperty("secondaryStyleId").stringValue = newId);
        }

        private static void BuildStyleOptions(string? currentId, out List<string> labels, out List<string> ids)
        {
            labels = new List<string> { T("label.style.not_specified", "Not Specified") };
            ids = new List<string> { string.Empty };
            var normalizedId = currentId ?? string.Empty;

            foreach (var style in AvatarUploadStyleCatalog.Styles)
            {
                var styleId = style.ID ?? string.Empty;
                if (styleId.Length == 0) continue;
                if (ids.Contains(styleId)) continue;
                ids.Add(styleId);
                labels.Add(string.IsNullOrWhiteSpace(style.StyleName) ? styleId : style.StyleName);
            }

            if (normalizedId.Length > 0 && !ids.Contains(normalizedId))
            {
                ids.Add(normalizedId);
                labels.Add(Tf("label.style.unknown", "(Unknown) {0}", normalizedId));
            }
        }

        private static string StyleLabelForId(string? currentId, List<string> labels, List<string> ids)
        {
            var normalizedId = currentId ?? string.Empty;
            var index = ids.IndexOf(normalizedId);
            if (index < 0) index = 0;
            return index < labels.Count ? labels[index] : labels[0];
        }

        // ---------- tag lists ----------

        private void RebuildVrchatTagRows()
        {
            if (_vrchatTagRows == null || _settings == null) return;
            _vrchatTagRows.Clear();
            var tags = _settings.vrchatTags ?? new List<string>();
            if (_vrchatTagsCountLabel != null)
                _vrchatTagsCountLabel.text = Tf("label.vrchat_tags.count", "{0} Tag(s)", tags.Count);

            foreach (var raw in tags)
            {
                var value = raw ?? string.Empty;
                var row = CreateListRow();
                var label = new Label(AvatarUploaderMetadata.DisplayAuthorTag(value));
                label.style.flexGrow = 1f;
                label.style.flexShrink = 1f;
                label.style.minWidth = 0f;
                label.style.unityTextAlign = TextAnchor.MiddleLeft;
                row.Add(label);

                var remove = new Button(() => RemoveVrchatTag(value))
                {
                    text = T("label.remove", "Remove")
                };
                StyleRowButton(remove);
                row.Add(remove);
                _vrchatTagRows.Add(row);
            }
        }

        private void AddVrchatTagFromInput()
        {
            if (_settings == null) return;
            var normalized = AvatarUploaderMetadata.NormalizeAuthorTag(_newVrchatTag);
            if (normalized.Length == 0) return;

            var existing = _settings.vrchatTags ?? new List<string>();
            foreach (var raw in existing)
            {
                if (string.Equals(AvatarUploaderMetadata.NormalizeAuthorTag(raw), normalized,
                        StringComparison.OrdinalIgnoreCase))
                    return;
            }

            ApplyChange(so =>
            {
                var prop = so.FindProperty("vrchatTags");
                var index = prop.arraySize;
                prop.InsertArrayElementAtIndex(index);
                prop.GetArrayElementAtIndex(index).stringValue = normalized;
            });
            _newVrchatTag = string.Empty;
            if (_vrchatTagInput != null) _vrchatTagInput.SetValueWithoutNotify(string.Empty);
            RefreshAddButtonStates();
            RebuildVrchatTagRows();
        }

        private void RemoveVrchatTag(string tag)
        {
            if (_settings == null) return;
            ApplyChange(so =>
            {
                var prop = so.FindProperty("vrchatTags");
                for (var i = prop.arraySize - 1; i >= 0; i--)
                {
                    var value = prop.GetArrayElementAtIndex(i).stringValue ?? string.Empty;
                    if (!string.Equals(value, tag, StringComparison.OrdinalIgnoreCase)) continue;
                    prop.DeleteArrayElementAtIndex(i);
                    break;
                }
            });
            RebuildVrchatTagRows();
        }

        private void RebuildProjectTagRows()
        {
            if (_settings == null) return;
            if (_projectAssignedRows != null)
            {
                _projectAssignedRows.Clear();
                var assigned = _settings.projectTags ?? new List<string>();
                foreach (var raw in assigned)
                {
                    var tag = AvatarUploaderMetadata.NormalizeProjectTag(raw);
                    if (tag.Length == 0) continue;
                    var row = CreateListRow();
                    var label = new Label(tag);
                    label.style.flexGrow = 1f;
                    label.style.flexShrink = 1f;
                    label.style.minWidth = 0f;
                    label.style.unityTextAlign = TextAnchor.MiddleLeft;
                    row.Add(label);

                    var remove = new Button(() => RemoveProjectTagFromComponent(tag))
                    {
                        text = T("label.remove", "Remove")
                    };
                    StyleRowButton(remove);
                    row.Add(remove);
                    _projectAssignedRows.Add(row);
                }
            }

            if (_projectAvailableRows != null)
            {
                _projectAvailableRows.Clear();
                var registry = AvatarUploadRegistryStore.EnsureRegistry();
                var globalTags = registry != null ? registry.projectTags : null;
                if (globalTags != null && globalTags.Count > 0)
                {
                    var anyAvailable = false;
                    foreach (var raw in globalTags)
                    {
                        var tag = AvatarUploaderMetadata.NormalizeProjectTag(raw);
                        if (tag.Length == 0) continue;
                        if (HasProjectTag(_settings.projectTags, tag)) continue;
                        anyAvailable = true;
                        var row = CreateListRow();
                        var label = new Label(tag);
                        label.style.flexGrow = 1f;
                        label.style.flexShrink = 1f;
                        label.style.minWidth = 0f;
                        label.style.unityTextAlign = TextAnchor.MiddleLeft;
                        row.Add(label);

                        var add = new Button(() => AddProjectTagToComponent(tag))
                        {
                            text = T("label.add", "Add")
                        };
                        StyleRowButton(add);
                        row.Add(add);
                        _projectAvailableRows.Add(row);
                    }

                    if (!anyAvailable)
                    {
                        var noneAvailable = CreateHintLabel(T("label.project_tags.none_available",
                            "All project tags are already assigned."));
                        noneAvailable.style.marginLeft = 0f;
                        _projectAvailableRows.Add(noneAvailable);
                    }
                }
                else
                {
                    var none = CreateHintLabel(T("label.project_tags.none",
                        "No project tags yet. Add one below."));
                    none.style.marginLeft = 0f;
                    _projectAvailableRows.Add(none);
                }
            }
        }

        private void AddProjectTagFromInput()
        {
            if (_settings == null) return;
            var normalized = AvatarUploaderMetadata.NormalizeProjectTag(_newProjectTag);
            if (normalized.Length == 0) return;
            var canonical = AvatarUploadRegistryStore.EnsureProjectTag(normalized);
            if (canonical.Length == 0) canonical = normalized;
            AddProjectTagToComponent(canonical);
            _newProjectTag = string.Empty;
            if (_projectTagInput != null) _projectTagInput.SetValueWithoutNotify(string.Empty);
            RefreshAddButtonStates();
        }

        private void AddProjectTagToComponent(string tag)
        {
            if (_settings == null) return;
            var normalized = AvatarUploaderMetadata.NormalizeProjectTag(tag);
            if (normalized.Length == 0 || HasProjectTag(_settings.projectTags, normalized)) return;
            ApplyChange(so =>
            {
                var prop = so.FindProperty("projectTags");
                var index = prop.arraySize;
                prop.InsertArrayElementAtIndex(index);
                prop.GetArrayElementAtIndex(index).stringValue = normalized;
            });
            RebuildProjectTagRows();
        }

        private void RemoveProjectTagFromComponent(string tag)
        {
            if (_settings == null) return;
            ApplyChange(so =>
            {
                var prop = so.FindProperty("projectTags");
                for (var i = prop.arraySize - 1; i >= 0; i--)
                {
                    var value = AvatarUploaderMetadata.NormalizeProjectTag(
                        prop.GetArrayElementAtIndex(i).stringValue);
                    if (!string.Equals(value, tag, StringComparison.OrdinalIgnoreCase)) continue;
                    prop.DeleteArrayElementAtIndex(i);
                    break;
                }
            });
            RebuildProjectTagRows();
        }

        private static bool HasProjectTag(List<string>? tags, string tag)
        {
            if (tags == null) return false;
            foreach (var raw in tags)
            {
                var existing = AvatarUploaderMetadata.NormalizeProjectTag(raw);
                if (string.Equals(existing, tag, StringComparison.OrdinalIgnoreCase)) return true;
            }
            return false;
        }

        // ---------- derived state / thumbnail ----------

        private void RefreshDerivedFields()
        {
            if (!_built || _settings == null) return;

            if (_nameHint != null)
            {
                var empty = string.IsNullOrWhiteSpace(_settings.avatarName);
                _nameHint.text = Tf("hint.avatar_name_empty",
                    "Avatar name is empty. The GameObject name '{0}' will be used.", _settings.gameObject.name);
                _nameHint.style.display = empty ? DisplayStyle.Flex : DisplayStyle.None;
            }

            if (_contentWarningsFoldout != null)
            {
                var count = 0;
                foreach (var entry in AvatarUploaderMetadata.ContentWarnings)
                {
                    if ((_settings.contentWarnings & entry.Warning) != 0) count++;
                }
                var countText = Tf("label.content_warnings.count", "{0}/5 Selected", count);
                _contentWarningsFoldout.text = $"{T("label.content_warnings", "Content Warnings")} {countText}";
            }

            if (_secondaryStylePopup != null)
                _secondaryStylePopup.SetEnabled(!string.IsNullOrEmpty(_settings.primaryStyleId));
            if (_secondaryHint != null)
            {
                _secondaryHint.text = T("label.style.secondary_hint",
                    "Select a Primary Style first to choose a Secondary Style.");
                _secondaryHint.style.display = string.IsNullOrEmpty(_settings.primaryStyleId)
                    ? DisplayStyle.Flex
                    : DisplayStyle.None;
            }

            if (_backgroundColorRow != null)
                _backgroundColorRow.style.display = _settings.fillBackground ? DisplayStyle.Flex : DisplayStyle.None;

            RefreshAddButtonStates();
        }

        private void RefreshAddButtonStates()
        {
            if (_vrchatTagAddButton != null)
                _vrchatTagAddButton.SetEnabled(AvatarUploaderMetadata.NormalizeAuthorTag(_newVrchatTag).Length > 0);
            if (_projectTagAddButton != null)
                _projectTagAddButton.SetEnabled(AvatarUploaderMetadata.NormalizeProjectTag(_newProjectTag).Length > 0);
        }

        private void AddCaptureWhitelistFromField()
        {
            if (_settings == null || _captureWhitelistField == null) return;
            var target = _captureWhitelistField.value as GameObject;
            if (target == null) return;
            if (EditorUtility.IsPersistent(target))
            {
                SetThumbnailMessage(T("label.capture_whitelist.scene_only",
                    "Whitelist entries must be GameObjects in a loaded scene."), MessageType.Warning);
                RefreshCaptureWhitelistFieldState();
                return;
            }

            if (!HasCaptureWhitelistObject(target))
            {
                _settings.captureWhitelist ??= new List<GameObject>();
                Undo.RecordObject(_settings, "Add Capture Whitelist Object");
                _settings.captureWhitelist.Add(target);
                EditorUtility.SetDirty(_settings);
                if (PrefabUtility.IsPartOfPrefabInstance(_settings))
                    PrefabUtility.RecordPrefabInstancePropertyModifications(_settings);
                AvatarUploadRegistryStore.Register(_settings);
            }

            _captureWhitelistField.SetValueWithoutNotify(null);
            serializedObject.Update();
            RebuildCaptureWhitelistRows();
            RefreshCaptureWhitelistFieldState();
        }

        private void RemoveCaptureWhitelistAt(int index)
        {
            if (_settings == null || _settings.captureWhitelist == null) return;
            if (index < 0 || index >= _settings.captureWhitelist.Count) return;
            Undo.RecordObject(_settings, "Remove Capture Whitelist Object");
            _settings.captureWhitelist.RemoveAt(index);
            EditorUtility.SetDirty(_settings);
            if (PrefabUtility.IsPartOfPrefabInstance(_settings))
                PrefabUtility.RecordPrefabInstancePropertyModifications(_settings);
            AvatarUploadRegistryStore.Register(_settings);
            serializedObject.Update();
            RebuildCaptureWhitelistRows();
            RefreshCaptureWhitelistFieldState();
        }

        private void RebuildCaptureWhitelistRows()
        {
            if (_captureWhitelistRows == null || _settings == null) return;
            _captureWhitelistRows.Clear();
            var list = _settings.captureWhitelist;
            if (list == null || list.Count == 0)
            {
                var empty = CreateHintLabel(T("label.capture_whitelist.empty", "No whitelist objects."));
                empty.style.marginLeft = 0f;
                _captureWhitelistRows.Add(empty);
                return;
            }

            for (var i = 0; i < list.Count; i++)
            {
                var index = i;
                var target = list[i];
                var row = CreateListRow();

                var fieldWrapper = new VisualElement();
                fieldWrapper.style.flexGrow = 1f;
                fieldWrapper.style.flexShrink = 1f;
                fieldWrapper.style.minWidth = 0f;
                fieldWrapper.style.marginTop = 0f;
                fieldWrapper.style.marginBottom = 0f;
                fieldWrapper.style.marginLeft = 0f;
                fieldWrapper.style.marginRight = 4f;

                var objectField = new ObjectField
                {
                    objectType = typeof(GameObject),
                    allowSceneObjects = true,
                    value = target
                };
                objectField.style.flexGrow = 1f;
                objectField.style.flexShrink = 1f;
                objectField.style.minWidth = 0f;
                objectField.style.marginTop = 0f;
                objectField.style.marginBottom = 0f;
                objectField.style.marginLeft = 0f;
                objectField.style.marginRight = 0f;
                var fieldLabel = objectField.Q<Label>(className: "unity-base-field__label");
                if (fieldLabel != null) fieldLabel.style.display = DisplayStyle.None;
                // The ObjectField itself stays enabled so it keeps the normal scene-object field appearance, but
                // input is blocked by preventing picking on the field and covering it with a click target.
                objectField.pickingMode = PickingMode.Ignore;
                objectField.focusable = false;
                foreach (var child in objectField.Children())
                    DisablePickingRecursive(child);
                fieldWrapper.Add(objectField);

                var clickTarget = new VisualElement();
                clickTarget.style.position = Position.Absolute;
                clickTarget.style.left = 0f;
                clickTarget.style.right = 0f;
                clickTarget.style.top = 0f;
                clickTarget.style.bottom = 0f;
                clickTarget.pickingMode = PickingMode.Position;
                clickTarget.focusable = false;
                clickTarget.tooltip = target != null
                    ? (target.scene.IsValid() ? target.scene.path + " / " + target.name : target.name)
                    : T("label.capture_whitelist.missing", "(Missing)");
                if (target != null)
                {
                    var capturedTarget = target;
                    clickTarget.RegisterCallback<MouseDownEvent>(evt =>
                    {
                        if (evt.button != 0) return;
                        SelectCaptureWhitelistObject(capturedTarget);
                        evt.StopPropagation();
                    });
                }
                clickTarget.RegisterCallback<DragEnterEvent>(evt => evt.StopPropagation());
                clickTarget.RegisterCallback<DragPerformEvent>(evt => evt.StopPropagation());
                fieldWrapper.Add(clickTarget);
                row.Add(fieldWrapper);

                var remove = new Button(() => RemoveCaptureWhitelistAt(index))
                {
                    text = T("label.remove", "Remove")
                };
                StyleRowButton(remove);
                row.Add(remove);
                _captureWhitelistRows.Add(row);
            }
        }

        private static void DisablePickingRecursive(VisualElement element)
        {
            if (element == null) return;
            element.pickingMode = PickingMode.Ignore;
            element.focusable = false;
            foreach (var child in element.Children())
                DisablePickingRecursive(child);
        }

        private static void SelectCaptureWhitelistObject(GameObject? target)
        {
            if (target == null) return;
            try
            {
                Selection.activeGameObject = target;
                EditorGUIUtility.PingObject(target);
            }
            catch (Exception exception)
            {
                Utils.LogWarning(nameof(AvatarUploadSettingsEditor),
                    $"Could not select whitelist object '{target.name}': {exception.Message}");
            }
        }

        private void RefreshCaptureWhitelistFieldState()
        {
            if (_captureWhitelistAddButton != null) _captureWhitelistAddButton.SetEnabled(_settings != null);
        }

        private bool HasCaptureWhitelistObject(GameObject target)
        {
            if (_settings == null || _settings.captureWhitelist == null || target == null) return false;
            foreach (var item in _settings.captureWhitelist)
                if (item == target) return true;
            return false;
        }

        private void RefreshThumbnailUi()
        {
            if (!_built || _settings == null) return;

            if (_thumbnailImage != null)
            {
                _thumbnailImage.image = _settings.thumbnail;
                _thumbnailImage.style.display = _settings.thumbnail != null ? DisplayStyle.Flex : DisplayStyle.None;
            }
            if (_thumbnailPlaceholder != null)
            {
                _thumbnailPlaceholder.text = T("label.thumbnail.none", "No thumbnail");
                _thumbnailPlaceholder.style.display = _settings.thumbnail == null
                    ? DisplayStyle.Flex
                    : DisplayStyle.None;
            }
            if (_thumbnailPathLabel != null)
            {
                if (_settings.thumbnail != null)
                {
                    var assetPath = AssetDatabase.GetAssetPath(_settings.thumbnail) ?? string.Empty;
                    _thumbnailPathLabel.text = assetPath.Length == 0
                        ? T("label.thumbnail.no_asset", "Not stored as a project asset")
                        : Tf("label.thumbnail.asset_path", "Asset: {0}", assetPath);
                }
                else
                {
                    _thumbnailPathLabel.text = string.Empty;
                }
            }
            if (_captureButton != null) _captureButton.SetEnabled(_settings.thumbnailCamera != null);
            if (_clearButton != null) _clearButton.SetEnabled(_settings.thumbnail != null);
            if (_cameraInfo != null)
            {
                _cameraInfo.text = T("label.thumbnail.camera_required",
                    "Assign a Capture Camera or create one in the scene outside the avatar before capturing.");
                _cameraInfo.style.display = _settings.thumbnailCamera == null ? DisplayStyle.Flex : DisplayStyle.None;
            }
            if (_cameraInsideAvatarWarning != null)
            {
                _cameraInsideAvatarWarning.text = T("label.thumbnail.camera_inside_avatar",
                    "This camera is inside the avatar and will be included in the uploaded avatar. Use a scene camera outside the avatar instead.");
                _cameraInsideAvatarWarning.style.display = IsCameraInsideAvatar(_settings, _settings.thumbnailCamera)
                    ? DisplayStyle.Flex
                    : DisplayStyle.None;
            }
            if (_cameraField != null) _cameraField.SetValueWithoutNotify(_settings.thumbnailCamera);
            RebuildCaptureWhitelistRows();
            RefreshCaptureWhitelistFieldState();

            if (_thumbnailMessageLabel != null)
            {
                _thumbnailMessageLabel.text = _thumbnailMessage;
                _thumbnailMessageLabel.style.display = string.IsNullOrEmpty(_thumbnailMessage)
                    ? DisplayStyle.None
                    : DisplayStyle.Flex;
                _thumbnailMessageLabel.style.color = _thumbnailMessageType switch
                {
                    MessageType.Error => ErrorColor,
                    MessageType.Warning => WarningColor,
                    _ => MutedColor
                };
            }
            RefreshDerivedFields();
        }

        private void SelectThumbnailImage(AvatarUploadSettings settings)
        {
            var sourcePath = EditorUtility.OpenFilePanel(
                T("label.thumbnail.select_dialog_title", "Select Thumbnail Image"), string.Empty, "png,jpg,jpeg");
            if (string.IsNullOrEmpty(sourcePath)) return;
            if (AvatarUploadThumbnailUtility.ImportExternalImage(settings, sourcePath))
                SetThumbnailMessage(string.Empty, MessageType.None);
            else
                SetThumbnailMessage(T("label.thumbnail.import_failed",
                    "Failed to import the selected image. Check the Console for details."), MessageType.Error);
        }

        private void CreateSceneCaptureCamera(AvatarUploadSettings settings)
        {
            if (EditorUtility.IsPersistent(settings))
            {
                SetThumbnailMessage(T("label.thumbnail.create_camera_prefab_mode",
                    "Select an avatar in the scene (or open the prefab in Prefab Mode) to create a scene capture camera."), MessageType.Warning);
                return;
            }

            if (settings.gameObject == null) return;
            var scene = settings.gameObject.scene;
            if (!scene.IsValid())
            {
                SetThumbnailMessage(T("label.thumbnail.create_camera_prefab_mode",
                    "Select an avatar in the scene (or open the prefab in Prefab Mode) to create a scene capture camera."), MessageType.Warning);
                return;
            }

            Transform? cameraTransform = null;
            Camera? camera = null;
            foreach (var rootObject in scene.GetRootGameObjects())
            {
                if (rootObject == null || !string.Equals(rootObject.name, ThumbnailCameraName, StringComparison.Ordinal)) continue;
                if (!rootObject.TryGetComponent<Camera>(out var rootCamera)) continue;
                cameraTransform = rootObject.transform;
                camera = rootCamera;
                Undo.RecordObject(cameraTransform, "Update Avatar Thumbnail Camera");
                break;
            }

            if (camera == null || cameraTransform == null)
            {
                var cameraObject = new GameObject(ThumbnailCameraName);
                Undo.RegisterCreatedObjectUndo(cameraObject, "Create Avatar Thumbnail Camera");
                if (cameraObject.scene != scene) SceneManager.MoveGameObjectToScene(cameraObject, scene);
                cameraObject.transform.SetParent(null, false);
                camera = cameraObject.AddComponent<Camera>();
                cameraTransform = cameraObject.transform;
            }

            PositionCaptureCamera(settings, cameraTransform);
            if (camera != null) EditorUtility.SetDirty(camera);
            EditorUtility.SetDirty(cameraTransform);

            Undo.RecordObject(settings, "Assign Avatar Thumbnail Camera");
            settings.thumbnailCamera = camera;
            EditorUtility.SetDirty(settings);
            if (PrefabUtility.IsPartOfPrefabInstance(settings))
                PrefabUtility.RecordPrefabInstancePropertyModifications(settings);
            AvatarUploadRegistryStore.Register(settings);
            SetThumbnailMessage(string.Empty, MessageType.None);
        }

        private static void PositionCaptureCamera(AvatarUploadSettings settings, Transform cameraTransform)
        {
            var descriptor = FindAvatarDescriptor(settings.gameObject);
            if (descriptor != null)
            {
                try
                {
                    var method = descriptor.GetType().GetMethod("PositionPortraitCamera",
                        BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
                    if (method != null && method.GetParameters().Length == 1)
                    {
                        var originalParent = cameraTransform.parent;
                        if (originalParent != descriptor.transform)
                            cameraTransform.SetParent(descriptor.transform, true);
                        try
                        {
                            method.Invoke(descriptor, new object[] { cameraTransform });
                        }
                        finally
                        {
                            if (originalParent != descriptor.transform)
                                cameraTransform.SetParent(originalParent, true);
                        }
                        return;
                    }

                    var positionField = descriptor.GetType().GetField("portraitCameraPositionOffset");
                    var rotationField = descriptor.GetType().GetField("portraitCameraRotationOffset");
                    if (positionField != null && rotationField != null &&
                        positionField.GetValue(descriptor) is Vector3 offset &&
                        rotationField.GetValue(descriptor) is Quaternion rotationOffset)
                    {
                        cameraTransform.position = descriptor.transform.TransformPoint(offset);
                        cameraTransform.rotation = descriptor.transform.rotation * rotationOffset;
                        return;
                    }
                }
                catch (Exception exception)
                {
                    Utils.LogWarning(nameof(AvatarUploadSettingsEditor),
                        $"Could not position the thumbnail camera from the VRCAvatarDescriptor: {exception.Message}");
                }
            }

            var avatarRoot = settings.transform;
            cameraTransform.position = avatarRoot.TransformPoint(new Vector3(0f, 1.3f, 1.2f));
            cameraTransform.rotation = avatarRoot.rotation * Quaternion.Euler(0f, 180f, 0f);
        }

        private static bool IsCameraInsideAvatar(AvatarUploadSettings settings, Camera? camera)
        {
            if (settings == null || camera == null || settings.gameObject == null) return false;
            var cameraTransform = camera.transform;
            if (cameraTransform == null) return false;
            var avatarRoot = settings.transform != null ? settings.transform.root : settings.gameObject.transform.root;
            if (avatarRoot != null && (cameraTransform == avatarRoot || cameraTransform.IsChildOf(avatarRoot))) return true;
            var descriptor = FindAvatarDescriptor(settings.gameObject);
            if (descriptor != null)
            {
                var descriptorTransform = descriptor.transform;
                if (cameraTransform == descriptorTransform || cameraTransform.IsChildOf(descriptorTransform)) return true;
            }
            return false;
        }

        private void FlushPendingChanges(AvatarUploadSettings settings)
        {
            if (serializedObject.ApplyModifiedProperties()) AvatarUploadRegistryStore.Register(settings);
        }

        private void SetThumbnailMessage(string message, MessageType messageType)
        {
            _thumbnailMessage = message ?? string.Empty;
            _thumbnailMessageType = messageType;
            if (_thumbnailMessageLabel == null) return;
            _thumbnailMessageLabel.text = _thumbnailMessage;
            _thumbnailMessageLabel.style.display = string.IsNullOrEmpty(_thumbnailMessage)
                ? DisplayStyle.None
                : DisplayStyle.Flex;
            _thumbnailMessageLabel.style.color = _thumbnailMessageType switch
            {
                MessageType.Error => ErrorColor,
                MessageType.Warning => WarningColor,
                _ => MutedColor
            };
        }

        private void AddPlatformToggle(VisualElement row, string propertyName, string label, bool value)
        {
            var toggle = new Toggle(label)
            {
                value = value
            };
            toggle.style.marginTop = 0f;
            toggle.style.marginBottom = 0f;
            toggle.style.marginLeft = 0f;
            toggle.style.marginRight = 12f;
            toggle.RegisterValueChangedCallback(evt =>
            {
                ApplyChange(so => so.FindProperty(propertyName).boolValue = evt.newValue);
            });
            row.Add(toggle);
        }

        private void ApplyChange(Action<SerializedObject> mutate)
        {
            if (_settings == null) return;
            serializedObject.Update();
            mutate(serializedObject);
            if (!serializedObject.ApplyModifiedProperties()) return;
            EditorUtility.SetDirty(_settings);
            AvatarUploadRegistryStore.Register(_settings);
        }

        // ---------- layout helpers ----------

        private static VisualElement CreateCard()
        {
            var card = new VisualElement();
            card.AddToClassList("yky-card");
            card.style.marginTop = 4f;
            card.style.marginBottom = 4f;
            card.style.marginLeft = 0f;
            card.style.marginRight = 0f;
            card.style.paddingTop = 8f;
            card.style.paddingBottom = 8f;
            card.style.paddingLeft = 10f;
            card.style.paddingRight = 10f;
            card.style.flexDirection = FlexDirection.Column;
            return card;
        }

        private static Label CreateSectionTitle(string label, out VisualElement titleRow, out Label? rightLabel)
        {
            titleRow = new VisualElement();
            titleRow.style.flexDirection = FlexDirection.Row;
            titleRow.style.alignItems = Align.Center;
            titleRow.style.marginTop = 2f;
            titleRow.style.marginBottom = 4f;

            var title = new Label(label);
            title.AddToClassList("yky-section");
            title.style.marginTop = 0f;
            title.style.marginBottom = 0f;
            title.style.paddingBottom = 3f;
            title.style.borderBottomWidth = 0f;
            title.style.flexGrow = 1f;
            titleRow.Add(title);
            rightLabel = new Label();
            return title;
        }

        private static Label CreateHintLabel(string text = "")
        {
            var label = new Label(text);
            label.AddToClassList("yky-hint");
            label.style.marginTop = 0f;
            label.style.marginBottom = 2f;
            label.style.marginLeft = 2f;
            label.style.marginRight = 0f;
            label.style.whiteSpace = WhiteSpace.Normal;
            return label;
        }

        private static VisualElement CreateDivider()
        {
            var divider = new VisualElement();
            divider.style.height = 1f;
            divider.style.backgroundColor = new Color(128f / 255f, 128f / 255f, 128f / 255f, 0.22f);
            divider.style.marginTop = 6f;
            divider.style.marginBottom = 4f;
            return divider;
        }

        private static VisualElement CreateInputRow()
        {
            var row = new VisualElement();
            row.style.flexDirection = FlexDirection.Row;
            row.style.alignItems = Align.Center;
            row.style.marginTop = 4f;
            row.style.marginBottom = 2f;
            return row;
        }

        private static VisualElement CreateListRow()
        {
            var row = new VisualElement();
            row.style.flexDirection = FlexDirection.Row;
            row.style.alignItems = Align.Center;
            row.style.minHeight = 20f;
            row.style.marginTop = 1f;
            row.style.marginBottom = 1f;
            return row;
        }

        private static void StyleActionButton(Button button)
        {
            button.style.flexGrow = 1f;
            button.style.flexBasis = 0f;
            button.style.minWidth = 0f;
            button.style.marginTop = 2f;
            button.style.marginBottom = 2f;
            button.style.marginLeft = 2f;
            button.style.marginRight = 2f;
            button.style.fontSize = 11f;
        }

        private static void StyleRowButton(Button button)
        {
            button.AddToClassList("yky-button--small");
            button.style.minWidth = 56f;
            button.style.marginTop = 0f;
            button.style.marginBottom = 0f;
            button.style.marginLeft = 4f;
            button.style.marginRight = 0f;
            button.style.flexShrink = 0f;
        }

        private static Component? FindAvatarDescriptor(GameObject gameObject)
        {
            if (gameObject == null) return null;
            var components = gameObject.GetComponents<Component>();
            foreach (var component in components)
            {
                if (component == null) continue;
                var type = component.GetType();
                if (!string.Equals(type.FullName, "VRC.SDK3.Avatars.Components.VRCAvatarDescriptor",
                        StringComparison.Ordinal)) continue;
                return component;
            }

            return null;
        }

        private static string T(string suffix, string fallback) =>
            AvatarUploaderText.L(KeyPrefix + suffix, fallback);

        private static string Tf(string suffix, string fallback, params object?[] args) =>
            AvatarUploaderText.Lf(KeyPrefix + suffix, fallback, args);
    }
}
#endif
