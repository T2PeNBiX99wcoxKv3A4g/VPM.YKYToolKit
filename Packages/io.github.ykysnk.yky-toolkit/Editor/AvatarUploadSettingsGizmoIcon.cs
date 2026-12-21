#if UNITY_EDITOR
using System;
using io.github.ykysnk.utils;
using io.github.ykysnk.utils.NonUdon;
using io.github.ykysnk.utils.NonUdon.Reflection;
using UnityEditor;
using UnityEngine;

namespace io.github.ykysnk.ykyToolkit.Editor
{
    /// <summary>
    ///     Automatically turns off Unity's Scene view component gizmo icon for
    ///     <see cref="AvatarUploadSettings" /> so the editor-only avatar metadata component does not add an extra 3D
    ///     icon on the avatar root. This follows Modular Avatar's approach of disabling the component's annotation icon
    ///     on editor load.
    /// </summary>
    [InitializeOnLoad]
    internal static class AvatarUploadSettingsGizmoIcon
    {
        private const int MonoBehaviourClassId = 114;
        private const string ComponentClassName = "AvatarUploadSettings";
        private static readonly Type? AnnotationUtilityType = ReflectionUtils.FindType("UnityEditor.AnnotationUtility");

        static AvatarUploadSettingsGizmoIcon()
        {
            EditorApplication.delayCall += DisableGizmoIcon;
        }

        /// <summary>
        ///     Reads the component's annotation icon state without changing it. Returns false when Unity's internal
        ///     annotation API is unavailable or the annotation has not been created yet.
        /// </summary>
        internal static bool TryGetGizmoIconEnabled(out bool enabled)
        {
            enabled = false;
            if (AnnotationUtilityType == null) return false;
            try
            {
                if (!Reflect.For(AnnotationUtilityType)
                        .Method("GetAnnotation", MonoBehaviourClassId, ComponentClassName)
                        .TryInvoke(out var annotation) || annotation == null)
                    return false;
                if (!Reflect.For(annotation).Field("iconEnabled").TryGet<int>(out var iconEnabled)) return false;
                enabled = iconEnabled != 0;
                return true;
            }
            catch (Exception)
            {
                return false;
            }
        }

        private static void DisableGizmoIcon()
        {
            try
            {
                if (TryGetGizmoIconEnabled(out var enabled) && !enabled) return;
                GizmoUtility.SetIconEnabled(typeof(AvatarUploadSettings), false);
            }
            catch (Exception exception)
            {
                Utils.LogWarning(nameof(AvatarUploadSettingsGizmoIcon),
                    $"Could not disable the Avatar Upload Settings gizmo icon: {exception.Message}");
            }
        }
    }
}
#endif
