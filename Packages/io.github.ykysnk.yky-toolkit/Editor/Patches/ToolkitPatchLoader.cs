using HarmonyLib;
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

        public override string QualifiedName => "io.github.ykysnk.yky-toolkit";
        public override string DisplayName => "YKY Toolkit";

        public override void Load(Harmony harmony)
        {
            _loader = this;
            Run(FilterResultPatches.Instance);
            Run(AssetsTreeViewGuiPatches.Instance);
            Run(ProjectBrowserColumnOneTreeViewGuiPatches.Instance);
            Run(AnimationWindowPatches.Instance);
            Run(AssetPreviewPatches.Instance);
            Run(ContainerWindowPatches.Instance);
            Run(NewDeletePatches.Instance);
            Run(PackageImportWizardPatches.Instance);
        }

        internal static void SetPackageImportEnabled(bool enabled)
        {
            if (_loader == null) return;
            _loader.Sync(PackageImportWizardPatches.Instance);
            if (!enabled) PackageImportWindow.CloseForDisable();
        }
    }
}
