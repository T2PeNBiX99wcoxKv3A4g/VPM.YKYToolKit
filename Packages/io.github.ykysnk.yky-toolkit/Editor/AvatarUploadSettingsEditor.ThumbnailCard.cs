#if YKYTOOLKIT_VRC_AVATARS
using System;
using System.Collections.Generic;
using io.github.ykysnk.utils;
using UnityEditor;
using UnityEditor.UIElements;
using UnityEngine;
using UnityEngine.UIElements;

namespace io.github.ykysnk.ykyToolkit.Editor
{
    public sealed partial class AvatarUploadSettingsEditor : UnityEditor.Editor
    {
        private void BindThumbnailCard(VisualElement tree)
        {
            var settings = _settings!;
            _thumbnailImage = tree.Q<Image>("thumbnailImage");
            if (_thumbnailImage != null) _thumbnailImage.scaleMode = ScaleMode.ScaleToFit;
            _thumbnailPlaceholder = tree.Q<Label>("thumbnailPlaceholder");
            _thumbnailPathLabel = tree.Q<Label>("thumbnailPathLabel");

            var selectButton = tree.Q<Button>("thumbnailSelectButton");
            if (selectButton != null)
            {
                selectButton.clicked += () =>
                {
                    FlushPendingChanges(settings);
                    SelectThumbnailImage(settings);
                    serializedObject.Update();
                    RefreshThumbnailUi();
                };
            }

            _captureButton = tree.Q<Button>("thumbnailCaptureButton");
            if (_captureButton != null)
            {
                _captureButton.clicked += () =>
                {
                    FlushPendingChanges(settings);
                    if (AvatarUploadThumbnailUtility.CaptureFromScene(settings))
                        SetThumbnailMessage(string.Empty, MessageType.None);
                    else
                        SetThumbnailMessage(T("label.thumbnail.capture_failed",
                            "Failed to capture the thumbnail. Check the Capture Camera and the Console for details."), MessageType.Error);
                    serializedObject.Update();
                    RefreshThumbnailUi();
                };
            }

            _clearButton = tree.Q<Button>("thumbnailClearButton");
            if (_clearButton != null)
            {
                _clearButton.clicked += () =>
                {
                    FlushPendingChanges(settings);
                    AvatarUploadThumbnailUtility.ClearThumbnail(settings);
                    SetThumbnailMessage(string.Empty, MessageType.None);
                    serializedObject.Update();
                    RefreshThumbnailUi();
                };
            }

            _thumbnailMessageLabel = tree.Q<Label>("thumbnailMessage");
            _cameraInfo = tree.Q<HelpBox>("cameraInfo");

            _cameraField = tree.Q<ObjectField>("thumbnailCamera");
            if (_cameraField != null)
            {
                _cameraField.objectType = typeof(Camera);
                _cameraField.allowSceneObjects = true;
                _cameraField.SetValueWithoutNotify(settings.ResolveThumbnailCamera());
                _cameraField.RegisterValueChangedCallback(evt =>
                {
                    var camera = evt.newValue as Camera;
                    var path = camera != null
                        ? AvatarUploadSettings.BuildSceneObjectPath(camera.gameObject,
                            settings.gameObject != null ? settings.gameObject.scene : default)
                        : string.Empty;
                    ApplyChange(so =>
                    {
                        var pathProperty = so.FindProperty("thumbnailCameraPath");
                        if (pathProperty != null) pathProperty.stringValue = path;
                        var legacyProperty = so.FindProperty("thumbnailCamera");
                        if (legacyProperty != null) legacyProperty.objectReferenceValue = null;
                    });
                    CleanupLegacyPrefabPropertyModifications("thumbnailCamera");
                    RefreshThumbnailUi();
                });
            }

            _cameraInsideAvatarWarning = tree.Q<HelpBox>("cameraInsideAvatarWarning");

            var createCameraButton = tree.Q<Button>("createCameraButton");
            if (createCameraButton != null)
            {
                createCameraButton.clicked += () =>
                {
                    FlushPendingChanges(settings);
                    CreateSceneCaptureCamera(settings);
                    serializedObject.Update();
                    RefreshThumbnailUi();
                };
            }

            _captureWhitelistList = tree.Q<ListView>("captureWhitelistList");
            if (_captureWhitelistList != null)
            {
                _captureWhitelistList.fixedItemHeight = 22f;
                _captureWhitelistList.virtualizationMethod = CollectionVirtualizationMethod.FixedHeight;
                _captureWhitelistList.makeItem = CreateCaptureWhitelistRow;
                _captureWhitelistList.bindItem = BindCaptureWhitelistRow;
                _captureWhitelistList.LocalizeEmptyLabel();
            }
            _captureWhitelistField = tree.Q<ObjectField>("captureWhitelistObject");
            if (_captureWhitelistField != null)
            {
                _captureWhitelistField.objectType = typeof(GameObject);
                _captureWhitelistField.allowSceneObjects = true;
                _captureWhitelistField.SetValueWithoutNotify(null);
                _captureWhitelistField.RegisterValueChangedCallback(_ => RefreshCaptureWhitelistFieldState());
            }

            _captureWhitelistAddButton = tree.Q<Button>("captureWhitelistAdd");
            if (_captureWhitelistAddButton != null)
                _captureWhitelistAddButton.clicked += AddCaptureWhitelistFromField;

            _captureWhitelistAutoDetectButton = tree.Q<Button>("captureWhitelistAutoDetect");
            if (_captureWhitelistAutoDetectButton != null)
                _captureWhitelistAutoDetectButton.clicked += AutoDetectCaptureWhitelist;
            _captureWhitelistMessageLabel = tree.Q<Label>("captureWhitelistMessage");

            _fillBackgroundToggle = tree.Q<Toggle>("fillBackground");
            if (_fillBackgroundToggle != null)
            {
                _fillBackgroundToggle.SetValueWithoutNotify(settings.fillBackground);
                _fillBackgroundToggle.RegisterValueChangedCallback(evt =>
                {
                    var value = evt.newValue;
                    ApplyChange(so => so.FindProperty("fillBackground").boolValue = value);
                    RefreshDerivedFields();
                });
            }

            _backgroundColorRow = tree.Q<VisualElement>("backgroundColorRow");
            _backgroundColorField = tree.Q<ColorField>("backgroundColorField");
            if (_backgroundColorField != null)
            {
                _backgroundColorField.showAlpha = false;
                var initialColor = settings.backgroundColor;
                initialColor.a = 1f;
                _backgroundColorField.SetValueWithoutNotify(initialColor);
                _backgroundColorField.RegisterValueChangedCallback(evt =>
                {
                    var color = evt.newValue;
                    if (color.a != 1f)
                    {
                        color.a = 1f;
                        _backgroundColorField!.SetValueWithoutNotify(color);
                    }
                    ApplyChange(so => so.FindProperty("backgroundColor").colorValue = color);
                });
            }

            var postProcessingToggle = tree.Q<Toggle>("usePostProcessing");
            if (postProcessingToggle != null)
            {
                postProcessingToggle.SetValueWithoutNotify(settings.usePostProcessing);
                postProcessingToggle.RegisterValueChangedCallback(evt =>
                {
                    var value = evt.newValue;
                    ApplyChange(so => so.FindProperty("usePostProcessing").boolValue = value);
                });
            }
        }

    }
}
#endif
