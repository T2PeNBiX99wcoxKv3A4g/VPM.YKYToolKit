using io.github.ykysnk.Localization.Editor;
using UnityEditor;
using UnityEngine;

namespace io.github.ykysnk.ykyToolkit.Editor
{
    /// <summary>
    ///     Shared IMGUI warning shown by inspectors that have a full UI Toolkit implementation but are running in an
    ///     IMGUI-only editor context. Installing UI Toolkit Patches lets those contexts host the UI Toolkit inspector.
    /// </summary>
    internal static class UiToolkitPatchesSupport
    {
        private const string WarningKey = "label.ui_toolkit_patches.imgui_warning";
        private const string InstallKey = "label.ui_toolkit_patches.install";
        private const string InstallUrl = "https://t2penbix99wcoxkv3a4g.github.io/VPM/";

        internal static void DrawImGuiWarning()
        {
            using (new EditorGUILayout.VerticalScope(EditorStyles.helpBox))
            {
                EditorGUILayout.LabelField(WarningKey.S(), EditorStyles.wordWrappedLabel);
                using (new EditorGUILayout.HorizontalScope())
                {
                    GUILayout.FlexibleSpace();
                    if (GUILayout.Button(InstallKey.S(), GUILayout.Width(120f)))
                        Application.OpenURL(InstallUrl);
                }
            }
        }
    }
}
