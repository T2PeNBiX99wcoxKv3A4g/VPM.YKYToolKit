using io.github.ykysnk.Localization.Editor;
#if YKYTOOLKIT_LILEDITORTOOLBOX
using io.github.ykysnk.utils.Editor.Patches;
#endif
using io.github.ykysnk.ykyToolkit.Editor.Patches;

// The editor UI of this package localizes through this id; the S()/G()/UILocalize() extensions resolve the helper
// from it, so the package needs no wrapper class of its own.
[assembly: LocalizationPackage("io.github.ykysnk.yky-toolkit")]

// Folder icons and the Animation window entry are part of the toolkit itself.
[assembly: ExportsPatchLoader(typeof(FolderIconPatches))]
[assembly: ExportsPatchLoader(typeof(AnimationWindowParameterPatches))]

#if YKYTOOLKIT_LILEDITORTOOLBOX
// The icons feature belongs to lilEditorToolbox and is only registered when that package is installed.
[assembly: ExportsPatchLoader(typeof(LilEditorToolboxIconPatches))]
#endif