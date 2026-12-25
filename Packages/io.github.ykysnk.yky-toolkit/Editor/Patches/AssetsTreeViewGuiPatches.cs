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
    ///     Replaces icons in Unity's <c>AssetsTreeViewGUI.GetIconForItem</c> with folder icons and generated
    ///     texture-container previews.
    /// </summary>
    internal sealed class AssetsTreeViewGuiPatches : Patch<AssetsTreeViewGuiPatches>
    {
        private static readonly MethodInfo? Target = FindTarget();

        private static MethodInfo? FindTarget()
        {
            var type = ReflectionUtils.FindType("UnityEditor.AssetsTreeViewGUI");
            if (type == null) return null;
            try
            {
                return ReflectionWrapper.GetMethod(type, "GetIconForItem", typeof(TreeViewItem));
            }
            catch
            {
                return null;
            }
        }

        public override string QualifiedName => "io.github.ykysnk.yky-toolkit.assets-tree-view-icon";
        public override string DisplayName => "YKY Toolkit / Assets tree view icon";

        public override bool Enabled => Target != null;

        protected override void Execute(Harmony harmony)
        {
            // The nested patch method does the work.
        }

        [UsedImplicitly]
        private sealed class AssetsTreeIcon : PatchMethod<AssetsTreeIcon>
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
