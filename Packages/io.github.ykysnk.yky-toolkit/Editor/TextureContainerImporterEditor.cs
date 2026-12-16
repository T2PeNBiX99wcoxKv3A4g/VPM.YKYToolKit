using io.github.ykysnk.Localization.Editor;
using UnityEditor;
using UnityEditor.AssetImporters;
using UnityEngine;

namespace io.github.ykysnk.ykyToolkit.Editor
{
    [CustomEditor(typeof(TextureContainerImporter))]
    internal sealed class TextureContainerImporterEditor : ScriptedImporterEditor
    {
        public override void OnInspectorGUI()
        {
            var importer = (TextureContainerImporter)target;
            var texture = TextureContainerFile.LoadTexture(importer.assetPath);
            if (GUILayout.Button("label.texture_container.open".S()))
                TextureContainerWindow.Open(texture);
            if (texture != null)
                EditorGUILayout.LabelField($"{texture.width} × {texture.height}", EditorStyles.miniLabel);

            ApplyRevertGUI();
        }
    }
}
