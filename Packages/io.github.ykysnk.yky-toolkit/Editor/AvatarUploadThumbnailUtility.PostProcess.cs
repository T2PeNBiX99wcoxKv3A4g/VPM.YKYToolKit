#if YKYTOOLKIT_VRC_AVATARS
using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using io.github.ykysnk.utils;
using io.github.ykysnk.utils.NonUdon;
using io.github.ykysnk.utils.NonUdon.Reflection;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace io.github.ykysnk.ykyToolkit.Editor
{
    internal static partial class AvatarUploadThumbnailUtility
    {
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

            var layerAccess = Reflect.For(layer);
            var volumeLayerField = layerAccess.Field("volumeLayer");
            var volumeTriggerField = layerAccess.Field("volumeTrigger");
            if (!state.Added)
            {
                state.RestoreLayerFields = true;
                state.OriginalVolumeLayer = volumeLayerField.TryGet<object>(out var originalLayer)
                    ? originalLayer
                    : null;
                state.OriginalVolumeTrigger = volumeTriggerField.TryGet<object>(out var originalTrigger)
                    ? originalTrigger as Transform
                    : null;
            }

            try
            {
                if (volumeTriggerField.Exists && volumeTriggerField.MemberType != null &&
                    typeof(Transform).IsAssignableFrom(volumeTriggerField.MemberType))
                    volumeTriggerField.Set(camera.transform);

                if (volumeLayerField.Exists && volumeLayerField.MemberType != null)
                {
                    var layerMaskValue = CreateAllLayersValue(volumeLayerField.MemberType);
                    if (layerMaskValue != null) volumeLayerField.Set(layerMaskValue);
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
                    var layerAccess = Reflect.For(state.Layer);
                    var volumeLayerField = layerAccess.Field("volumeLayer");
                    var volumeTriggerField = layerAccess.Field("volumeTrigger");
                    if (volumeLayerField.Exists && state.OriginalVolumeLayer != null)
                        volumeLayerField.Set(state.OriginalVolumeLayer);
                    if (volumeTriggerField.Exists && volumeTriggerField.MemberType != null &&
                        typeof(Transform).IsAssignableFrom(volumeTriggerField.MemberType))
                        volumeTriggerField.Set(state.OriginalVolumeTrigger);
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
            var type = ReflectionUtils.FindType(PostProcessLayerTypeName);
            return type != null && typeof(Component).IsAssignableFrom(type) ? type : null;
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
                if (ReflectionUtils.TryInstantiate(fieldType, new object?[] { int.MaxValue }, out object? instance))
                    return instance;
                if (!ReflectionUtils.TryInstantiate(fieldType, Array.Empty<object?>(), out instance) ||
                    instance == null)
                    return null;
                var valueProperty = Reflect.For(instance).Property("value");
                if (valueProperty.CanWrite) valueProperty.Set(int.MaxValue);
                return instance;
            }
            catch (Exception)
            {
                return null;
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
