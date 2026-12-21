#if UNITY_EDITOR
using System;
using io.github.ykysnk.utils;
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
        static AvatarUploadSettingsGizmoIcon()
        {
            EditorApplication.delayCall += DisableGizmoIcon;
        }

        private static void DisableGizmoIcon()
        {
            try
            {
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
