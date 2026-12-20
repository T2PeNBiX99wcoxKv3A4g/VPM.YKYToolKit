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
    public sealed partial class AvatarUploadSettingsEditor : UnityEditor.Editor
    {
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

    }
}
#endif
