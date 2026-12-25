using System.Reflection;
using HarmonyLib;
using io.github.ykysnk.utils.Editor.Patches;
using io.github.ykysnk.utils.NonUdon;
using JetBrains.Annotations;
using UnityEditor.IMGUI.Controls;
using UnityEngine;

namespace io.github.ykysnk.ykyToolkit.Editor.Patches
{
    /// <summary>
    ///     Replaces icons in Unity's <c>ProjectBrowserColumnOneTreeViewGUI.GetIconForItem</c> with folder icons and
    ///     generated texture-container previews.
    /// </summary>
    internal sealed class ProjectBrowserColumnOneTreeViewGuiPatches : Patch<ProjectBrowserColumnOneTreeViewGuiPatches>
    {
        private const BindingFlags InstanceAny = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;

        private static readonly MethodInfo? Target =
            ReflectionUtils.FindType("UnityEditor.ProjectBrowserColumnOneTreeViewGUI")?
                .GetMethod("GetIconForItem", InstanceAny, null, new[] { typeof(TreeViewItem) }, null);

        public override string QualifiedName => "io.github.ykysnk.yky-toolkit.project-column-tree-view-icon";
        public override string DisplayName => "YKY Toolkit / Project column tree view icon";

        public override bool Enabled => Target != null;

        protected override void Execute(Harmony harmony)
        {
            // The nested patch method does the work.
        }

        [UsedImplicitly]
        private sealed class ProjectColumnTreeIcon : PatchMethod<ProjectColumnTreeIcon>
        {
            public override MethodInfo? TargetMethod => Target;

            [UsedImplicitly]
            private static void Postfix(TreeViewItem? item, ref Texture __result)
            {
                if (item == null) return;
                if (FolderIconPatchHelper.Resolve(null, item.id) is { } icon) __result = icon;
            }
        }
    }
}
