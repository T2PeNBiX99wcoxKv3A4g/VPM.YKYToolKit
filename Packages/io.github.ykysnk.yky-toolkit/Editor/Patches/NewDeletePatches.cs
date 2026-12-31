using System;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using io.github.ykysnk.utils;
using io.github.ykysnk.utils.Editor.Patches;
using io.github.ykysnk.utils.NonUdon;
using io.github.ykysnk.utils.NonUdon.Reflection;
using JetBrains.Annotations;
using UnityEditor;
using UnityEngine;

namespace io.github.ykysnk.ykyToolkit.Editor.Patches
{
    /// <summary>
    ///     Routes the native Delete commands of the Project window, Hierarchy and Scene view through NewDelete so
    ///     the confirmation dialog and delete history apply without a global menu hotkey.
    /// </summary>
    internal sealed class NewDeletePatches : Patch<NewDeletePatches>
    {
        private static readonly Type? ProjectBrowserType = ReflectionUtils.FindType("UnityEditor.ProjectBrowser");
        private static readonly MethodInfo? ProjectDeleteSelectedAssets =
            FindMethod("UnityEditor.ProjectBrowser", "DeleteSelectedAssets", typeof(bool));
        private static readonly MethodInfo? HierarchyDeleteGo =
            FindMethod("UnityEditor.SceneHierarchy", "DeleteGO");
        private static readonly MethodInfo? SceneViewCommandsGui =
            FindMethod("UnityEditor.SceneView", "CommandsGUI");

        private static MethodInfo? FindMethod(string typeName, string methodName, params Type[] parameterTypes)
        {
            var type = ReflectionUtils.FindType(typeName);
            if (type == null) return null;
            try
            {
                return ReflectionWrapper.GetMethod(type, methodName, parameterTypes);
            }
            catch
            {
                return null;
            }
        }

        public override string QualifiedName => "io.github.ykysnk.yky-toolkit.delete-replacement";
        public override string DisplayName => "YKY Toolkit / Delete replacement";

        protected override void Execute(Harmony harmony)
        {
        }

        [UsedImplicitly]
        private sealed class ProjectDeleteSelectedAssetsPatch : PatchMethod<ProjectDeleteSelectedAssetsPatch>
        {
            public override MethodInfo? TargetMethod => ProjectDeleteSelectedAssets;
            public override bool Enabled => TargetMethod != null;

            [UsedImplicitly]
            private static bool Prefix()
            {
                NewDelete.DeletePaths(CollectProjectBrowserPaths());
                return false;
            }

            private static List<string> CollectProjectBrowserPaths()
            {
                var paths = new List<string>();
                if (ProjectBrowserType != null)
                {
                    try
                    {
                        if (Reflect.For(ProjectBrowserType).Method("GetTreeViewFolderSelection", false)
                                .TryInvoke(out var result))
                        {
                            var instanceIds = result as int[];
                            if (instanceIds != null && instanceIds.Length > 0)
                            {
                                foreach (var instanceId in instanceIds)
                                {
                                    var obj = EditorUtility.InstanceIDToObject(instanceId);
                                    var path = obj != null ? AssetDatabase.GetAssetPath(obj) : string.Empty;
                                    if (!string.IsNullOrEmpty(path)) paths.Add(path);
                                }
                            }
                        }
                    }
                    catch (Exception)
                    {
                        // Fall back to the shared selection below.
                    }
                }

                if (paths.Count == 0)
                {
                    var guids = Selection.assetGUIDs;
                    if (guids != null)
                    {
                        foreach (var guid in guids)
                        {
                            var path = AssetDatabase.GUIDToAssetPath(guid);
                            if (!string.IsNullOrEmpty(path)) paths.Add(path);
                        }
                    }
                }

                return paths;
            }
        }

        [UsedImplicitly]
        private sealed class HierarchyDeletePatch : PatchMethod<HierarchyDeletePatch>
        {
            public override MethodInfo? TargetMethod => HierarchyDeleteGo;
            public override bool Enabled => TargetMethod != null;

            [UsedImplicitly]
            private static bool Prefix()
            {
                NewDelete.DeleteSelectedSceneObjects();
                return false;
            }
        }

        [UsedImplicitly]
        private sealed class SceneViewDeletePatch : PatchMethod<SceneViewDeletePatch>
        {
            public override MethodInfo? TargetMethod => SceneViewCommandsGui;
            public override bool Enabled => TargetMethod != null;

            [UsedImplicitly]
            private static bool Prefix()
            {
                var current = Event.current;
                if (current == null || current.type != EventType.ExecuteCommand) return true;
                if (current.commandName != "Delete" && current.commandName != "SoftDelete") return true;
                NewDelete.DeleteSelectedSceneObjects();
                current.Use();
                return false;
            }
        }
    }
}
