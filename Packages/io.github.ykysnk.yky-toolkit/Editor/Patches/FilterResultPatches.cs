using System;
using System.Reflection;
using HarmonyLib;
using io.github.ykysnk.utils.Editor.Patches;
using io.github.ykysnk.utils.NonUdon;
using io.github.ykysnk.utils.NonUdon.Reflection;
using JetBrains.Annotations;
using UnityEngine;

namespace io.github.ykysnk.ykyToolkit.Editor.Patches
{
    /// <summary>
    ///     Replaces icons in Unity's project-window <c>FilteredHierarchy.FilterResult.icon</c> with folder icons and the
    ///     generated texture-container previews. Other entries keep their original icon.
    /// </summary>
    internal sealed class FilterResultPatches : Patch<FilterResultPatches>
    {
        private static readonly Type? ResultType = ReflectionUtils.FindType("UnityEditor.FilteredHierarchy+FilterResult");
        private static readonly MethodInfo? Target = FindTarget();

        private static MethodInfo? FindTarget()
        {
            if (ResultType == null) return null;
            try
            {
                return ReflectionWrapper.GetMethod(ResultType, "get_icon");
            }
            catch
            {
                return null;
            }
        }

        public override string QualifiedName => "io.github.ykysnk.yky-toolkit.filter-result-icon";
        public override string DisplayName => "YKY Toolkit / Filter result icon";

        public override bool Enabled => Target != null;

        protected override void Execute(Harmony harmony)
        {
            // The nested patch method does the work.
        }

        [UsedImplicitly]
        private sealed class FilterResultIcon : PatchMethod<FilterResultIcon>
        {
            public override MethodInfo? TargetMethod => Target;

            [UsedImplicitly]
            private static void Postfix(object? __instance, ref Texture2D __result)
            {
                if (__instance == null) return;

                string? guid = null;
                try
                {
                    if (Reflect.For(__instance).Property("guid").TryGet<object>(out var value))
                        guid = value as string;
                }
                catch
                {
                    // Fall back to the instance id below.
                }

                var instanceId = 0;
                try
                {
                    if (Reflect.For(__instance).Field("instanceID").TryGet<int>(out var id)) instanceId = id;
                }
                catch
                {
                    // No instance id available.
                }

                if (FolderIconPatchHelper.Resolve(guid, instanceId) is { } icon) __result = icon;
            }
        }
    }
}
