using System;
using System.Reflection;
using HarmonyLib;
using io.github.ykysnk.utils;
using io.github.ykysnk.utils.Editor.Patches;
using io.github.ykysnk.utils.NonUdon;
using JetBrains.Annotations;
using UnityEditor;

namespace io.github.ykysnk.ykyToolkit.Editor.Patches
{
    /// <summary>
    ///     Replaces Unity's IMGUI Import Unity Package dialog with <see cref="PackageImportWindow" /> (UI Toolkit).
    ///     The package wizard keeps owning the import data and actions; only the window creation and closing are
    ///     redirected, so the actual import, multi-step flow and cancellation still run through Unity's code.
    /// </summary>
    internal sealed class PackageImportWizardPatches : Patch<PackageImportWizardPatches>
    {
        private const string EnabledPreferenceKey = "YKYToolkit/PackageImportWindow";
        private const string TreeLinesPreferenceKey = "YKYToolkit/PackageImportWindow/TreeLines";

        internal static bool UseUiToolkitWindow
        {
            get => EditorPrefs.GetBool(EnabledPreferenceKey, true);
            set
            {
                if (EditorPrefs.GetBool(EnabledPreferenceKey, true) == value) return;
                EditorPrefs.SetBool(EnabledPreferenceKey, value);
                ToolkitPatchLoader.SetPackageImportEnabled(value);
            }
        }

        internal static bool PackageImportTreeLines
        {
            get => EditorPrefs.GetBool(TreeLinesPreferenceKey, true);
            set
            {
                if (EditorPrefs.GetBool(TreeLinesPreferenceKey, true) == value) return;
                EditorPrefs.SetBool(TreeLinesPreferenceKey, value);
                PackageImportWindow.RefreshTreeLinePreference();
            }
        }

        internal static void ResetSettings()
        {
            UseUiToolkitWindow = true;
            PackageImportTreeLines = true;
        }

        public override string QualifiedName => "io.github.ykysnk.yky-toolkit.import-package-window";
        public override string DisplayName => "YKY Toolkit / Import Unity Package window";

        public override bool Enabled => UseUiToolkitWindow && PackageImportBridge.IsSupported;

        protected override void Execute(Harmony harmony)
        {
            // The nested patch methods do the work.
        }

        [UsedImplicitly]
        private sealed class StartImport : PatchMethod<StartImport>
        {
            public override MethodInfo? TargetMethod { get; } =
                PackageImportBridge.WizardType == null
                    ? null
                    : ReflectionUtils.FindMethod(PackageImportBridge.WizardType, "StartImport");

            public override bool Enabled =>
                UseUiToolkitWindow && PackageImportBridge.IsSupported && TargetMethod != null;

            [UsedImplicitly]
            private static bool Prefix(object? __0, object? __1, object? __2)
            {
                if (__0 is not string || __1 == null) return true;
                try
                {
                    PackageImportWindow.PrepareIncomingPackage();
                }
                catch (Exception exception)
                {
                    Utils.LogWarning(nameof(StartImport),
                        $"Could not prepare an additional package import tab: {exception.Message}");
                }
                return true;
            }
        }

        [UsedImplicitly]
        private sealed class ShowImportWindow : PatchMethod<ShowImportWindow>
        {
            public override MethodInfo? TargetMethod { get; } = PackageImportBridge.ShowImportWindowMethod;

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
            public override MethodInfo? TargetMethod { get; } = PackageImportBridge.CloseImportWindowMethod;

            [UsedImplicitly]
            private static bool Prefix(object? __instance)
            {
                return !PackageImportWindow.TryCloseForWizard(__instance);
            }
        }
    }
}
