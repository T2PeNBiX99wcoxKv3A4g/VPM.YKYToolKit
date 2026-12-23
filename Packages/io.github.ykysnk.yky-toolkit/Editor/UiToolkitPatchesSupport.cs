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

        internal static void DrawImGuiWarning()
        {
            EditorGUILayout.HelpBox(WarningKey.S(), MessageType.Warning);
        }
    }
}
