using System.IO;
using io.github.ykysnk.Localization.Editor;
using UnityEditor;
using UnityEditor.UIElements;
using UnityEngine;
using UnityEngine.UIElements;

namespace io.github.ykysnk.ykyToolkit.Editor
{
    /// <summary>Inspector UI for a <c>FolderIcon.asset</c> container inside a folder.</summary>
    [CustomEditor(typeof(FolderIconData))]
    internal sealed class FolderIconDataEditor : UnityEditor.Editor
    {
        private const string UxmlPath =
            "Packages/io.github.ykysnk.yky-toolkit/Editor/FolderIconDataInspector.uxml";

        private FolderIconData Data => (FolderIconData)target;
        private ObjectField? _iconField;
        private Image? _preview;
        private Label? _status;
        private Label? _folderPathLabel;
        private string _folderPath = "";

        public override VisualElement CreateInspectorGUI()
        {
            var root = new VisualElement();
            var uxml = AssetDatabase.LoadAssetAtPath<VisualTreeAsset>(UxmlPath);
            if (uxml == null)
            {
                root.Add(new Label(UxmlPath));
                return root;
            }

            var tree = uxml.CloneTree();
            tree.style.flexGrow = 1;
            tree.UILocalize(false);
            YkyTheme.Apply(tree);
            root.Add(tree);

            _iconField = tree.Q<ObjectField>("icon");
            _preview = tree.Q<Image>("preview");
            _status = tree.Q<Label>("status");
            _folderPathLabel = tree.Q<Label>("folderPath");

            _preview!.scaleMode = ScaleMode.ScaleToFit;
            _iconField!.objectType = typeof(Texture2D);
            _iconField.allowSceneObjects = false;
            _iconField.RegisterValueChangedCallback(evt =>
            {
                var texture = evt.newValue as Texture2D;
                if (texture == null)
                {
                    SyncFields();
                    return;
                }

                if (!FolderIconStore.SetIcon(ResolveFolderPath(), texture))
                {
                    ShowError("label.folder_icon.assign_failed".S());
                    SyncFields();
                    return;
                }

                serializedObject.Update();
                SyncFields();
            });

            tree.Q<Button>("importExternal").clicked += ImportExternalImage;
            tree.Q<Button>("clear").clicked += ClearIcon;
            tree.Q<Button>("openWindow").clicked += OpenFolderIconWindow;

            SyncFields();
            return root;
        }

        private string ResolveFolderPath()
        {
            var assetPath = AssetDatabase.GetAssetPath(target);
            _folderPath = string.IsNullOrEmpty(assetPath)
                ? ""
                : Path.GetDirectoryName(assetPath)?.Replace('\\', '/') ?? "";
            return _folderPath;
        }

        private void SyncFields()
        {
            var folderPath = ResolveFolderPath();
            if (_folderPathLabel != null)
                _folderPathLabel.text = folderPath;

            var icon = Data.icon;
            if (icon == null && !string.IsNullOrEmpty(folderPath))
                icon = FolderIconStore.GetIcon(AssetDatabase.AssetPathToGUID(folderPath));

            if (_preview != null) _preview.image = icon;
            _iconField?.SetValueWithoutNotify(icon);
            if (_status != null)
                _status.text = icon != null ? "label.folder_icon.assigned".S() : "label.folder_icon.none".S();
        }

        private void ImportExternalImage()
        {
            var folderPath = ResolveFolderPath();
            if (string.IsNullOrEmpty(folderPath))
            {
                ShowError("label.folder_icon.import_failed".S());
                return;
            }

            var sourcePath = EditorUtility.OpenFilePanel("label.folder_icon.import_external".S(), "",
                "png,jpg,jpeg,tga,bmp,psd");
            if (string.IsNullOrEmpty(sourcePath)) return;

            var imported = FolderIconStore.ImportExternalIcon(folderPath, sourcePath);
            if (imported == null || !FolderIconStore.SetIcon(folderPath, imported))
            {
                ShowError("label.folder_icon.import_failed".S());
                SyncFields();
                return;
            }

            serializedObject.Update();
            SyncFields();
        }

        private void ClearIcon()
        {
            var folderPath = ResolveFolderPath();
            if (string.IsNullOrEmpty(folderPath)) return;
            FolderIconStore.ClearIcon(folderPath);
        }

        private void OpenFolderIconWindow()
        {
            var folderPath = ResolveFolderPath();
            var folder = string.IsNullOrEmpty(folderPath)
                ? null
                : AssetDatabase.LoadAssetAtPath<DefaultAsset>(folderPath);
            FolderIconWindow.Open(folder);
        }

        private static void ShowError(string message) =>
            EditorUtility.DisplayDialog("YKY Toolkit", message, "OK");
    }
}
