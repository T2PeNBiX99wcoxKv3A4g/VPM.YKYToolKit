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
                    return CaptureWithCamera(settings, camera, previewRoot.transform, false);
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

        private static bool CaptureSceneCamera(AvatarUploadSettings settings, Camera camera, Transform? avatarRoot)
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

                return CaptureWithCamera(settings, camera, avatarRoot, true);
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

        private static bool CaptureWithCamera(
            AvatarUploadSettings settings,
            Camera camera,
            Transform? avatarRootOverride = null,
            bool isolateSceneOutsideAvatar = false)
        {
            var previousActive = RenderTexture.active;
            var previousTarget = camera.targetTexture;
            var previousClearFlags = camera.clearFlags;
            var previousBackground = camera.backgroundColor;
            var cameraTransform = camera.transform;
            var savedLocalPosition = cameraTransform != null ? cameraTransform.localPosition : Vector3.zero;
            var savedLocalRotation = cameraTransform != null ? cameraTransform.localRotation : Quaternion.identity;
            var savedLocalScale = cameraTransform != null ? cameraTransform.localScale : Vector3.one;
            var postProcessState = new PostProcessState();
            RenderTexture? renderTexture = null;
            Texture2D? captured = null;
            var previousAllowAsyncCompilation = ShaderUtil.allowAsyncCompilation;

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
                // Force synchronous shader compilation for the capture. Activating an inactive avatar or rendering
                // a material for the first time would otherwise show Unity's cyan "shader still compiling" placeholder.
                if (previousAllowAsyncCompilation) ShaderUtil.allowAsyncCompilation = false;
                using (CaptureIsolationScope.Apply(settings, camera, avatarRootOverride, isolateSceneOutsideAvatar))
                {
                    camera.Render();
                }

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

                if (cameraTransform != null)
                {
                    try
                    {
                        if (cameraTransform.localPosition != savedLocalPosition)
                            cameraTransform.localPosition = savedLocalPosition;
                        if (cameraTransform.localRotation != savedLocalRotation)
                            cameraTransform.localRotation = savedLocalRotation;
                        if (cameraTransform.localScale != savedLocalScale)
                            cameraTransform.localScale = savedLocalScale;
                    }
                    catch (Exception exception)
                    {
                        Utils.LogWarning(nameof(AvatarUploadThumbnailUtility),
                            $"Could not restore the Capture Camera transform after capture: {exception.Message}");
                    }
                }

                RestorePostProcessing(postProcessState);

                try
                {
                    if (ShaderUtil.allowAsyncCompilation != previousAllowAsyncCompilation)
                        ShaderUtil.allowAsyncCompilation = previousAllowAsyncCompilation;
                }
                catch (Exception exception)
                {
                    Utils.LogWarning(nameof(AvatarUploadThumbnailUtility),
                        $"Could not restore asynchronous shader compilation after capture: {exception.Message}");
                }

                if (renderTexture != null)
                {
                    renderTexture.Release();
                    UnityEngine.Object.DestroyImmediate(renderTexture);
                }

                if (captured != null) UnityEngine.Object.DestroyImmediate(captured);
            }
        }

        private static Transform? ResolveAvatarRoot(AvatarUploadSettings settings)
        {
            if (settings == null || settings.gameObject == null) return null;
            var current = settings.transform;
            while (current != null)
            {
                foreach (var component in current.GetComponents<Component>())
                {
                    if (component == null) continue;
                    if (component.GetType().FullName == "VRC.SDK3.Avatars.Components.VRCAvatarDescriptor")
                        return current;
                }
                current = current.parent;
            }
            return settings.transform.root;
        }

        private sealed class CaptureIsolationScope : IDisposable
        {
            private static bool _warnedReactiveVisibilityFailure;

            private readonly List<(Renderer renderer, bool forceRenderingOff)> _hiddenRenderers = new();
            private readonly HashSet<Renderer> _hiddenRendererSet = new();
            private readonly List<(Behaviour behaviour, bool enabled)> _disabledBehaviours = new();
            private readonly HashSet<Behaviour> _disabledBehaviourSet = new();
            private readonly List<GameObject> _activatedObjects = new();
            private PropertyInfo? _ndmfPreviewDepthProperty;
            private int _originalNdmfPreviewDepth;
            private bool _restoreNdmfPreview;
            private bool _disposed;

            public static CaptureIsolationScope Apply(
                AvatarUploadSettings settings,
                Camera camera,
                Transform? avatarRootOverride,
                bool isolateSceneOutsideAvatar)
            {
                var scope = new CaptureIsolationScope();
                try
                {
                    scope.Initialize(settings, camera, avatarRootOverride, isolateSceneOutsideAvatar);
                    return scope;
                }
                catch (Exception exception)
                {
                    Utils.LogWarning(nameof(AvatarUploadThumbnailUtility),
                        $"Failed to isolate the avatar for thumbnail capture: {exception.Message}");
                    scope.Dispose();
                    return scope;
                }
            }

            private void Initialize(
                AvatarUploadSettings settings,
                Camera camera,
                Transform? avatarRootOverride,
                bool isolateSceneOutsideAvatar)
            {
                DisableNdmfPreview();

                var avatarRoot = avatarRootOverride != null ? avatarRootOverride : ResolveAvatarRoot(settings);
                if (avatarRoot != null) ActivateAvatarHierarchy(avatarRoot);
                var whitelist = new HashSet<Transform>();
                if (settings != null && settings.captureWhitelist != null)
                {
                    foreach (var go in settings.captureWhitelist)
                    {
                        if (go == null || EditorUtility.IsPersistent(go)) continue;
                        var scene = go.scene;
                        if (!scene.IsValid() || !scene.isLoaded) continue;
                        whitelist.Add(go.transform);
                    }
                }

                if (isolateSceneOutsideAvatar) IsolateSceneOutsideAvatar(avatarRoot, camera.transform, whitelist);
                if (avatarRoot != null) ApplyAvatarVisibility(avatarRoot, whitelist);
            }

            private void DisableNdmfPreview()
            {
                try
                {
                    var previewType = FindLoadedType("nadena.dev.ndmf.preview.NDMFPreview");
                    var property = previewType?.GetProperty("DisablePreviewDepth",
                        BindingFlags.Static | BindingFlags.Public);
                    if (property == null || property.PropertyType != typeof(int) || !property.CanRead || !property.CanWrite)
                        return;
                    _originalNdmfPreviewDepth = (int)property.GetValue(null, null);
                    property.SetValue(null, _originalNdmfPreviewDepth + 1, null);
                    _ndmfPreviewDepthProperty = property;
                    _restoreNdmfPreview = true;
                }
                catch (Exception)
                {
                    _ndmfPreviewDepthProperty = null;
                    _restoreNdmfPreview = false;
                }
            }

            private static void AddAncestors(Transform? transform, HashSet<Transform> result)
            {
                var current = transform;
                while (current != null)
                {
                    result.Add(current);
                    current = current.parent;
                }
            }

            private void IsolateSceneOutsideAvatar(Transform? avatarRoot, Transform cameraTransform, HashSet<Transform> whitelist)
            {
                var fullyKept = new HashSet<Transform>();
                var neededAncestors = new HashSet<Transform>();

                if (avatarRoot != null)
                {
                    fullyKept.Add(avatarRoot);
                    AddAncestors(avatarRoot.parent, neededAncestors);
                }

                foreach (var whitelistTransform in whitelist)
                {
                    if (whitelistTransform == null) continue;
                    fullyKept.Add(whitelistTransform);
                    AddAncestors(whitelistTransform.parent, neededAncestors);
                }

                if (cameraTransform != null)
                {
                    fullyKept.Add(cameraTransform);
                    AddAncestors(cameraTransform.parent, neededAncestors);
                }

                for (var i = 0; i < SceneManager.sceneCount; i++)
                {
                    Scene scene;
                    try { scene = SceneManager.GetSceneAt(i); }
                    catch (Exception) { continue; }
                    if (!scene.IsValid() || !scene.isLoaded) continue;
                    try
                    {
                        if (EditorSceneManager.IsPreviewScene(scene)) continue;
                    }
                    catch (Exception)
                    {
                        continue;
                    }

                    GameObject[] roots;
                    try { roots = scene.GetRootGameObjects(); }
                    catch (Exception) { continue; }
                    foreach (var root in roots)
                    {
                        if (root == null) continue;
                        IsolateSceneNode(root, fullyKept, neededAncestors);
                    }
                }
            }

            private void IsolateSceneNode(GameObject go, HashSet<Transform> fullyKept, HashSet<Transform> neededAncestors)
            {
                var transform = go.transform;
                if (fullyKept.Contains(transform)) return;
                if (!neededAncestors.Contains(transform))
                {
                    HideVisualsInSubtree(go);
                    return;
                }

                // The object itself is only a container for a kept child (avatar, whitelist or camera). Hide its
                // own visuals but keep it active so the child can render.
                HideVisualsOnObject(go);
                foreach (Transform child in transform)
                {
                    if (child != null) IsolateSceneNode(child.gameObject, fullyKept, neededAncestors);
                }
            }

            private void ApplyAvatarVisibility(Transform avatarRoot, HashSet<Transform> whitelist)
            {
                var actions = EvaluateReactiveVisibility(avatarRoot.gameObject, out var analyzed);
                if (!analyzed)
                    actions = EvaluateReactiveTogglesFallback(avatarRoot.gameObject);
                ApplyAvatarNode(avatarRoot, true, avatarRoot, actions, whitelist, true);
            }

            private void ApplyAvatarNode(
                Transform node,
                bool parentEffective,
                Transform avatarRoot,
                Dictionary<GameObject, bool> actions,
                HashSet<Transform> whitelist,
                bool isRoot)
            {
                if (whitelist.Contains(node)) return;

                var activeSelf = node.gameObject.activeSelf;
                var hasAction = actions.TryGetValue(node.gameObject, out var actionActive);
                var effective = parentEffective && (hasAction ? actionActive : activeSelf);

                if (!isRoot && hasAction && actionActive && parentEffective && !node.gameObject.activeInHierarchy)
                    ActivateInactiveChain(node, avatarRoot);

                if (!isRoot && !effective)
                {
                    HideVisualsInSubtree(node.gameObject);
                    return;
                }

                if (!isRoot && SafeCompareTag(node.gameObject, "EditorOnly"))
                {
                    HideVisualsInSubtree(node.gameObject);
                    return;
                }

                foreach (Transform child in node)
                {
                    if (child != null)
                        ApplyAvatarNode(child, effective, avatarRoot, actions, whitelist, false);
                }
            }

            private void ActivateAvatarHierarchy(Transform avatarRoot)
            {
                if (avatarRoot == null || avatarRoot.gameObject.activeInHierarchy) return;
                var chain = new List<GameObject>();
                var current = avatarRoot;
                while (current != null)
                {
                    if (!current.gameObject.activeSelf) chain.Add(current.gameObject);
                    current = current.parent;
                }

                for (var i = chain.Count - 1; i >= 0; i--)
                {
                    try
                    {
                        if (chain[i] == null || chain[i].activeSelf) continue;
                        chain[i].SetActive(true);
                        _activatedObjects.Add(chain[i]);
                    }
                    catch (Exception exception)
                    {
                        Utils.LogWarning(nameof(AvatarUploadThumbnailUtility),
                            $"Could not temporarily activate the avatar for thumbnail capture: {exception.Message}");
                    }
                }
            }

            private void ActivateInactiveChain(Transform node, Transform avatarRoot)
            {
                var chain = new List<GameObject>();
                var current = node;
                while (current != null)
                {
                    if (!current.gameObject.activeSelf) chain.Add(current.gameObject);
                    if (current == avatarRoot) break;
                    current = current.parent;
                }

                for (var i = chain.Count - 1; i >= 0; i--)
                {
                    try
                    {
                        if (chain[i] == null || chain[i].activeSelf) continue;
                        chain[i].SetActive(true);
                        _activatedObjects.Add(chain[i]);
                    }
                    catch (Exception exception)
                    {
                        Utils.LogWarning(nameof(AvatarUploadThumbnailUtility),
                            $"Could not temporarily activate '{chain[i]?.name}' for thumbnail capture: {exception.Message}");
                    }
                }
            }

            private void HideVisualsOnObject(GameObject go)
            {
                if (go == null) return;
                foreach (var renderer in go.GetComponents<Renderer>())
                    HideRenderer(renderer);
                foreach (var behaviour in go.GetComponents<Behaviour>())
                    if (IsVisualBehaviour(behaviour)) HideBehaviour(behaviour);
            }

            private void HideVisualsInSubtree(GameObject root)
            {
                if (root == null) return;
                foreach (var renderer in root.GetComponentsInChildren<Renderer>(true))
                    HideRenderer(renderer);
                foreach (var behaviour in root.GetComponentsInChildren<Behaviour>(true))
                    if (IsVisualBehaviour(behaviour)) HideBehaviour(behaviour);
            }

            private void HideRenderer(Renderer renderer)
            {
                if (renderer == null) return;
                if (!_hiddenRendererSet.Add(renderer)) return;
                _hiddenRenderers.Add((renderer, renderer.forceRenderingOff));
                renderer.forceRenderingOff = true;
            }

            private void HideBehaviour(Behaviour behaviour)
            {
                if (behaviour == null) return;
                if (!_disabledBehaviourSet.Add(behaviour)) return;
                _disabledBehaviours.Add((behaviour, behaviour.enabled));
                if (behaviour.enabled) behaviour.enabled = false;
            }

            private static bool IsVisualBehaviour(Behaviour behaviour)
            {
                return behaviour is Light ||
                       behaviour is Canvas ||
                       behaviour is Projector ||
                       behaviour is ReflectionProbe ||
                       behaviour is Terrain;
            }

            private static bool SafeCompareTag(GameObject go, string tag)
            {
                try { return go.CompareTag(tag); }
                catch (Exception) { return false; }
            }

            private static Type? FindLoadedType(string fullName)
            {
                foreach (var assembly in AppDomain.CurrentDomain.GetAssemblies())
                {
                    try
                    {
                        var type = assembly.GetType(fullName, false);
                        if (type != null) return type;
                    }
                    catch (Exception)
                    {
                        // Skip assemblies that cannot be inspected.
                    }
                }
                return null;
            }

            private static Dictionary<GameObject, bool> EvaluateReactiveVisibility(GameObject avatarRoot, out bool analyzed)
            {
                analyzed = false;
                var result = new Dictionary<GameObject, bool>();
                try
                {
                    var analyzerType = FindLoadedType("nadena.dev.modular_avatar.core.editor.ReactiveObjectAnalyzer");
                    var computeContextType = FindLoadedType("nadena.dev.ndmf.preview.ComputeContext");
                    if (analyzerType == null || computeContextType == null) return result;

                    var nullContextProperty = computeContextType.GetProperty("NullContext",
                        BindingFlags.Static | BindingFlags.Public);
                    var computeContext = nullContextProperty?.GetValue(null, null);
                    if (computeContext == null) return result;

                    ConstructorInfo? constructor = null;
                    foreach (var candidate in analyzerType.GetConstructors(
                                 BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic))
                    {
                        var parameters = candidate.GetParameters();
                        if (parameters.Length == 1 && parameters[0].ParameterType == computeContextType)
                        {
                            constructor = candidate;
                            break;
                        }
                    }
                    if (constructor == null) return result;

                    var analyzer = constructor.Invoke(new[] { computeContext });
                    MethodInfo? analyzeMethod = null;
                    foreach (var candidate in analyzerType.GetMethods(
                                 BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic))
                    {
                        if (!string.Equals(candidate.Name, "Analyze", StringComparison.Ordinal)) continue;
                        var parameters = candidate.GetParameters();
                        if (parameters.Length == 1 && parameters[0].ParameterType == typeof(GameObject))
                        {
                            analyzeMethod = candidate;
                            break;
                        }
                    }
                    if (analyzeMethod == null) return result;

                    var analysis = analyzeMethod.Invoke(analyzer, new object[] { avatarRoot });
                    if (analysis == null) return result;

                    var initialActionsField = analysis.GetType().GetField("InitialActions",
                        BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
                    var actionsObject = initialActionsField?.GetValue(analysis);
                    if (actionsObject == null) return result;

                    var actionValues = new List<object>();
                    if (actionsObject is System.Collections.IDictionary dictionary)
                    {
                        foreach (System.Collections.DictionaryEntry entry in dictionary)
                            if (entry.Value != null) actionValues.Add(entry.Value);
                    }
                    else if (actionsObject is System.Collections.IEnumerable enumerable)
                    {
                        foreach (var entry in enumerable)
                        {
                            if (entry == null) continue;
                            var valueProperty = entry.GetType().GetProperty("Value");
                            var value = valueProperty != null ? valueProperty.GetValue(entry, null) : null;
                            if (value != null) actionValues.Add(value);
                        }
                    }

                    foreach (var action in actionValues)
                    {
                        var actionType = action.GetType();
                        if (!actionType.FullName.EndsWith(".DriveActiveState", StringComparison.Ordinal)) continue;
                        var target = actionType.GetProperty("Target",
                            BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)?.GetValue(action, null) as GameObject;
                        var activeProperty = actionType.GetProperty("Active",
                            BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
                        if (target == null || activeProperty == null) continue;
                        var active = (bool)activeProperty.GetValue(action, null);
                        if (!target.transform.IsChildOf(avatarRoot.transform)) continue;
                        result[target] = active;
                    }

                    analyzed = true;
                }
                catch (Exception exception)
                {
                    if (!_warnedReactiveVisibilityFailure)
                    {
                        _warnedReactiveVisibilityFailure = true;
                        Utils.LogWarning(nameof(AvatarUploadThumbnailUtility),
                            $"Could not evaluate Modular Avatar reactive visibility for thumbnail capture: {exception.Message}");
                    }
                }
                return result;
            }

            private static Dictionary<GameObject, bool> EvaluateReactiveTogglesFallback(GameObject avatarRoot)
            {
                var result = new Dictionary<GameObject, bool>();
                try
                {
                    foreach (var component in avatarRoot.GetComponentsInChildren<MonoBehaviour>(true))
                    {
                        if (component == null || !component.enabled || !component.gameObject.activeInHierarchy) continue;
                        var type = component.GetType();
                        if (!string.Equals(type.FullName, "nadena.dev.modular_avatar.core.ModularAvatarObjectToggle",
                                StringComparison.Ordinal)) continue;
                        var invertedProperty = type.GetProperty("Inverted", BindingFlags.Instance | BindingFlags.Public);
                        if (invertedProperty != null && (bool)invertedProperty.GetValue(component, null)) continue;
                        var objectsProperty = type.GetProperty("Objects", BindingFlags.Instance | BindingFlags.Public);
                        if (objectsProperty?.GetValue(component, null) is not System.Collections.IEnumerable entries) continue;
                        foreach (var entry in entries)
                        {
                            if (entry == null) continue;
                            var entryType = entry.GetType();
                            var reference = entryType.GetField("Object", BindingFlags.Instance | BindingFlags.Public)?.GetValue(entry);
                            var active = entryType.GetField("Active", BindingFlags.Instance | BindingFlags.Public) != null &&
                                         (bool)entryType.GetField("Active", BindingFlags.Instance | BindingFlags.Public)!.GetValue(entry);
                            if (reference == null) continue;
                            var getMethod = reference.GetType().GetMethod("Get", new[] { typeof(Component) });
                            var target = getMethod?.Invoke(reference, new object[] { component }) as GameObject;
                            if (target == null || !target.transform.IsChildOf(avatarRoot.transform)) continue;
                            result[target] = active;
                        }
                    }
                }
                catch (Exception)
                {
                    // Fallback is best-effort when Modular Avatar is not installed or its API changed.
                }
                return result;
            }

            public void Dispose()
            {
                if (_disposed) return;
                _disposed = true;

                for (var i = _disabledBehaviours.Count - 1; i >= 0; i--)
                {
                    var (behaviour, enabled) = _disabledBehaviours[i];
                    try
                    {
                        if (behaviour != null && behaviour.enabled != enabled) behaviour.enabled = enabled;
                    }
                    catch (Exception exception)
                    {
                        Utils.LogWarning(nameof(AvatarUploadThumbnailUtility),
                            $"Could not restore a hidden component after capture: {exception.Message}");
                    }
                }

                for (var i = _hiddenRenderers.Count - 1; i >= 0; i--)
                {
                    var (renderer, forceRenderingOff) = _hiddenRenderers[i];
                    try
                    {
                        if (renderer != null && renderer.forceRenderingOff != forceRenderingOff)
                            renderer.forceRenderingOff = forceRenderingOff;
                    }
                    catch (Exception exception)
                    {
                        Utils.LogWarning(nameof(AvatarUploadThumbnailUtility),
                            $"Could not restore a hidden renderer after capture: {exception.Message}");
                    }
                }

                for (var i = _activatedObjects.Count - 1; i >= 0; i--)
                {
                    var go = _activatedObjects[i];
                    try
                    {
                        if (go != null && go.activeSelf) go.SetActive(false);
                    }
                    catch (Exception exception)
                    {
                        Utils.LogWarning(nameof(AvatarUploadThumbnailUtility),
                            $"Could not restore a temporarily activated object after capture: {exception.Message}");
                    }
                }

                if (_restoreNdmfPreview && _ndmfPreviewDepthProperty != null)
                {
                    try { _ndmfPreviewDepthProperty.SetValue(null, _originalNdmfPreviewDepth, null); }
                    catch (Exception) { }
                }
                _restoreNdmfPreview = false;
                _ndmfPreviewDepthProperty = null;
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
