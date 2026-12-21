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
        public override string QualifiedName => "io.github.ykysnk.yky-toolkit";
        public override string DisplayName => "YKY Toolkit";

        public override void Load(Harmony harmony)
        {
            Run(FolderIconPatches.Instance);
            Run(AnimationWindowParameterPatches.Instance);
            Run(ComponentIconPatches.Instance);
            Run(PackageImportPatches.Instance);
        }
    }
}
