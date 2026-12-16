using System;
using System.IO;
using System.Linq;
using io.github.ykysnk.Localization.Editor;
using io.github.ykysnk.utils;
using UnityEditor;
using UnityEditor.UIElements;
using UnityEngine;
using UnityEngine.UIElements;

namespace io.github.ykysnk.ykyToolkit.Editor
{
    /// <summary>Assigns a PNG/Texture2D icon to a project folder and previews the icon that currently resolves.</summary>
    internal sealed class FolderIconWindow : EditorWindow
    {
        private const string Title = "Folder Icon";
        private const string UxmlPath = "Packages/io.github.ykysnk.yky-toolkit/Editor/FolderIconWindow.uxml";

        [SerializeField] private string folderPath = "";
        [SerializeField] private DefaultAsset? folder;
        [SerializeField] private Texture2D? icon;

        private ObjectField? _folderField;
        private ObjectField? _iconField;
        private Image? _preview;
        private Label? _status;

        private void CreateGUI()
        {
            var uxml = AssetDatabase.LoadAssetAtPath<VisualTreeAsset>(UxmlPath);
            if (uxml == null)
            {
                rootVisualElement.Add(new Label(UxmlPath));
                return;
            }

            var tree = uxml.CloneTree();
            tree.style.flexGrow = 1;
            tree.UILocalize(false);
            YkyTheme.Apply(tree);
            rootVisualElement.Add(tree);

            _folderField = tree.Q<ObjectField>("folder");
            _iconField = tree.Q<ObjectField>("icon");
            _preview = tree.Q<Image>("preview");
            _status = tree.Q<Label>("status");
            _preview!.scaleMode = ScaleMode.ScaleToFit;

            _folderField!.objectType = typeof(DefaultAsset);
            _folderField.allowSceneObjects = false;
            _folderField.RegisterValueChangedCallback(evt =>
            {
                folder = evt.newValue as DefaultAsset;
                LoadFromFolder();
            });

            _iconField!.objectType = typeof(Texture2D);
            _iconField.allowSceneObjects = false;
            _iconField.RegisterValueChangedCallback(evt =>
            {
                icon = evt.newValue as Texture2D;
                UpdatePreview();
            });

            tree.Q<Button>("apply").clicked += Apply;
            tree.Q<Button>("clear").clicked += Clear;
            tree.Q<Button>("importExternal").clicked += ImportExternalImage;

            if (folder == null)
            {
                var selected = Selection.activeObject as DefaultAsset;
                if (selected != null && AssetDatabase.IsValidFolder(AssetDatabase.GetAssetPath(selected)))
                    folder = selected;
            }

            _folderField.SetValueWithoutNotify(folder);
            LoadFromFolder();
        }

        internal static void Open(DefaultAsset? targetFolder)
        {
            var window = GetWindow<FolderIconWindow>();
            window.titleContent = ToolkitIcons.Content(Title, "settings");
            window.minSize = new(460, 300);
            if (targetFolder != null)
                window.folder = targetFolder;
            window.Show();
            // GetWindow may run CreateGUI before the folder is assigned, so refresh the built controls explicitly.
            if (window._folderField != null)
            {
                window._folderField.SetValueWithoutNotify(window.folder);
                window.LoadFromFolder();
            }
        }

        private void LoadFromFolder()
        {
            folderPath = folder != null ? AssetDatabase.GetAssetPath(folder) : "";
            var guid = string.IsNullOrEmpty(folderPath) ? "" : AssetDatabase.AssetPathToGUID(folderPath);
            if (string.IsNullOrEmpty(guid))
            {
                icon = null;
                if (_iconField != null) _iconField.SetValueWithoutNotify(null);
                UpdatePreview();
                return;
            }

            var explicitGuid = FolderIconStore.GetExplicitIconGuid(guid);
            if (!string.IsNullOrEmpty(explicitGuid))
            {
                var explicitPath = AssetDatabase.GUIDToAssetPath(explicitGuid);
                icon = string.IsNullOrEmpty(explicitPath)
                    ? null
                    : AssetDatabase.LoadAssetAtPath<Texture2D>(explicitPath);
            }
            else
            {
                icon = FolderIconStore.GetIcon(guid);
            }

            if (_iconField != null) _iconField.SetValueWithoutNotify(icon);
            UpdatePreview();
        }

        private void UpdatePreview()
        {
            if (_preview != null) _preview.image = icon;
            if (_status == null) return;

            if (folder == null || string.IsNullOrEmpty(folderPath))
            {
                _status.text = "label.folder_icon.select_folder".S();
                return;
            }

            var guid = AssetDatabase.AssetPathToGUID(folderPath);
            if (FolderIconStore.GetExplicitIconGuid(guid) != null)
                _status.text = "label.folder_icon.assigned".S();
            else if (FolderIconStore.HasConventionIcon(guid))
                _status.text = "label.folder_icon.from_convention".S();
            else if (icon == null)
                _status.text = "label.folder_icon.none".S();
            else
                _status.text = "label.folder_icon.ready".S();
        }

        private void Apply()
        {
            if (folder == null || string.IsNullOrEmpty(folderPath))
            {
                ShowError("label.folder_icon.select_folder".S());
                return;
            }

            if (icon == null)
            {
                ShowError("label.folder_icon.select_texture".S());
                return;
            }

            if (!FolderIconStore.SetIcon(folderPath, icon))
            {
                ShowError("label.folder_icon.assign_failed".S());
                return;
            }

            LoadFromFolder();
            EditorGUIUtility.PingObject(folder);
        }

        private void ImportExternalImage()
        {
            if (folder == null || string.IsNullOrEmpty(folderPath))
            {
                ShowError("label.folder_icon.select_folder".S());
                return;
            }

            var sourcePath = EditorUtility.OpenFilePanel("label.folder_icon.import_external".S(), "",
                "png,jpg,jpeg,tga,bmp,psd");
            if (string.IsNullOrEmpty(sourcePath)) return;

            var imported = FolderIconStore.ImportExternalIcon(folderPath, sourcePath);
            if (imported == null)
            {
                ShowError("label.folder_icon.import_failed".S());
                return;
            }

            icon = imported;
            if (_iconField != null)
            {
                _iconField.SetValueWithoutNotify(icon);
                _preview!.image = icon;
            }

            Apply();
        }

        private void Clear()
        {
            if (folder == null || string.IsNullOrEmpty(folderPath)) return;
            FolderIconStore.ClearIcon(folderPath);
            LoadFromFolder();
        }

        private void ShowError(string message) =>
            EditorUtility.DisplayDialog("YKY Toolkit", message, "OK");

        [MenuItem("Assets/YKYToolkit/Edit Folder Icon...", false, Util.One3)]
        private static void OpenFromContext()
        {
            if (Selection.activeObject is DefaultAsset folder)
            {
                if (AssetDatabase.IsValidFolder(AssetDatabase.GetAssetPath(folder)))
                    Open(folder);
            }
            else
            {
                Open(null);
            }
        }

        [MenuItem("Assets/YKYToolkit/Edit Folder Icon...", true)]
        private static bool ValidateOpenFromContext() =>
            Selection.objects.Any(o => o is DefaultAsset && AssetDatabase.IsValidFolder(AssetDatabase.GetAssetPath(o)));

        [MenuItem("Tools/YKYToolkit/Folder Icon", false, Util.Three3)]
        private static void OpenFromTools()
        {
            var selected = Selection.activeObject as DefaultAsset;
            Open(selected != null && AssetDatabase.IsValidFolder(AssetDatabase.GetAssetPath(selected)) ? selected : null);
        }
    }
}