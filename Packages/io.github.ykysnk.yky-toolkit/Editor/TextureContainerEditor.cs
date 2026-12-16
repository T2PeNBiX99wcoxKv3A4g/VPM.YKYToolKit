using io.github.ykysnk.Localization.Editor;
using UnityEditor;
using UnityEngine;

namespace io.github.ykysnk.ykyToolkit.Editor
{
    [CustomEditor(typeof(TextureContainer))]
    internal sealed class TextureContainerEditor : UnityEditor.Editor
    {
        public override void OnInspectorGUI()
        {
            if (GUILayout.Button("label.texture_container.open".S()))
                TextureContainerWindow.Open((TextureContainer)target);
            EditorGUILayout.Space();
            DrawDefaultInspector();
        }
    }
}
