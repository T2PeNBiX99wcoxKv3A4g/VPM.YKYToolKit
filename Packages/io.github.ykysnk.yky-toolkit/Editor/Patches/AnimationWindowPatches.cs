using System.Reflection;
using HarmonyLib;
using io.github.ykysnk.utils.Editor.Patches;
using io.github.ykysnk.utils.NonUdon;
using JetBrains.Annotations;
using UnityEditor;
using UnityEngine;

namespace io.github.ykysnk.ykyToolkit.Editor.Patches
{
    /// <summary>
    ///     Adds the Animator parameter curve editor to Unity's Animation window tab context menu. (Patching the
    ///     Animation window toolbar method directly fails during assembly load because its style class cannot initialize
    ///     there, so the tab menu is the reliable entry point.)
    /// </summary>
    internal sealed class AnimationWindowPatches : Patch<AnimationWindowPatches>
    {
        private const string AnimationWindowTypeName = "UnityEditor.AnimationWindow";

        private static readonly MethodInfo? Target = FindTarget();

        private static MethodInfo? FindTarget()
        {
            var type = ReflectionUtils.FindType(AnimationWindowTypeName);
            if (type == null) return null;
            try
            {
                return ReflectionWrapper.GetMethod(type, "AddItemsToMenu", typeof(GenericMenu));
            }
            catch
            {
                return null;
            }
        }

        public override string QualifiedName => "io.github.ykysnk.yky-toolkit.animation-window-parameters";
        public override string DisplayName => "YKY Toolkit / Animation window parameter entry";

        public override bool Enabled => Target != null;

        protected override void Execute(Harmony harmony)
        {
            // The nested patch method does the work.
        }

        [UsedImplicitly]
        private sealed class AddItemsToMenu : PatchMethod<AddItemsToMenu>
        {
            public override MethodInfo? TargetMethod => Target;

            [UsedImplicitly]
            private static void Postfix(object? __instance, GenericMenu? menu)
            {
                if (menu == null) return;
                menu.AddItem(new GUIContent("YKY Toolkit/Animator Parameter Curves..."), false, () =>
                    AnimatorParameterWindow.Open(AnimatorParameterWindow.GetClipFromAnimationWindow(__instance)));
            }
        }
    }
}
