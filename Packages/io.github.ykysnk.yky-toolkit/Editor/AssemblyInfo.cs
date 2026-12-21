using io.github.ykysnk.Localization.Editor;
using io.github.ykysnk.utils.Editor.Patches;
using io.github.ykysnk.ykyToolkit.Editor.Patches;

// The editor UI of this package localizes through this id; the S()/G()/UILocalize() extensions resolve the helper
// from it, so the package needs no wrapper class of its own.
[assembly: LocalizationPackage("io.github.ykysnk.yky-toolkit")]

// Folder icons, the Animation window entry and component icon replacements are part of the toolkit itself.
[assembly: ExportsPatchLoader(typeof(FolderIconPatches))]
[assembly: ExportsPatchLoader(typeof(AnimationWindowParameterPatches))]
[assembly: ExportsPatchLoader(typeof(ComponentIconPatches))]
[assembly: ExportsPatchLoader(typeof(PackageImportPatches))]
