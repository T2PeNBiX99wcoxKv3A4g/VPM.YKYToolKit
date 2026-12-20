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

    }
}
#endif
