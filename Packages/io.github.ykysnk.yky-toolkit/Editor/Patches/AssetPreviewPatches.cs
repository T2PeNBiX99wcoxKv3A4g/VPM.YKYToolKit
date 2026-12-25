using System.Reflection;
using HarmonyLib;
using io.github.ykysnk.utils.Editor.Patches;
using io.github.ykysnk.utils.NonUdon;
using JetBrains.Annotations;
using UnityEditor;
using UnityEngine;
using Object = UnityEngine.Object;

namespace io.github.ykysnk.ykyToolkit.Editor.Patches
{
    /// <summary>
    ///     Replaces component icons in <see cref="AssetPreview.GetMiniThumbnail(Object)" />. User-configured replacements
    ///     are always available; the bundled VRChat icons are applied when the replacement option is enabled, and custom
    ///     entries override them.
    /// </summary>
    internal sealed class AssetPreviewPatches : Patch<AssetPreviewPatches>
    {
        private static readonly MethodInfo? Target = FindTarget();

        private static MethodInfo? FindTarget()
        {
            try
            {
                return ReflectionWrapper.GetMethod(typeof(AssetPreview), nameof(AssetPreview.GetMiniThumbnail),
                    typeof(Object));
            }
            catch
            {
                return null;
            }
        }

        public override string QualifiedName => "io.github.ykysnk.yky-toolkit.component-icons";
        public override string DisplayName => "YKY Toolkit / Component icons";

        public override bool Enabled => Target != null;

        protected override void Execute(Harmony harmony)
        {
            VrcComponentIcons.InitializePatchGuard(harmony);
        }

        [UsedImplicitly]
        private sealed class MiniThumbnail : PatchMethod<MiniThumbnail>
        {
            public override MethodInfo? TargetMethod => Target;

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

                if (!VrcComponentIcons.InspectorIconsEnabled) return;
                var builtIn = VrcComponentIcons.FindIcon(obj.GetType());
                if (builtIn != null) __result = builtIn;
            }
        }
    }
}
