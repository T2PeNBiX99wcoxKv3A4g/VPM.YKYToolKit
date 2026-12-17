using System;
using System.Reflection;
using HarmonyLib;
using io.github.ykysnk.utils.Editor.Patches;
using io.github.ykysnk.utils.NonUdon;
using JetBrains.Annotations;
using UnityEditor;
using UnityEditor.IMGUI.Controls;
using UnityEngine;
using Object = UnityEngine.Object;

namespace io.github.ykysnk.ykyToolkit.Editor.Patches
{
    /// <summary>
    ///     Makes the Project window draw the folder icons assigned through <see cref="FolderIconStore" /> and the real
    ///     generated image of the toolkit's texture containers instead of Unity's generic ScriptedImporter icon. Unity has
    ///     no API for either, so the icon getters of the asset grid/list (<c>FilterResult.icon</c>) and the two asset tree
    ///     views are patched; other entries keep their original icon.
    /// </summary>
    internal sealed class FolderIconPatches : PatchLoader<FolderIconPatches>
    {
        public override string QualifiedName => "io.github.ykysnk.yky-toolkit.folder-icons";
        public override string DisplayName => "YKY Toolkit / Folder icons";

        public override void Load(Harmony harmony) => Run(FolderIcons.Instance);

        internal sealed class FolderIcons : Patch<FolderIcons>
        {
            private const BindingFlags StaticNonPublic = BindingFlags.Static | BindingFlags.NonPublic;
            private const BindingFlags InstanceAny = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;

            public override bool Enabled => ReflectionUtils.FindType("UnityEditor.FilteredHierarchy") != null;

            protected override void Execute(Harmony harmony)
            {
                // The nested patch methods do the work.
            }

            [UsedImplicitly]
            private sealed class FilterResultIcon : PatchMethod<FilterResultIcon>
            {
                private static readonly Type? ResultType =
                    ReflectionUtils.FindType("UnityEditor.FilteredHierarchy")?
                        .GetNestedType("FilterResult", BindingFlags.Public | BindingFlags.NonPublic);

                private static readonly PropertyInfo? GuidProperty = ResultType?.GetProperty("guid", InstanceAny);
                private static readonly FieldInfo? InstanceIdField = ResultType?.GetField("instanceID", InstanceAny);

                public override MethodInfo? TargetMethod { get; } =
                    ResultType?.GetMethod("get_icon", InstanceAny);

                [UsedImplicitly]
                private static void Postfix(object? __instance, ref Texture2D __result)
                {
                    if (__instance == null) return;

                    Texture2D? icon = null;
                    string? guid = null;
                    try
                    {
                        guid = GuidProperty?.GetValue(__instance) as string;
                        if (!string.IsNullOrEmpty(guid)) icon = FolderIconStore.GetIcon(guid!);
                    }
                    catch
                    {
                        // Fall back to the instance id below.
                    }

                    int instanceId = 0;
                    try
                    {
                        if (InstanceIdField?.GetValue(__instance) is int id) instanceId = id;
                    }
                    catch
                    {
                        // No instance id available.
                    }

                    if (icon == null && instanceId != 0) icon = FolderIconStore.GetIconForInstance(instanceId);
                    if (icon == null && !string.IsNullOrEmpty(guid)) icon = ProjectAssetPreviews.GetPreview(guid);
                    if (icon == null && instanceId != 0) icon = ProjectAssetPreviews.GetPreviewForInstance(instanceId);

                    if (icon != null) __result = icon;
                }
            }

            [UsedImplicitly]
            private sealed class AssetsTreeIcon : PatchMethod<AssetsTreeIcon>
            {
                public override MethodInfo? TargetMethod { get; } =
                    TreeMethod("UnityEditor.AssetsTreeViewGUI");

                [UsedImplicitly]
                private static void Postfix(TreeViewItem item, ref Texture __result) => Replace(item, ref __result);
            }

            [UsedImplicitly]
            private sealed class ProjectColumnTreeIcon : PatchMethod<ProjectColumnTreeIcon>
            {
                public override MethodInfo? TargetMethod { get; } =
                    TreeMethod("UnityEditor.ProjectBrowserColumnOneTreeViewGUI");

                [UsedImplicitly]
                private static void Postfix(TreeViewItem item, ref Texture __result) => Replace(item, ref __result);
            }

            private static MethodInfo? TreeMethod(string typeName) =>
                ReflectionUtils.FindType(typeName)?.GetMethod("GetIconForItem", InstanceAny, null,
                    new[] { typeof(TreeViewItem) }, null);

            private static void Replace(TreeViewItem? item, ref Texture __result)
            {
                if (item == null) return;
                if (FolderIconStore.GetIconForInstance(item.id) is { } icon) __result = icon;
                else if (ProjectAssetPreviews.GetPreviewForInstance(item.id) is { } preview) __result = preview;
            }
        }
    }
}
