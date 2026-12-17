using System.Reflection;
using HarmonyLib;
using io.github.ykysnk.utils.Editor.Patches;
using JetBrains.Annotations;
using UnityEditor;
using UnityEngine;
using Object = UnityEngine.Object;

namespace io.github.ykysnk.ykyToolkit.Editor.Patches
{
    /// <summary>
    ///     Replaces Inspector component icons in <see cref="AssetPreview.GetMiniThumbnail(Object)" />. User-configured
    ///     replacements are always available; the built-in VRChat icons from lilEditorToolbox are applied on top when
    ///     that package is installed, and custom entries override them.
    /// </summary>
    internal sealed class ComponentIconPatches : PatchLoader<ComponentIconPatches>
    {
        public override string QualifiedName => "io.github.ykysnk.yky-toolkit.component-icons";
        public override string DisplayName => "YKY Toolkit / Component icons";

        public override void Load(Harmony harmony) => Run(ComponentIcons.Instance);

        internal sealed class ComponentIcons : Patch<ComponentIcons>
        {
            protected override void Execute(Harmony harmony)
            {
                // The nested patch method does the work.
            }

            [UsedImplicitly]
            private sealed class MiniThumbnail : PatchMethod<MiniThumbnail>
            {
                public override MethodInfo? TargetMethod { get; } = typeof(AssetPreview).GetMethod(
                    nameof(AssetPreview.GetMiniThumbnail), BindingFlags.Public | BindingFlags.Static, null,
                    new[]
                    {
                        typeof(Object)
                    }, null);

                [UsedImplicitly]
                private static void Postfix(Object? obj, ref Texture2D __result)
                {
                    if (obj == null) return;

                    var custom = ComponentIconOverrides.FindIcon(obj.GetType());
                    if (custom != null)
                    {
                        __result = custom;
                        return;
                    }

#if YKYTOOLKIT_LILEDITORTOOLBOX
                    if (!LilEditorToolboxIconPatches.InspectorIconsEnabled) return;
                    var builtIn = LilEditorToolboxIconPatches.FindIcon(obj.GetType());
                    if (builtIn != null) __result = builtIn;
#endif
                }
            }
        }
    }
}
