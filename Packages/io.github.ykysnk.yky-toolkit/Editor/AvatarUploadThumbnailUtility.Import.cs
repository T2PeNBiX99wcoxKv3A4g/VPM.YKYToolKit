#if YKYTOOLKIT_VRC_AVATARS
using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Text;
using io.github.ykysnk.utils;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace io.github.ykysnk.ykyToolkit.Editor
{
    internal static partial class AvatarUploadThumbnailUtility
    {
        internal static bool ImportExternalImage(AvatarUploadSettings settings, string sourceFilePath)
        {
            if (settings == null || string.IsNullOrEmpty(sourceFilePath)) return false;
            if (!File.Exists(sourceFilePath))
            {
                Utils.LogWarning(nameof(AvatarUploadThumbnailUtility), $"Thumbnail image file was not found: '{sourceFilePath}'");
                return false;
            }

            var extension = (Path.GetExtension(sourceFilePath) ?? string.Empty).ToLowerInvariant();
            if (extension != ".png" && extension != ".jpg" && extension != ".jpeg")
            {
                Utils.LogWarning(nameof(AvatarUploadThumbnailUtility),
                    $"Unsupported thumbnail image format '{extension}'. Use PNG, JPG or JPEG.");
                return false;
            }

            Texture2D? decoded = null;
            try
            {
                var bytes = File.ReadAllBytes(sourceFilePath);
                if (bytes == null || bytes.Length == 0)
                {
                    Utils.LogWarning(nameof(AvatarUploadThumbnailUtility), $"Thumbnail image file is empty: '{sourceFilePath}'");
                    return false;
                }

                decoded = new Texture2D(2, 2, TextureFormat.RGBA32, false);
                if (!ImageConversion.LoadImage(decoded, bytes, false))
                {
                    Utils.LogWarning(nameof(AvatarUploadThumbnailUtility), $"Could not decode thumbnail image: '{sourceFilePath}'");
                    return false;
                }

                var png = decoded.EncodeToPNG();
                if (png == null || png.Length == 0)
                {
                    Utils.LogWarning(nameof(AvatarUploadThumbnailUtility), $"Could not encode thumbnail image as PNG: '{sourceFilePath}'");
                    return false;
                }

                return SavePngAndAssign(settings, png, "Import Avatar Thumbnail");
            }
            catch (Exception exception)
            {
                Utils.LogError(nameof(AvatarUploadThumbnailUtility), $"Failed to import thumbnail image: {exception.Message}");
                return false;
            }
            finally
            {
                if (decoded != null) UnityEngine.Object.DestroyImmediate(decoded);
            }
        }

        internal static bool CaptureFromScene(AvatarUploadSettings settings)
        {
            if (settings == null || settings.gameObject == null) return false;

            var previewScene = default(Scene);
            GameObject? previewRoot = null;
            try
            {
                Camera? camera;
                if (EditorUtility.IsPersistent(settings))
                {
                    var prefabPath = AssetDatabase.GetAssetPath(settings) ?? string.Empty;
                    if (prefabPath.Length == 0 || !prefabPath.EndsWith(".prefab", StringComparison.OrdinalIgnoreCase))
                    {
                        Utils.LogWarning(nameof(AvatarUploadThumbnailUtility),
                            "Cannot capture the avatar thumbnail: the component is not stored in a prefab asset.");
                        return false;
                    }

                    previewScene = EditorSceneManager.NewPreviewScene();
                    using (AvatarUploadRegistryStore.SuppressRegistration())
                    {
                        PrefabUtility.LoadPrefabContentsIntoPreviewScene(prefabPath, previewScene);
                    }

                    var roots = previewScene.GetRootGameObjects();
                    if (roots == null || roots.Length == 0)
                    {
                        Utils.LogWarning(nameof(AvatarUploadThumbnailUtility),
                            $"Cannot capture the avatar thumbnail: prefab '{prefabPath}' has no root object.");
                        return false;
                    }

                    previewRoot = roots[0];
                    var cloneSettings = FindSettingsClone(previewRoot, settings.uploaderId);
                    if (cloneSettings == null)
                    {
                        Utils.LogWarning(nameof(AvatarUploadThumbnailUtility),
                            "Cannot capture the avatar thumbnail: the AvatarUploadSettings component could not be found in the prefab preview.");
                        return false;
                    }

                    Transform? cloneCameraTransform = null;
                    var cloneCamera = cloneSettings.ResolveThumbnailCamera();
                    if (cloneCamera != null)
                    {
                        cloneCameraTransform = cloneCamera.transform;
                    }
                    else if (settings.thumbnailCamera != null)
                    {
                        var sourceRoot = settings.transform.root;
                        var legacyTransform = settings.thumbnailCamera.transform;
                        if (legacyTransform != null && legacyTransform.IsChildOf(sourceRoot))
                        {
                            var indexPath = BuildIndexPath(sourceRoot, legacyTransform);
                            if (indexPath != null)
                                cloneCameraTransform = ResolveTransformByIndexPath(previewRoot.transform, indexPath);
                        }
                    }

                    camera = cloneCameraTransform != null ? cloneCameraTransform.GetComponent<Camera>() : null;
                    if (camera == null)
                    {
                        Utils.LogWarning(nameof(AvatarUploadThumbnailUtility),
                            "Cannot capture the avatar thumbnail: the Capture Camera could not be resolved in the prefab preview.");
                        return false;
                    }

                    if (camera.transform != previewRoot.transform &&
                        !camera.transform.IsChildOf(previewRoot.transform))
                    {
                        Utils.LogWarning(nameof(AvatarUploadThumbnailUtility),
                            "Cannot capture the avatar thumbnail: the Capture Camera must be a child of the prefab root.");
                        return false;
                    }

                    // The preview clone is temporary, so it is safe to activate a camera that is disabled in the prefab.
                    if (!camera.gameObject.activeInHierarchy) camera.gameObject.SetActive(true);
                    if (!camera.enabled) camera.enabled = true;
                    return CaptureWithCamera(settings, camera, previewRoot.transform, false);
                }
                else
                {
                    camera = settings.ResolveThumbnailCamera();
                    if (camera == null)
                    {
                        Utils.LogWarning(nameof(AvatarUploadThumbnailUtility),
                            "Cannot capture the avatar thumbnail because no Capture Camera is assigned.");
                        return false;
                    }

                    if (EditorUtility.IsPersistent(camera.gameObject))
                    {
                        Utils.LogWarning(nameof(AvatarUploadThumbnailUtility),
                            "Cannot capture the avatar thumbnail: the Capture Camera must be a camera in a loaded scene, not a prefab asset.");
                        return false;
                    }

                    var cameraScene = camera.gameObject.scene;
                    if (!cameraScene.IsValid() || !cameraScene.isLoaded)
                    {
                        Utils.LogWarning(nameof(AvatarUploadThumbnailUtility),
                            "Cannot capture the avatar thumbnail: the Capture Camera's scene is not loaded.");
                        return false;
                    }

                    return CaptureSceneCamera(settings, camera, ResolveAvatarRoot(settings));
                }
            }
            catch (Exception exception)
            {
                Utils.LogError(nameof(AvatarUploadThumbnailUtility), $"Failed to capture thumbnail: {exception}");
                return false;
            }
            finally
            {
                CleanupPreview(previewRoot, previewScene);
            }
        }

        internal static void ClearThumbnail(AvatarUploadSettings settings)
        {
            if (settings == null) return;
            var oldPath = settings.thumbnail != null ? AssetDatabase.GetAssetPath(settings.thumbnail) ?? string.Empty : string.Empty;
            if (settings.thumbnail == null && oldPath.Length == 0) return;

            if (!EditorUtility.IsPersistent(settings)) Undo.RecordObject(settings, "Clear Avatar Thumbnail");
            settings.thumbnail = null;
            EditorUtility.SetDirty(settings);
            if (!EditorUtility.IsPersistent(settings) && PrefabUtility.IsPartOfPrefabInstance(settings))
                PrefabUtility.RecordPrefabInstancePropertyModifications(settings);

            if (oldPath.Length > 0 && IsOwnedThumbnailPath(oldPath, settings.uploaderId))
            {
                try
                {
                    AssetDatabase.DeleteAsset(oldPath);
                }
                catch (Exception exception)
                {
                    Utils.LogWarning(nameof(AvatarUploadThumbnailUtility), $"Could not delete old thumbnail '{oldPath}': {exception.Message}");
                }
            }

            AvatarUploadRegistryStore.Register(settings);
        }

        internal static bool EnsureUniqueThumbnailAsset(AvatarUploadSettings settings)
        {
            if (settings == null || settings.thumbnail == null) return false;
            try
            {
                var uploaderId = EnsureUploaderId(settings);
                var expectedPath = BuildThumbnailAssetPath(settings, uploaderId);
                var currentPath = AssetDatabase.GetAssetPath(settings.thumbnail) ?? string.Empty;
                if (string.Equals(currentPath, expectedPath, StringComparison.OrdinalIgnoreCase)) return false;

                var pngBytes = ReadThumbnailPngBytes(settings.thumbnail, currentPath);
                if (pngBytes == null || pngBytes.Length == 0)
                {
                    Utils.LogWarning(nameof(AvatarUploadThumbnailUtility),
                        $"Could not ensure a unique thumbnail for '{settings.name}': the thumbnail has no readable image source.");
                    return false;
                }

                if (!EnsureThumbnailsFolder()) return false;
                var newTexture = WriteAndImportThumbnailAsset(expectedPath, pngBytes);
                if (newTexture == null)
                {
                    Utils.LogWarning(nameof(AvatarUploadThumbnailUtility),
                        $"Could not ensure a unique thumbnail for '{settings.name}' at '{expectedPath}'.");
                    return false;
                }

                AssignThumbnail(settings, newTexture, "Assign Unique Avatar Thumbnail");
                return true;
            }
            catch (Exception exception)
            {
                Utils.LogWarning(nameof(AvatarUploadThumbnailUtility),
                    $"Failed to ensure a unique thumbnail for '{settings.name}': {exception.Message}");
                return false;
            }
        }

        private static byte[]? ReadThumbnailPngBytes(Texture2D? thumbnail, string assetPath)
        {
            byte[]? sourceBytes = null;
            try
            {
                if (!string.IsNullOrEmpty(assetPath))
                {
                    var fullPath = Path.GetFullPath(assetPath);
                    if (File.Exists(fullPath) && IsSupportedImageFile(fullPath))
                    {
                        if (string.Equals(Path.GetExtension(fullPath), ".png", StringComparison.OrdinalIgnoreCase))
                            return File.ReadAllBytes(fullPath);
                        sourceBytes = File.ReadAllBytes(fullPath);
                    }
                }
            }
            catch (Exception exception)
            {
                Utils.LogWarning(nameof(AvatarUploadThumbnailUtility),
                    $"Could not read the thumbnail image file '{assetPath}': {exception.Message}");
            }

            if (sourceBytes != null && sourceBytes.Length > 0)
            {
                Texture2D? decoded = null;
                try
                {
                    decoded = new Texture2D(2, 2, TextureFormat.RGBA32, false);
                    if (ImageConversion.LoadImage(decoded, sourceBytes, false))
                    {
                        var png = decoded.EncodeToPNG();
                        if (png != null && png.Length > 0) return png;
                    }
                }
                catch (Exception exception)
                {
                    Utils.LogWarning(nameof(AvatarUploadThumbnailUtility),
                        $"Could not decode the thumbnail image file '{assetPath}': {exception.Message}");
                }
                finally
                {
                    if (decoded != null) UnityEngine.Object.DestroyImmediate(decoded);
                }
            }

            try
            {
                if (thumbnail != null && thumbnail.isReadable)
                {
                    var png = thumbnail.EncodeToPNG();
                    if (png != null && png.Length > 0) return png;
                }
            }
            catch (Exception exception)
            {
                Utils.LogWarning(nameof(AvatarUploadThumbnailUtility),
                    $"Could not encode the thumbnail texture: {exception.Message}");
            }

            return null;
        }

    }
}
#endif
