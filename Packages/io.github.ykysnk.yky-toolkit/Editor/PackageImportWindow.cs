#if UNITY_EDITOR
using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using io.github.ykysnk.Localization.Editor;
using io.github.ykysnk.utils;
using UnityEditor;
using UnityEngine;
using UnityEngine.UIElements;

namespace io.github.ykysnk.ykyToolkit.Editor
{
    /// <summary>
    ///     UI Toolkit replacement for Unity's built-in Import Unity Package window. The import wizard still owns the
    ///     package data and performs the actual import; this window only presents the items and calls the wizard's
    ///     next/previous/cancel actions.
    /// </summary>
    internal sealed class PackageImportWindow : EditorWindow
    {
        private const int StateDisabled = -1;
        private const int StateNone = 0;
        private const int StateAll = 1;
        private const int StateMixed = 2;
        private const float RowHeight = 22f;

        [SerializeField] private VisualTreeAsset? uxml;

        private static PackageImportWindow? _instance;

        private object? _wizard;
        private object? _items;
        private VisualElement? _tree;
        private Image? _packageIcon;
        private Label? _packageNameLabel;
        private Label? _stepSubtitleLabel;
        private Label? _stepLabel;
        private VisualElement? _importContent;
        private VisualElement? _nothingPanel;
        private ListView? _treeList;
        private Button? _allButton;
        private Button? _noneButton;
        private Button? _cancelButton;
        private Button? _backButton;
        private Button? _importButton;
        private Button? _okButton;
        private Texture2D? _loadedIcon;
        private string _loadedIconPath = string.Empty;
        private bool _built;

        private readonly PackageImportNode _root = new(null, string.Empty, string.Empty, null, -1);
        private readonly Dictionary<string, PackageImportNode> _folders = new(StringComparer.Ordinal);
        private readonly List<PackageImportNode> _visibleRows = new();

        private static Texture2D? _folderIcon;
        private static Texture2D? _fileIcon;

        internal static void ShowForWizard(object? wizard, object? items)
        {
            if (wizard == null || items == null) return;

            if (_instance != null)
            {
                _instance._wizard = wizard;
                _instance._items = items;
                _instance.RefreshFromWizard();
                _instance.Focus();
                return;
            }

            var window = CreateInstance<PackageImportWindow>();
            window._wizard = wizard;
            window._items = items;
            _instance = window;
            window.titleContent = EditorGUIUtility.TrTextContent("Import Unity Package");
            window.minSize = new Vector2(420f, 420f);
            window.maxSize = new Vector2(1200f, 900f);
            window.position = CenteredPosition(520f, 560f);
            window.ShowUtility();
        }

        internal static bool TryCloseForWizard(object? wizard)
        {
            var window = _instance;
            if (window == null) return false;

            _instance = null;
            try { window.Close(); }
            catch (Exception) { }
            PackageImportBridge.ClearWizardData(wizard);
            return true;
        }

        private static Rect CenteredPosition(float width, float height)
        {
            try
            {
                var main = EditorGUIUtility.GetMainWindowPosition();
                if (main.width > 0f && main.height > 0f)
                    return new Rect(main.x + (main.width - width) * 0.5f,
                        main.y + (main.height - height) * 0.5f, width, height);
            }
            catch (Exception)
            {
                // Fall back to a fixed position.
            }

            return new Rect(160f, 120f, width, height);
        }

        private void OnDisable()
        {
            if (_instance == this) _instance = null;
            _built = false;
            ReleaseIcon();
        }

        private void CreateGUI()
        {
            rootVisualElement.Clear();
            if (uxml == null)
            {
                rootVisualElement.Add(new Label("PackageImportWindow.uxml"));
                return;
            }

            var tree = uxml!.CloneTree();
            tree.style.flexGrow = 1f;
            tree.UILocalize(false);
            YkyTheme.Apply(tree);
            rootVisualElement.Add(tree);
            _tree = tree;

            _packageIcon = tree.Q<Image>("packageIcon");
            _packageNameLabel = tree.Q<Label>("packageName");
            _stepSubtitleLabel = tree.Q<Label>("stepSubtitle");
            _stepLabel = tree.Q<Label>("stepLabel");
            _importContent = tree.Q<VisualElement>("importContent");
            _nothingPanel = tree.Q<VisualElement>("nothingPanel");

            _treeList = tree.Q<ListView>("treeList");
            if (_treeList != null)
            {
                _treeList.fixedItemHeight = RowHeight;
                _treeList.virtualizationMethod = CollectionVirtualizationMethod.FixedHeight;
                _treeList.showAlternatingRowBackgrounds = AlternatingRowBackground.None;
                _treeList.selectionType = SelectionType.None;
                _treeList.makeItem = CreateRow;
                _treeList.bindItem = BindRow;
            }

            _allButton = tree.Q<Button>("allButton");
            if (_allButton != null) _allButton.clicked += () => SetAllEnabled(StateAll);
            _noneButton = tree.Q<Button>("noneButton");
            if (_noneButton != null) _noneButton.clicked += () => SetAllEnabled(StateNone);

            _cancelButton = tree.Q<Button>("cancelButton");
            if (_cancelButton != null) _cancelButton.clicked += () => PackageImportBridge.CancelImport(_wizard);
            _backButton = tree.Q<Button>("backButton");
            if (_backButton != null)
                _backButton.clicked += () => PackageImportBridge.DoPreviousStep(_wizard, _items);
            _importButton = tree.Q<Button>("importButton");
            if (_importButton != null)
                _importButton.clicked += () => PackageImportBridge.DoNextStep(_wizard, _items);
            _okButton = tree.Q<Button>("okButton");
            if (_okButton != null) _okButton.clicked += CloseWithoutImport;

            ApplyBuiltInTexts(tree);
            _built = true;
            RefreshFromWizard();
        }

        private static void ApplyBuiltInTexts(VisualElement tree)
        {
            SetText(tree, "allButton", "All");
            SetText(tree, "noneButton", "None");
            SetText(tree, "cancelButton", "Cancel");
            SetText(tree, "backButton", "Back");
            SetText(tree, "importButton", "Import");
            SetText(tree, "okButton", "OK");
            SetText(tree, "nothingTitle", "Nothing to import!");
            SetText(tree, "nothingMessage", "All assets from this package are already in your project.");
        }

        private static void SetText(VisualElement tree, string name, string text)
        {
            var element = tree.Q(name);
            if (element == null) return;
            var translated = EditorGUIUtility.TrTextContent(text).text;
            if (element is Button button) button.text = translated;
            else if (element is Label label) label.text = translated;
        }

        private bool IsMultiStep => PackageImportBridge.GetWizardBool(_wizard, "m_IsMultiStepWizard");

        private bool IsProjectSettingStep => PackageImportBridge.GetWizardBool(_wizard, "m_IsProjectSettingStep");

        private bool HasImportableItems()
        {
            if (_items is not IList items || items.Count == 0) return false;
            foreach (var item in items)
            {
                if (item == null) continue;
                if (PackageImportBridge.GetItemBool(item, "isFolder")) continue;
                if (PackageImportBridge.GetItemBool(item, "assetChanged")) return true;
            }

            return false;
        }

        private void RefreshFromWizard()
        {
            if (!_built || _tree == null) return;

            var packageName = PackageImportBridge.GetWizardString(_wizard, "m_PackageName");
            if (_packageNameLabel != null) _packageNameLabel.text = packageName;
            UpdateIcon(PackageImportBridge.GetWizardString(_wizard, "m_PackageIconPath"));

            var multi = IsMultiStep;
            var projectStep = IsProjectSettingStep;
            if (_stepSubtitleLabel != null)
            {
                _stepSubtitleLabel.text = multi
                    ? EditorGUIUtility.TrTextContent(projectStep ? "Import Settings Overrides" : "Import Content").text
                    : string.Empty;
                _stepSubtitleLabel.style.display = multi ? DisplayStyle.Flex : DisplayStyle.None;
            }
            if (_stepLabel != null)
            {
                _stepLabel.text = multi
                    ? EditorGUIUtility.TrTextContent(projectStep ? "Step 2 of 2" : "Step 1 of 2").text
                    : string.Empty;
                _stepLabel.style.display = multi ? DisplayStyle.Flex : DisplayStyle.None;
            }

            var importable = HasImportableItems();
            if (_importContent != null)
                _importContent.style.display = importable ? DisplayStyle.Flex : DisplayStyle.None;
            if (_nothingPanel != null)
                _nothingPanel.style.display = importable ? DisplayStyle.None : DisplayStyle.Flex;
            if (_cancelButton != null)
                _cancelButton.style.display = importable ? DisplayStyle.Flex : DisplayStyle.None;
            if (_okButton != null)
                _okButton.style.display = importable ? DisplayStyle.None : DisplayStyle.Flex;
            if (_allButton != null) _allButton.SetEnabled(importable);
            if (_noneButton != null) _noneButton.SetEnabled(importable);

            if (!importable)
            {
                if (_backButton != null) _backButton.style.display = DisplayStyle.None;
                if (_importButton != null) _importButton.style.display = DisplayStyle.None;
                if (_treeList != null) _treeList.itemsSource = null;
                _root.Children.Clear();
                _folders.Clear();
                _visibleRows.Clear();
                return;
            }

            if (_backButton != null)
                _backButton.style.display = multi && projectStep ? DisplayStyle.Flex : DisplayStyle.None;
            if (_importButton != null)
            {
                _importButton.style.display = DisplayStyle.Flex;
                _importButton.text = EditorGUIUtility.TrTextContent(multi && !projectStep ? "Next" : "Import").text;
            }

            BuildTree();
            RefreshTreeSource();
        }

        private void UpdateIcon(string iconPath)
        {
            if (_packageIcon == null) return;
            if (string.Equals(iconPath, _loadedIconPath, StringComparison.Ordinal) && _loadedIcon != null) return;

            ReleaseIcon();
            _loadedIconPath = iconPath ?? string.Empty;
            if (string.IsNullOrEmpty(iconPath) || !File.Exists(iconPath))
            {
                _packageIcon.style.display = DisplayStyle.None;
                return;
            }

            var texture = new Texture2D(2, 2, TextureFormat.RGBA32, false);
            try
            {
                if (texture.LoadImage(File.ReadAllBytes(iconPath)))
                {
                    _loadedIcon = texture;
                    _packageIcon.image = texture;
                    _packageIcon.scaleMode = ScaleMode.ScaleToFit;
                    _packageIcon.style.display = DisplayStyle.Flex;
                    return;
                }
            }
            catch (Exception)
            {
                // Fall back to hiding the icon.
            }

            DestroyImmediate(texture);
            _packageIcon.style.display = DisplayStyle.None;
        }

        private void ReleaseIcon()
        {
            if (_loadedIcon != null)
            {
                try { DestroyImmediate(_loadedIcon); }
                catch (Exception) { }
                _loadedIcon = null;
            }
            if (_packageIcon != null) _packageIcon.image = null;
        }

        private void CloseWithoutImport()
        {
            PackageImportBridge.ClearWizardData(_wizard);
            Close();
        }

        // ---------- tree model ----------

        private void BuildTree()
        {
            _root.Children.Clear();
            _folders.Clear();
            _root.State = StateAll;
            _root.Expanded = true;

            if (_items is not IEnumerable enumerable) return;
            foreach (var raw in enumerable)
            {
                if (raw == null) continue;
                var destination = PackageImportBridge.GetItemString(raw, "destinationAssetPath");
                if (PackageImportBridge.HasInvalidCharInFilePath(destination)) continue;

                var path = destination.Replace('\\', '/');
                var displayName = Path.GetFileName(path);
                if (string.IsNullOrEmpty(displayName)) displayName = path;
                var directory = Path.GetDirectoryName(path)?.Replace('\\', '/') ?? string.Empty;
                var parent = EnsureFolderPath(directory);
                var node = new PackageImportNode(raw, displayName, path, parent, parent.Depth + 1);
                parent.Children.Add(node);
                if (node.IsFolder) _folders[path] = node;
            }

            ComputeFolderStates();
        }

        private PackageImportNode EnsureFolderPath(string folderPath)
        {
            if (string.IsNullOrEmpty(folderPath)) return _root;

            var parts = folderPath.Split('/');
            var current = _root;
            var path = string.Empty;
            for (var i = 0; i < parts.Length; i++)
            {
                var part = parts[i];
                if (string.IsNullOrEmpty(part)) continue;
                path = path.Length == 0 ? part : path + "/" + part;
                if (i == 0 && path == "Assets") continue;
                if (_folders.TryGetValue(path, out var existing))
                {
                    current = existing;
                    continue;
                }

                var folder = new PackageImportNode(null, part, path, current, current.Depth + 1);
                current.Children.Add(folder);
                _folders[path] = folder;
                current = folder;
            }

            return current;
        }

        private void ComputeFolderStates()
        {
            foreach (var child in _root.Children) ComputeNodeState(child);
        }

        private static int ComputeNodeState(PackageImportNode node)
        {
            if (!node.IsFolder) return node.State;

            foreach (var child in node.Children) ComputeNodeState(child);
            var state = GetFolderState(node);
            if (!node.ProjectAsset)
            {
                node.State = state;
                if (node.Item != null) PackageImportBridge.SetItemEnabledStatus(node.Item, state);
            }

            return node.State;
        }

        private static int GetFolderState(PackageImportNode folder)
        {
            if (folder.Children.Count == 0) return StateNone;

            var state = StateDisabled;
            var hasConsidered = false;
            foreach (var child in folder.Children)
            {
                if (!ShouldConsiderForEnabledCheck(child)) continue;
                if (!hasConsidered)
                {
                    state = child.State;
                    hasConsidered = true;
                }
                else if (state != child.State)
                {
                    return StateMixed;
                }
            }

            return hasConsidered ? state : StateDisabled;
        }

        private static bool ShouldConsiderForEnabledCheck(PackageImportNode node)
        {
            if (node.Item == null) return true;
            if (node.State == StateDisabled) return false;
            if (node.ProjectAsset) return false;
            if (!node.IsFolder && !node.AssetChanged) return false;
            return true;
        }

        private void SetAllEnabled(int state)
        {
            foreach (var child in _root.Children) child.SetState(state, true);
            ComputeFolderStates();
            RefreshRowsOnly();
        }

        private void SetNodeState(PackageImportNode node, int state)
        {
            node.SetState(state, node.IsFolder);
            ComputeFolderStates();
            RefreshRowsOnly();
        }

        private void RefreshTreeSource()
        {
            BuildVisibleRows();
            if (_treeList == null) return;
            _treeList.itemsSource = new List<PackageImportNode>(_visibleRows);
            _treeList.Rebuild();
        }

        private void RefreshRowsOnly()
        {
            _treeList?.RefreshItems();
        }

        private void BuildVisibleRows()
        {
            _visibleRows.Clear();
            foreach (var child in _root.Children) AddVisible(child);
        }

        private void AddVisible(PackageImportNode node)
        {
            _visibleRows.Add(node);
            if (!node.IsFolder || !node.Expanded) return;
            foreach (var child in node.Children) AddVisible(child);
        }

        // ---------- rows ----------

        private static VisualElement CreateRow()
        {
            var row = new VisualElement();
            row.AddToClassList("yky-package-import__row");
            return row;
        }

        private void BindRow(VisualElement element, int index)
        {
            element.Clear();
            if (index < 0 || index >= _visibleRows.Count) return;
            var node = _visibleRows[index];

            element.style.paddingLeft = 4f + Math.Max(0, node.Depth) * 14f;
            element.tooltip = node.DestinationPath;

            if (node.IsFolder && node.Children.Count > 0)
            {
                var expanded = node.Expanded;
                var foldout = new Button(() =>
                {
                    node.Expanded = !node.Expanded;
                    RefreshTreeSource();
                })
                {
                    text = expanded ? "▾" : "▸"
                };
                foldout.AddToClassList("yky-package-import__foldout");
                element.Add(foldout);
            }
            else
            {
                var spacer = new VisualElement();
                spacer.AddToClassList("yky-package-import__foldout-spacer");
                element.Add(spacer);
            }

            if (node.IsTogglable)
            {
                var toggle = new Toggle
                {
                    value = node.State > StateNone,
                    showMixedValue = node.State == StateMixed
                };
                toggle.AddToClassList("yky-package-import__toggle");
                toggle.SetEnabled(!node.ProjectAsset && !(node.IsFolder && node.State == StateDisabled));
                toggle.RegisterValueChangedCallback(evt =>
                    SetNodeState(node, evt.newValue ? StateAll : StateNone));
                element.Add(toggle);
            }
            else
            {
                var spacer = new VisualElement();
                spacer.AddToClassList("yky-package-import__toggle-spacer");
                element.Add(spacer);
            }

            var icon = new Image
            {
                image = GetIconForNode(node),
                scaleMode = ScaleMode.ScaleToFit
            };
            icon.AddToClassList("yky-package-import__item-icon");
            element.Add(icon);

            var label = new Label(node.DisplayName);
            label.AddToClassList("yky-package-import__item-name");
            if (node.IsFolder) label.AddToClassList("yky-package-import__item-name--folder");
            if (node.State == StateDisabled) label.AddToClassList("yky-package-import__item-name--disabled");
            element.Add(label);

            AddNodeBadges(element, node);
        }

        private void AddNodeBadges(VisualElement row, PackageImportNode node)
        {
            if (node.Item == null || node.ProjectAsset) return;

            if (node.PathConflict)
            {
                AddBadge(row, "!", "Warning: File exists in project, but with different GUID. Will override existing asset which may be undesired.", "warning");
            }
            else if (!string.IsNullOrEmpty(node.ExistingAssetPath) &&
                     !string.Equals(node.ExistingAssetPath, node.DestinationPath, StringComparison.Ordinal))
            {
                AddBadge(row, "!",
                    "Warning: A file exists in this project with the same GUID. This Asset being imported will be assigned a new GUID. References to the asset being imported in other imported Assets will be replaced with a reference to: " + node.ExistingAssetPath,
                    "warning");
            }

            if (!node.Exists && !node.PathConflict)
            {
                AddBadge(row, "New", "This is a new asset.", "new");
            }
            else if ((node.Exists || node.PathConflict) && node.AssetChanged)
            {
                if (IsProjectSettingStep)
                    AddBadge(row, "Override", "This project setting will be overridden!", "override");
                else
                    AddBadge(row, "Changed", "This asset is new or has changed.", "changed");
            }
        }

        private static void AddBadge(VisualElement row, string text, string tooltip, string kind)
        {
            var badge = new Label(text)
            {
                tooltip = tooltip
            };
            badge.AddToClassList("yky-package-import__badge");
            badge.AddToClassList("yky-package-import__badge--" + kind);
            row.Add(badge);
        }

        private static Texture2D? GetIconForNode(PackageImportNode node)
        {
            if (node.IsFolder)
            {
                if (_folderIcon == null)
                    _folderIcon = EditorGUIUtility.IconContent("Folder Icon").image as Texture2D;
                return _folderIcon;
            }

            Texture2D? cached = null;
            try { cached = AssetDatabase.GetCachedIcon(node.DestinationPath) as Texture2D; }
            catch (Exception) { }
            if (cached != null) return cached;

            if (_fileIcon == null)
                _fileIcon = EditorGUIUtility.IconContent("DefaultAsset Icon").image as Texture2D;
            return _fileIcon;
        }

        private sealed class PackageImportNode
        {
            public readonly object? Item;
            public readonly string DisplayName;
            public readonly string DestinationPath;
            public readonly bool IsFolder;
            public readonly bool ProjectAsset;
            public readonly bool AssetChanged;
            public readonly bool Exists;
            public readonly bool PathConflict;
            public readonly string ExistingAssetPath;
            public readonly PackageImportNode? Parent;
            public readonly int Depth;
            public readonly List<PackageImportNode> Children = new();
            public bool Expanded = true;
            public int State;

            public PackageImportNode(object? item, string displayName, string destinationPath,
                PackageImportNode? parent, int depth)
            {
                Item = item;
                DisplayName = displayName;
                DestinationPath = destinationPath;
                Parent = parent;
                Depth = depth;
                IsFolder = item == null || PackageImportBridge.GetItemBool(item, "isFolder");
                ProjectAsset = item != null && PackageImportBridge.GetItemBool(item, "projectAsset");
                AssetChanged = item != null && PackageImportBridge.GetItemBool(item, "assetChanged");
                Exists = item == null || PackageImportBridge.GetItemBool(item, "exists");
                PathConflict = item != null && PackageImportBridge.GetItemBool(item, "pathConflict");
                ExistingAssetPath = item == null ? string.Empty : PackageImportBridge.GetItemString(item, "existingAssetPath");
                State = item == null ? StateAll : PackageImportBridge.GetItemInt(item, "enabledStatus");
            }

            public bool IsTogglable =>
                !ProjectAsset && (IsFolder || (Item != null && AssetChanged));

            public void SetState(int state, bool recursive)
            {
                if (!ProjectAsset)
                {
                    State = state;
                    if (Item != null) PackageImportBridge.SetItemEnabledStatus(Item, state);
                }

                if (!recursive || !IsFolder) return;
                foreach (var child in Children) child.SetState(state, true);
            }
        }
    }
}
#endif
