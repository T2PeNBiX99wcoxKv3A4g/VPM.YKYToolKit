using System;
using System.Reflection;
using HarmonyLib;
using io.github.ykysnk.utils;
using io.github.ykysnk.utils.Editor.Patches;

namespace io.github.ykysnk.ykyToolkit.Editor.Patches
{
    /// <summary>
    ///     The one patch loader for the toolkit assembly. It runs every <see cref="Patch{T}" /> group of the toolkit;
    ///     each group owns its own <see cref="PatchMethod{T}" /> patches.
    /// </summary>
    internal sealed class ToolkitPatchLoader : PatchLoader<ToolkitPatchLoader>
    {
        private static ToolkitPatchLoader? _loader;
        private static Harmony? _harmony;
        private static bool _packageImportPatched;

        public override string QualifiedName => "io.github.ykysnk.yky-toolkit";
        public override string DisplayName => "YKY Toolkit";

        public override void Load(Harmony harmony)
        {
            _loader = this;
            _harmony = harmony;
            Run(FolderIconPatches.Instance);
            Run(AnimationWindowParameterPatches.Instance);
            Run(ComponentIconPatches.Instance);
            Run(ContainerWindowPatches.Instance);
            _packageImportPatched = false;
            if (PackageImportPatches.UseUiToolkitWindow)
            {
                ApplyPackageImportPatch();
                _packageImportPatched = true;
            }
        }

        internal static void SetPackageImportEnabled(bool enabled)
        {
            if (_loader == null || _harmony == null) return;
            if (enabled)
            {
                if (_packageImportPatched) return;
                _loader.ApplyPackageImportPatch();
                _packageImportPatched = true;
                return;
            }

            if (_packageImportPatched)
            {
                Unpatch(_harmony, PackageImportBridge.ShowImportWindowMethod);
                Unpatch(_harmony, PackageImportBridge.CloseImportWindowMethod);
                _packageImportPatched = false;
            }
            PackageImportWindow.CloseForDisable();
        }

        private void ApplyPackageImportPatch() => Run(PackageImportPatches.Instance);

        private static void Unpatch(Harmony harmony, MethodInfo? method)
        {
            if (method == null) return;
            try
            {
                harmony.Unpatch(method, HarmonyPatchType.All, harmony.Id);
            }
            catch (Exception exception)
            {
                Utils.LogWarning(nameof(ToolkitPatchLoader),
                    $"Failed to remove a package import patch: {exception.Message}");
            }
        }
    }
}
