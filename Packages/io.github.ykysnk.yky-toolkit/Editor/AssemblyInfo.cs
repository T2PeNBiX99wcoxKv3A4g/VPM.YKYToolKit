using io.github.ykysnk.Localization.Editor;
#if YKYTOOLKIT_LILEDITORTOOLBOX
using io.github.ykysnk.utils.Editor.Patches;
using io.github.ykysnk.ykyToolkit.Editor.Patches;
#endif

// The editor UI of this package localizes through this id; the S()/G()/UILocalize() extensions resolve the helper
// from it, so the package needs no wrapper class of its own.
[assembly: LocalizationPackage("io.github.ykysnk.yky-toolkit")]

#if YKYTOOLKIT_LILEDITORTOOLBOX
// Shows the VRChat component icons lilEditorToolbox ships in the Inspector, so the feature is only registered when
// that package is installed.
[assembly: ExportsPatchLoader(typeof(LilEditorToolboxIconPatches))]
#endif