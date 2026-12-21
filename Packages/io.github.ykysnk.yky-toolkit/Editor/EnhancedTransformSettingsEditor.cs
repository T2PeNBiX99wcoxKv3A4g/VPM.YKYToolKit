using io.github.ykysnk.Localization.Editor;
using UnityEditor;
using UnityEngine;
using UnityEngine.UIElements;

namespace io.github.ykysnk.ykyToolkit.Editor
{
    /// <summary>
    ///     The component is a storage marker; its values are edited from the Transform inspector, so the component
    ///     inspector only explains where to change them.
    /// </summary>
    [CustomEditor(typeof(EnhancedTransformSettings))]
    public class EnhancedTransformSettingsEditor : UnityEditor.Editor
    {
        [SerializeField] private VisualTreeAsset? uxml;

        public override VisualElement CreateInspectorGUI()
        {
            var root = new VisualElement();
            if (uxml == null) return root;

            var tree = uxml.CloneTree();
            tree.UILocalize(false);
            YkyTheme.Apply(tree);
            root.Add(tree);
            return root;
        }
    }
}
