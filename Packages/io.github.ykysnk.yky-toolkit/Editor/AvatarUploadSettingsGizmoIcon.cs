#if UNITY_EDITOR
using System;
using io.github.ykysnk.utils;
using io.github.ykysnk.utils.Editor;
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

        internal static bool TryGetGizmoIconEnabled(out bool enabled) =>
            GizmoUtilityWrap.TryGetGizmoIconEnabled(typeof(AvatarUploadSettings), out enabled);

        private static void DisableGizmoIcon()
        {
            try
            {
                if (TryGetGizmoIconEnabled(out var enabled) && !enabled) return;
                if (!GizmoUtilityWrap.TrySetGizmoIconEnabled(typeof(AvatarUploadSettings), false))
                    Utils.LogWarning(nameof(AvatarUploadSettingsGizmoIcon),
                        "Could not disable the Avatar Upload Settings gizmo icon.");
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
