using System;
using System.Reflection;
using HarmonyLib;
using io.github.ykysnk.utils;
using io.github.ykysnk.utils.Editor.Patches;
using io.github.ykysnk.utils.NonUdon;
using JetBrains.Annotations;

namespace io.github.ykysnk.ykyToolkit.Editor.Patches
{
    /// <summary>
    ///     Replaces Unity's IMGUI Import Unity Package dialog with <see cref="PackageImportWindow" /> (UI Toolkit).
    ///     The package wizard keeps owning the import data and actions; only the window creation and closing are
    ///     redirected, so the actual import, multi-step flow and cancellation still run through Unity's code.
    /// </summary>
    internal sealed class PackageImportPatches : PatchLoader<PackageImportPatches>
    {
        public override string QualifiedName => "io.github.ykysnk.yky-toolkit.import-package-window";
        public override string DisplayName => "YKY Toolkit / Import Unity Package window";

        public override void Load(Harmony harmony) => Run(PackageImportPatch.Instance);

        internal sealed class PackageImportPatch : Patch<PackageImportPatch>
        {
            private const BindingFlags InstanceAny = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;

            public override bool Enabled => PackageImportBridge.IsSupported;

            protected override void Execute(Harmony harmony)
            {
                // The nested patch methods do the work.
            }

            [UsedImplicitly]
            private sealed class ShowImportWindow : PatchMethod<ShowImportWindow>
            {
                public override MethodInfo? TargetMethod { get; } = Resolve();

                private static MethodInfo? Resolve()
                {
                    if (!PackageImportBridge.IsSupported) return null;
                    var itemArrayType = PackageImportBridge.ItemType!.MakeArrayType();
                    return PackageImportBridge.WizardType?.GetMethod("ShowImportWindow", InstanceAny, null,
                        new[] { itemArrayType }, null);
                }

                [UsedImplicitly]
                private static bool Prefix(object? __0)
                {
                    if (__0 == null) return true;
                    try
                    {
                        PackageImportWindow.ShowForWizard(PackageImportBridge.WizardInstance, __0);
                        return false;
                    }
                    catch (Exception exception)
                    {
                        Utils.LogWarning(nameof(ShowImportWindow),
                            $"Could not open the UI Toolkit package import window; using Unity's window instead: {exception.Message}");
                        return true;
                    }
                }
            }

            [UsedImplicitly]
            private sealed class CloseImportWindow : PatchMethod<CloseImportWindow>
            {
                public override MethodInfo? TargetMethod { get; } = Resolve();

                private static MethodInfo? Resolve()
                {
                    if (!PackageImportBridge.IsSupported) return null;
                    return PackageImportBridge.WizardType?.GetMethod("CloseImportWindow", InstanceAny);
                }

                [UsedImplicitly]
                private static bool Prefix(object? __instance)
                {
                    return !PackageImportWindow.TryCloseForWizard(__instance);
                }
            }
        }
    }
}
