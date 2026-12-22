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
        private void RefreshThumbnailUi()
        {
            if (!_built || _settings == null) return;

            MigrateLegacyThumbnailCameraIfNeeded();
            var thumbnailCamera = _settings.ResolveThumbnailCamera();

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
            if (_captureButton != null) _captureButton.SetEnabled(thumbnailCamera != null);
            if (_clearButton != null) _clearButton.SetEnabled(_settings.thumbnail != null);
            if (_cameraInfo != null)
            {
                _cameraInfo.text = T("label.thumbnail.camera_required",
                    "Assign a Capture Camera or create one in the scene outside the avatar before capturing.");
                _cameraInfo.style.display = thumbnailCamera == null ? DisplayStyle.Flex : DisplayStyle.None;
            }
            if (_cameraInsideAvatarWarning != null)
            {
                _cameraInsideAvatarWarning.text = T("label.thumbnail.camera_inside_avatar",
                    "This camera is inside the avatar and will be included in the uploaded avatar. Use a scene camera outside the avatar instead.");
                _cameraInsideAvatarWarning.style.display = IsCameraInsideAvatar(_settings, thumbnailCamera)
                    ? DisplayStyle.Flex
                    : DisplayStyle.None;
            }
            if (_cameraField != null) _cameraField.SetValueWithoutNotify(thumbnailCamera);
            MigrateLegacyCaptureWhitelistIfNeeded();
            DeduplicateCaptureWhitelistIfNeeded();
            RebuildCaptureWhitelistList();
            RefreshCaptureWhitelistFieldState();
            ApplyMessage(_captureWhitelistMessageLabel, _captureWhitelistMessage, _captureWhitelistMessageType);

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
            settings.thumbnailCameraPath = camera != null
                ? AvatarUploadSettings.BuildSceneObjectPath(camera.gameObject, settings.gameObject.scene)
                : string.Empty;
            settings.thumbnailCamera = null;
            EditorUtility.SetDirty(settings);
            if (PrefabUtility.IsPartOfPrefabInstance(settings))
                PrefabUtility.RecordPrefabInstancePropertyModifications(settings);
            AvatarUploadRegistryStore.Register(settings);
            CleanupLegacyPrefabPropertyModifications("thumbnailCamera");
            SetThumbnailMessage(string.Empty, MessageType.None);
        }

        private void MigrateLegacyThumbnailCameraIfNeeded()
        {
            if (_settings == null || serializedObject == null) return;
            serializedObject.Update();
            var legacyProperty = serializedObject.FindProperty("thumbnailCamera");
            var pathProperty = serializedObject.FindProperty("thumbnailCameraPath");
            if (legacyProperty == null || pathProperty == null) return;

            if (legacyProperty.objectReferenceValue is Camera legacyCamera)
            {
                var path = AvatarUploadSettings.BuildSceneObjectPath(legacyCamera.gameObject,
                    _settings.gameObject != null ? _settings.gameObject.scene : default);
                if (string.IsNullOrEmpty(pathProperty.stringValue) && path.Length > 0)
                    pathProperty.stringValue = path;
                legacyProperty.objectReferenceValue = null;
                Undo.RecordObject(_settings, "Migrate Thumbnail Camera");
                serializedObject.ApplyModifiedProperties();
                EditorUtility.SetDirty(_settings);
                if (PrefabUtility.IsPartOfPrefabInstance(_settings))
                    PrefabUtility.RecordPrefabInstancePropertyModifications(_settings);
                AvatarUploadRegistryStore.Register(_settings);
                serializedObject.Update();
            }

            CleanupLegacyPrefabPropertyModifications("thumbnailCamera");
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

    }
}
#endif
