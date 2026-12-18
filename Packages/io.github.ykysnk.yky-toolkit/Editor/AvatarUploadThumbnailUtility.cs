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
    /// <summary>
    ///     Imports, captures, clears and prepares the avatar thumbnail stored by <see cref="AvatarUploadSettings" />.
    ///     Imported and captured images are saved as real PNG assets inside the project's thumbnails folder.
    /// </summary>
    internal static class AvatarUploadThumbnailUtility
    {
        private const int CaptureWidth = 1200;
        private const int CaptureHeight = 900;
        private const string PostProcessLayerTypeName = "UnityEngine.Rendering.PostProcessing.PostProcessLayer";

        private static bool _warnedMissingPostProcessing;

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
            var sourceCamera = settings.thumbnailCamera;
            if (sourceCamera == null)
            {
                Utils.LogWarning(nameof(AvatarUploadThumbnailUtility),
                    "Cannot capture the avatar thumbnail because no Capture Camera is assigned.");
                return false;
            }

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

                    var sourceRoot = settings.transform.root;
                    var cameraTransform = sourceCamera.transform;
                    if (cameraTransform == null || !cameraTransform.IsChildOf(sourceRoot))
                    {
                        Utils.LogWarning(nameof(AvatarUploadThumbnailUtility),
                            "Cannot capture the avatar thumbnail: the Capture Camera must be a child of the prefab root.");
                        return false;
                    }

                    var indexPath = BuildIndexPath(sourceRoot, cameraTransform);
                    if (indexPath == null)
                    {
                        Utils.LogWarning(nameof(AvatarUploadThumbnailUtility),
                            "Cannot capture the avatar thumbnail: could not resolve the Capture Camera path inside the prefab.");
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

                    var cloneCameraTransform = ResolveTransformByIndexPath(previewRoot.transform, indexPath);
                    camera = cloneCameraTransform != null ? cloneCameraTransform.GetComponent<Camera>() : null;
                    if (camera == null)
                    {
                        Utils.LogWarning(nameof(AvatarUploadThumbnailUtility),
                            "Cannot capture the avatar thumbnail: the Capture Camera could not be resolved in the prefab preview.");
                        return false;
                    }

                    // The preview clone is temporary, so it is safe to activate a camera that is disabled in the prefab.
                    if (!camera.gameObject.activeInHierarchy) camera.gameObject.SetActive(true);
                    if (!camera.enabled) camera.enabled = true;
                    return CaptureWithCamera(settings, camera);
                }
                else
                {
                    if (EditorUtility.IsPersistent(sourceCamera.gameObject))
                    {
                        Utils.LogWarning(nameof(AvatarUploadThumbnailUtility),
                            "Cannot capture the avatar thumbnail: the Capture Camera must be a camera in a loaded scene, not a prefab asset.");
                        return false;
                    }

                    var cameraScene = sourceCamera.gameObject.scene;
                    if (!cameraScene.IsValid() || !cameraScene.isLoaded)
                    {
                        Utils.LogWarning(nameof(AvatarUploadThumbnailUtility),
                            "Cannot capture the avatar thumbnail: the Capture Camera's scene is not loaded.");
                        return false;
                    }

                    camera = sourceCamera;
                    return CaptureSceneCamera(settings, camera);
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

        internal static string? PrepareCroppedThumbnailForUpload(AvatarUploadSettings settings, int width = 800, int height = 600)
        {
            if (settings == null) return null;
            var thumbnail = settings.thumbnail;
            if (thumbnail == null) return null;
            if (width <= 0 || height <= 0)
            {
                Utils.LogWarning(nameof(AvatarUploadThumbnailUtility), $"Invalid thumbnail size {width}x{height}.");
                return null;
            }

            byte[]? sourceBytes = null;
            try
            {
                var assetPath = AssetDatabase.GetAssetPath(thumbnail) ?? string.Empty;
                if (assetPath.Length > 0)
                {
                    var fullPath = Path.GetFullPath(assetPath);
                    if (File.Exists(fullPath) && IsSupportedImageFile(fullPath))
                        sourceBytes = File.ReadAllBytes(fullPath);
                }
            }
            catch (Exception exception)
            {
                Utils.LogWarning(nameof(AvatarUploadThumbnailUtility),
                    $"Could not read the thumbnail image file: {exception.Message}");
            }

            if (sourceBytes == null || sourceBytes.Length == 0)
            {
                try
                {
                    if (thumbnail.isReadable) sourceBytes = thumbnail.EncodeToPNG();
                }
                catch (Exception exception)
                {
                    Utils.LogWarning(nameof(AvatarUploadThumbnailUtility),
                        $"Could not encode the thumbnail texture: {exception.Message}");
                }
            }

            if (sourceBytes == null || sourceBytes.Length == 0)
            {
                Utils.LogWarning(nameof(AvatarUploadThumbnailUtility),
                    "Cannot prepare the cropped thumbnail: the thumbnail texture is not readable and has no source image file.");
                return null;
            }

            Texture2D? decoded = null;
            Texture2D? output = null;
            try
            {
                decoded = new Texture2D(2, 2, TextureFormat.RGBA32, false);
                if (!ImageConversion.LoadImage(decoded, sourceBytes, false))
                {
                    Utils.LogWarning(nameof(AvatarUploadThumbnailUtility), "Could not decode the thumbnail image for cropping.");
                    return null;
                }

                var sourceWidth = decoded.width;
                var sourceHeight = decoded.height;
                if (sourceWidth <= 0 || sourceHeight <= 0)
                {
                    Utils.LogWarning(nameof(AvatarUploadThumbnailUtility), "The thumbnail image has an invalid size.");
                    return null;
                }

                var sourcePixels = decoded.GetPixels32();
                var outputPixels = new Color32[width * height];
                var targetAspect = (float)width / height;
                var sourceAspect = (float)sourceWidth / sourceHeight;
                float cropWidth;
                float cropHeight;
                if (sourceAspect > targetAspect)
                {
                    cropHeight = sourceHeight;
                    cropWidth = sourceHeight * targetAspect;
                }
                else
                {
                    cropWidth = sourceWidth;
                    cropHeight = sourceWidth / targetAspect;
                }

                var cropX0 = (sourceWidth - cropWidth) * 0.5f;
                var cropY0 = (sourceHeight - cropHeight) * 0.5f;

                for (var y = 0; y < height; y++)
                {
                    var v = cropY0 + (y + 0.5f) * cropHeight / height - 0.5f;
                    var y0 = Mathf.Clamp(Mathf.FloorToInt(v), 0, sourceHeight - 1);
                    var y1 = Mathf.Clamp(y0 + 1, 0, sourceHeight - 1);
                    var fy = Mathf.Clamp01(v - Mathf.Floor(v));
                    var rowBase = y * width;
                    var srcRow0 = y0 * sourceWidth;
                    var srcRow1 = y1 * sourceWidth;

                    for (var x = 0; x < width; x++)
                    {
                        var u = cropX0 + (x + 0.5f) * cropWidth / width - 0.5f;
                        var x0 = Mathf.Clamp(Mathf.FloorToInt(u), 0, sourceWidth - 1);
                        var x1 = Mathf.Clamp(x0 + 1, 0, sourceWidth - 1);
                        var fx = Mathf.Clamp01(u - Mathf.Floor(u));

                        var c00 = sourcePixels[srcRow0 + x0];
                        var c10 = sourcePixels[srcRow0 + x1];
                        var c01 = sourcePixels[srcRow1 + x0];
                        var c11 = sourcePixels[srcRow1 + x1];

                        outputPixels[rowBase + x] = new Color32(
                            (byte)Mathf.Clamp(Mathf.RoundToInt(Mathf.Lerp(Mathf.Lerp(c00.r, c10.r, fx), Mathf.Lerp(c01.r, c11.r, fx), fy)), 0, 255),
                            (byte)Mathf.Clamp(Mathf.RoundToInt(Mathf.Lerp(Mathf.Lerp(c00.g, c10.g, fx), Mathf.Lerp(c01.g, c11.g, fx), fy)), 0, 255),
                            (byte)Mathf.Clamp(Mathf.RoundToInt(Mathf.Lerp(Mathf.Lerp(c00.b, c10.b, fx), Mathf.Lerp(c01.b, c11.b, fx), fy)), 0, 255),
                            (byte)Mathf.Clamp(Mathf.RoundToInt(Mathf.Lerp(Mathf.Lerp(c00.a, c10.a, fx), Mathf.Lerp(c01.a, c11.a, fx), fy)), 0, 255));
                    }
                }

                output = new Texture2D(width, height, TextureFormat.RGBA32, false);
                output.SetPixels32(outputPixels);
                output.Apply(false, false);
                var png = output.EncodeToPNG();
                if (png == null || png.Length == 0)
                {
                    Utils.LogWarning(nameof(AvatarUploadThumbnailUtility), "Could not encode the cropped thumbnail as PNG.");
                    return null;
                }

                var tempPath = Path.Combine(Path.GetTempPath(), $"yky-avatar-thumb-{Guid.NewGuid():N}.png");
                File.WriteAllBytes(tempPath, png);
                return tempPath;
            }
            catch (Exception exception)
            {
                Utils.LogWarning(nameof(AvatarUploadThumbnailUtility), $"Failed to prepare the cropped thumbnail: {exception.Message}");
                return null;
            }
            finally
            {
                if (decoded != null) UnityEngine.Object.DestroyImmediate(decoded);
                if (output != null) UnityEngine.Object.DestroyImmediate(output);
            }
        }

        private static bool CaptureSceneCamera(AvatarUploadSettings settings, Camera camera)
        {
            var previousEnabled = camera.enabled;
            var activatedObjects = new List<GameObject>();
            try
            {
                if (!previousEnabled) camera.enabled = true;
                if (!camera.gameObject.activeInHierarchy)
                {
                    var inactiveChain = new List<GameObject>();
                    var current = camera.transform;
                    while (current != null)
                    {
                        if (!current.gameObject.activeSelf) inactiveChain.Add(current.gameObject);
                        current = current.parent;
                    }

                    for (var i = inactiveChain.Count - 1; i >= 0; i--)
                    {
                        inactiveChain[i].SetActive(true);
                        activatedObjects.Add(inactiveChain[i]);
                    }
                }

                return CaptureWithCamera(settings, camera);
            }
            finally
            {
                for (var i = activatedObjects.Count - 1; i >= 0; i--)
                {
                    try
                    {
                        if (activatedObjects[i] != null) activatedObjects[i].SetActive(false);
                    }
                    catch (Exception exception)
                    {
                        Utils.LogWarning(nameof(AvatarUploadThumbnailUtility),
                            $"Could not restore the Capture Camera object state after capture: {exception.Message}");
                    }
                }

                try
                {
                    if (camera != null && camera.enabled != previousEnabled) camera.enabled = previousEnabled;
                }
                catch (Exception exception)
                {
                    Utils.LogWarning(nameof(AvatarUploadThumbnailUtility),
                        $"Could not restore the Capture Camera component state after capture: {exception.Message}");
                }
            }
        }

        private static bool CaptureWithCamera(AvatarUploadSettings settings, Camera camera)
        {
            var previousActive = RenderTexture.active;
            var previousTarget = camera.targetTexture;
            var previousClearFlags = camera.clearFlags;
            var previousBackground = camera.backgroundColor;
            var postProcessState = new PostProcessState();
            RenderTexture? renderTexture = null;
            Texture2D? captured = null;

            try
            {
                renderTexture = new RenderTexture(CaptureWidth, CaptureHeight, 24, RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB)
                {
                    name = "YKYAvatarThumbnailCapture",
                    antiAliasing = Mathf.Max(1, QualitySettings.antiAliasing)
                };
                if (!renderTexture.Create())
                {
                    Utils.LogWarning(nameof(AvatarUploadThumbnailUtility), "Could not create the avatar thumbnail capture RenderTexture.");
                    return false;
                }

                camera.targetTexture = renderTexture;
                if (settings.fillBackground)
                {
                    camera.clearFlags = CameraClearFlags.SolidColor;
                    var background = settings.backgroundColor;
                    background.a = 1f;
                    camera.backgroundColor = background;
                }

                ApplyPostProcessing(camera, settings.usePostProcessing, postProcessState);
                camera.Render();

                RenderTexture.active = renderTexture;
                captured = new Texture2D(CaptureWidth, CaptureHeight, TextureFormat.RGBA32, false);
                captured.ReadPixels(new Rect(0, 0, CaptureWidth, CaptureHeight), 0, 0, false);
                captured.Apply(false, false);
                var png = captured.EncodeToPNG();
                if (png == null || png.Length == 0)
                {
                    Utils.LogWarning(nameof(AvatarUploadThumbnailUtility), "Could not encode the captured thumbnail as PNG.");
                    return false;
                }

                return SavePngAndAssign(settings, png, "Capture Avatar Thumbnail");
            }
            catch (Exception exception)
            {
                Utils.LogError(nameof(AvatarUploadThumbnailUtility), $"Failed to capture avatar thumbnail: {exception}");
                return false;
            }
            finally
            {
                try
                {
                    RenderTexture.active = previousActive;
                }
                catch (Exception)
                {
                    // Ignore restoration failures during cleanup.
                }

                try
                {
                    camera.targetTexture = previousTarget;
                    camera.clearFlags = previousClearFlags;
                    camera.backgroundColor = previousBackground;
                }
                catch (Exception exception)
                {
                    Utils.LogWarning(nameof(AvatarUploadThumbnailUtility), $"Could not restore camera settings after capture: {exception.Message}");
                }

                RestorePostProcessing(postProcessState);

                if (renderTexture != null)
                {
                    renderTexture.Release();
                    UnityEngine.Object.DestroyImmediate(renderTexture);
                }

                if (captured != null) UnityEngine.Object.DestroyImmediate(captured);
            }
        }

        private static void ApplyPostProcessing(Camera camera, bool usePostProcessing, PostProcessState state)
        {
            var layerType = FindPostProcessLayerType();
            var existing = layerType != null ? camera.GetComponent(layerType) : null;

            if (!usePostProcessing)
            {
                if (existing is Behaviour existingBehaviour && existingBehaviour.enabled)
                {
                    state.Layer = existing;
                    state.Behaviour = existingBehaviour;
                    state.OriginalEnabled = true;
                    state.RestoreLayerFields = false;
                    existingBehaviour.enabled = false;
                }

                return;
            }

            if (layerType == null)
            {
                if (!_warnedMissingPostProcessing)
                {
                    _warnedMissingPostProcessing = true;
                    Utils.LogWarning(nameof(AvatarUploadThumbnailUtility),
                        "Post-processing was requested for the thumbnail, but PostProcessLayer is not available. Capturing without post-processing.");
                }

                return;
            }

            var layer = existing;
            if (layer == null)
            {
                try
                {
                    layer = camera.gameObject.AddComponent(layerType);
                }
                catch (Exception exception)
                {
                    Utils.LogWarning(nameof(AvatarUploadThumbnailUtility),
                        $"Could not add PostProcessLayer for the thumbnail capture: {exception.Message}");
                    return;
                }

                if (layer == null) return;
                state.Added = true;
            }

            state.Layer = layer;
            var behaviour = layer as Behaviour;
            if (behaviour != null)
            {
                state.Behaviour = behaviour;
                state.OriginalEnabled = behaviour.enabled;
                behaviour.enabled = true;
            }

            var volumeLayerField = layerType.GetField("volumeLayer", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
            var volumeTriggerField = layerType.GetField("volumeTrigger", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
            if (!state.Added)
            {
                state.RestoreLayerFields = true;
                state.OriginalVolumeLayer = volumeLayerField != null ? volumeLayerField.GetValue(layer) : null;
                state.OriginalVolumeTrigger = volumeTriggerField != null ? volumeTriggerField.GetValue(layer) as Transform : null;
            }

            try
            {
                if (volumeTriggerField != null && typeof(Transform).IsAssignableFrom(volumeTriggerField.FieldType))
                    volumeTriggerField.SetValue(layer, camera.transform);

                if (volumeLayerField != null)
                {
                    var layerMaskValue = CreateAllLayersValue(volumeLayerField.FieldType);
                    if (layerMaskValue != null) volumeLayerField.SetValue(layer, layerMaskValue);
                }
            }
            catch (Exception exception)
            {
                Utils.LogWarning(nameof(AvatarUploadThumbnailUtility),
                    $"Could not configure PostProcessLayer for the thumbnail capture: {exception.Message}");
            }
        }

        private static void RestorePostProcessing(PostProcessState state)
        {
            if (state.Layer == null) return;
            try
            {
                if (state.Behaviour != null) state.Behaviour.enabled = state.OriginalEnabled;

                if (state.RestoreLayerFields && !state.Added)
                {
                    var layerType = state.Layer.GetType();
                    var volumeLayerField = layerType.GetField("volumeLayer", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
                    var volumeTriggerField = layerType.GetField("volumeTrigger", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
                    if (volumeLayerField != null && state.OriginalVolumeLayer != null)
                        volumeLayerField.SetValue(state.Layer, state.OriginalVolumeLayer);
                    if (volumeTriggerField != null && typeof(Transform).IsAssignableFrom(volumeTriggerField.FieldType))
                        volumeTriggerField.SetValue(state.Layer, state.OriginalVolumeTrigger);
                }
            }
            catch (Exception exception)
            {
                Utils.LogWarning(nameof(AvatarUploadThumbnailUtility),
                    $"Could not restore PostProcessLayer settings after capture: {exception.Message}");
            }
            finally
            {
                if (state.Added)
                {
                    try
                    {
                        UnityEngine.Object.DestroyImmediate(state.Layer);
                    }
                    catch (Exception)
                    {
                        // Ignore cleanup failures.
                    }
                }
            }
        }

        private static Type? FindPostProcessLayerType()
        {
            foreach (var assembly in AppDomain.CurrentDomain.GetAssemblies())
            {
                try
                {
                    var type = assembly.GetType(PostProcessLayerTypeName, false);
                    if (type != null && typeof(Component).IsAssignableFrom(type)) return type;
                }
                catch (Exception)
                {
                    // Skip assemblies that cannot be inspected.
                }
            }

            return null;
        }

        private static object? CreateAllLayersValue(Type fieldType)
        {
            if (fieldType == typeof(LayerMask))
            {
                LayerMask mask = int.MaxValue;
                return mask;
            }

            if (fieldType == typeof(int)) return int.MaxValue;

            try
            {
                var constructor = fieldType.GetConstructor(new[] { typeof(int) });
                if (constructor != null) return constructor.Invoke(new object[] { int.MaxValue });
                var instance = Activator.CreateInstance(fieldType);
                var valueProperty = fieldType.GetProperty("value");
                if (instance != null && valueProperty != null && valueProperty.CanWrite)
                    valueProperty.SetValue(instance, int.MaxValue);
                return instance;
            }
            catch (Exception)
            {
                return null;
            }
        }

        private static bool SavePngAndAssign(AvatarUploadSettings settings, byte[] pngBytes, string undoName)
        {
            if (settings == null || pngBytes == null || pngBytes.Length == 0) return false;
            if (!EnsureThumbnailsFolder()) return false;

            var uploaderId = EnsureUploaderId(settings);
            var assetPath = BuildThumbnailAssetPath(settings, uploaderId);
            var oldPath = settings.thumbnail != null ? AssetDatabase.GetAssetPath(settings.thumbnail) ?? string.Empty : string.Empty;

            try
            {
                var texture = WriteAndImportThumbnailAsset(assetPath, pngBytes);
                if (texture == null)
                {
                    Utils.LogError(nameof(AvatarUploadThumbnailUtility), $"Failed to load thumbnail texture at '{assetPath}'.");
                    return false;
                }

                AssignThumbnail(settings, texture, undoName);

                if (oldPath.Length > 0 &&
                    !string.Equals(oldPath, assetPath, StringComparison.OrdinalIgnoreCase) &&
                    IsOwnedThumbnailPath(oldPath, uploaderId))
                {
                    try
                    {
                        AssetDatabase.DeleteAsset(oldPath);
                    }
                    catch (Exception exception)
                    {
                        Utils.LogWarning(nameof(AvatarUploadThumbnailUtility),
                            $"Could not delete previous thumbnail '{oldPath}': {exception.Message}");
                    }
                }

                return true;
            }
            catch (Exception exception)
            {
                Utils.LogError(nameof(AvatarUploadThumbnailUtility), $"Failed to save thumbnail asset: {exception.Message}");
                return false;
            }
        }

        private static string BuildThumbnailAssetPath(AvatarUploadSettings settings, string uploaderId)
        {
            var rawName = string.IsNullOrWhiteSpace(settings.avatarName)
                ? (settings.gameObject != null ? settings.gameObject.name : "avatar")
                : settings.avatarName;
            var namePart = SanitizeFileNamePart(rawName, "avatar");
            if (namePart.Length > 40) namePart = namePart.Substring(0, 40).TrimEnd('_', '.', ' ');
            if (namePart.Length == 0) namePart = "avatar";
            var idPart = SanitizeFileNamePart(uploaderId, "avatar");
            if (idPart.Length > 32) idPart = idPart.Substring(0, 32);
            return $"{AvatarUploadRegistry.ThumbnailsFolderPath}/{namePart}_{idPart}.png";
        }

        private static Texture2D? WriteAndImportThumbnailAsset(string assetPath, byte[] pngBytes)
        {
            try
            {
                var fullPath = Path.GetFullPath(assetPath);
                var directory = Path.GetDirectoryName(fullPath);
                if (!string.IsNullOrEmpty(directory)) Directory.CreateDirectory(directory);
                File.WriteAllBytes(fullPath, pngBytes);
                AssetDatabase.ImportAsset(assetPath, ImportAssetOptions.ForceUpdate);

                var importer = AssetImporter.GetAtPath(assetPath) as TextureImporter;
                if (importer != null)
                {
                    importer.textureType = TextureImporterType.Default;
                    importer.sRGBTexture = true;
                    importer.npotScale = TextureImporterNPOTScale.None;
                    importer.wrapMode = TextureWrapMode.Clamp;
                    importer.filterMode = FilterMode.Bilinear;
                    importer.maxTextureSize = 2048;
                    importer.alphaIsTransparency = true;
                    importer.isReadable = false;
                    importer.SaveAndReimport();
                }
                else
                {
                    AssetDatabase.Refresh();
                }

                return AssetDatabase.LoadAssetAtPath<Texture2D>(assetPath);
            }
            catch (Exception exception)
            {
                Utils.LogError(nameof(AvatarUploadThumbnailUtility), $"Failed to write thumbnail asset '{assetPath}': {exception.Message}");
                return null;
            }
        }

        private static void AssignThumbnail(AvatarUploadSettings settings, Texture2D texture, string undoName)
        {
            if (!EditorUtility.IsPersistent(settings)) Undo.RecordObject(settings, undoName);
            settings.thumbnail = texture;
            EditorUtility.SetDirty(settings);
            if (!EditorUtility.IsPersistent(settings) && PrefabUtility.IsPartOfPrefabInstance(settings))
                PrefabUtility.RecordPrefabInstancePropertyModifications(settings);
            AvatarUploadRegistryStore.Register(settings);
        }

        private static bool IsOwnedThumbnailPath(string assetPath, string? uploaderId)
        {
            if (!IsInsideThumbnailsFolder(assetPath) || string.IsNullOrWhiteSpace(uploaderId)) return false;
            var idPart = SanitizeFileNamePart(uploaderId, string.Empty);
            if (idPart.Length == 0) return false;
            if (idPart.Length > 32) idPart = idPart.Substring(0, 32);
            var fileName = Path.GetFileName(assetPath) ?? string.Empty;
            return fileName.EndsWith("_" + idPart + ".png", StringComparison.OrdinalIgnoreCase);
        }

        private static string EnsureUploaderId(AvatarUploadSettings settings)
        {
            if (!string.IsNullOrWhiteSpace(settings.uploaderId)) return settings.uploaderId;
            var id = Guid.NewGuid().ToString("N");
            if (!EditorUtility.IsPersistent(settings)) Undo.RecordObject(settings, "Generate Avatar Uploader ID");
            settings.uploaderId = id;
            EditorUtility.SetDirty(settings);
            if (!EditorUtility.IsPersistent(settings) && PrefabUtility.IsPartOfPrefabInstance(settings))
                PrefabUtility.RecordPrefabInstancePropertyModifications(settings);
            return id;
        }

        private static bool EnsureThumbnailsFolder()
        {
            try
            {
                EnsureFolderPath(AvatarUploadRegistry.FolderPath);
                EnsureFolderPath(AvatarUploadRegistry.ThumbnailsFolderPath);
                if (AssetDatabase.IsValidFolder(AvatarUploadRegistry.ThumbnailsFolderPath)) return true;

                Directory.CreateDirectory(Path.GetFullPath(AvatarUploadRegistry.ThumbnailsFolderPath));
                AssetDatabase.Refresh();
                return AssetDatabase.IsValidFolder(AvatarUploadRegistry.ThumbnailsFolderPath);
            }
            catch (Exception exception)
            {
                Utils.LogError(nameof(AvatarUploadThumbnailUtility), $"Could not create the thumbnails folder: {exception.Message}");
                return false;
            }
        }

        private static void EnsureFolderPath(string assetFolderPath)
        {
            if (string.IsNullOrEmpty(assetFolderPath)) return;
            if (AssetDatabase.IsValidFolder(assetFolderPath)) return;

            var parent = Path.GetDirectoryName(assetFolderPath)?.Replace('\\', '/') ?? string.Empty;
            if (parent.Length > 0 && !string.Equals(parent, assetFolderPath, StringComparison.OrdinalIgnoreCase))
                EnsureFolderPath(parent);

            if (parent.Length == 0) return;
            var folderName = Path.GetFileName(assetFolderPath);
            if (string.IsNullOrEmpty(folderName)) return;

            var guid = AssetDatabase.CreateFolder(parent, folderName);
            if (string.IsNullOrEmpty(guid) && !AssetDatabase.IsValidFolder(assetFolderPath))
            {
                Directory.CreateDirectory(Path.GetFullPath(assetFolderPath));
                AssetDatabase.Refresh();
            }
        }

        private static bool IsInsideThumbnailsFolder(string assetPath)
        {
            if (string.IsNullOrEmpty(assetPath)) return false;
            var folderPrefix = AvatarUploadRegistry.ThumbnailsFolderPath.TrimEnd('/') + "/";
            return assetPath.StartsWith(folderPrefix, StringComparison.OrdinalIgnoreCase);
        }

        private static bool IsSupportedImageFile(string filePath)
        {
            var extension = (Path.GetExtension(filePath) ?? string.Empty).ToLowerInvariant();
            return extension == ".png" || extension == ".jpg" || extension == ".jpeg";
        }

        private static string SanitizeFileNamePart(string? raw, string fallback)
        {
            var text = (raw ?? string.Empty).Trim();
            if (text.Length == 0) return fallback;
            var invalidChars = Path.GetInvalidFileNameChars();
            var builder = new StringBuilder(text.Length);
            foreach (var character in text)
            {
                if (char.IsWhiteSpace(character) ||
                    character == '/' ||
                    character == '\\' ||
                    character == ':' ||
                    character == '*' ||
                    character == '?' ||
                    character == '"' ||
                    character == '<' ||
                    character == '>' ||
                    character == '|' ||
                    character == '.' ||
                    Array.IndexOf(invalidChars, character) >= 0)
                {
                    builder.Append('_');
                }
                else
                {
                    builder.Append(character);
                }
            }

            var result = builder.ToString().Trim('_', '.', ' ');
            return result.Length == 0 ? fallback : result;
        }

        private static AvatarUploadSettings? FindSettingsClone(GameObject root, string uploaderId)
        {
            var components = root.GetComponentsInChildren<AvatarUploadSettings>(true);
            if (components == null || components.Length == 0) return null;
            if (!string.IsNullOrEmpty(uploaderId))
            {
                foreach (var component in components)
                {
                    if (component != null && string.Equals(component.uploaderId, uploaderId, StringComparison.Ordinal))
                        return component;
                }
            }

            return components.Length == 1 ? components[0] : null;
        }

        private static int[]? BuildIndexPath(Transform root, Transform target)
        {
            if (root == null || target == null) return null;
            if (target == root) return Array.Empty<int>();
            var indices = new List<int>();
            var current = target;
            while (current != null && current != root)
            {
                var parent = current.parent;
                if (parent == null) return null;
                indices.Add(current.GetSiblingIndex());
                current = parent;
            }

            if (current != root) return null;
            indices.Reverse();
            return indices.ToArray();
        }

        private static Transform? ResolveTransformByIndexPath(Transform root, int[] indices)
        {
            var current = root;
            foreach (var index in indices)
            {
                if (current == null || index < 0 || index >= current.childCount) return null;
                current = current.GetChild(index);
            }

            return current;
        }

        private static void CleanupPreview(GameObject? previewRoot, Scene previewScene)
        {
            try
            {
                if (previewRoot != null && EditorSceneManager.IsPreviewSceneObject(previewRoot))
                {
                    PrefabUtility.UnloadPrefabContents(previewRoot);
                    return;
                }
            }
            catch (Exception exception)
            {
                Utils.LogWarning(nameof(AvatarUploadThumbnailUtility), $"Could not unload the prefab preview: {exception.Message}");
            }

            try
            {
                if (previewScene.IsValid()) EditorSceneManager.ClosePreviewScene(previewScene);
            }
            catch (Exception exception)
            {
                Utils.LogWarning(nameof(AvatarUploadThumbnailUtility), $"Could not close the preview scene: {exception.Message}");
            }
        }

        private sealed class PostProcessState
        {
            public Component? Layer;
            public Behaviour? Behaviour;
            public bool Added;
            public bool OriginalEnabled;
            public bool RestoreLayerFields;
            public object? OriginalVolumeLayer;
            public Transform? OriginalVolumeTrigger;
        }
    }
}
#endif
