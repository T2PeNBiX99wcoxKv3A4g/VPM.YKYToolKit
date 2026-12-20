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
