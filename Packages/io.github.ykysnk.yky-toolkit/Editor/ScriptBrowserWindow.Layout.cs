using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using io.github.ykysnk.Localization.Editor;
using io.github.ykysnk.utils;
using UnityEditor;
using UnityEditor.UIElements;
using UnityEngine;
using UnityEngine.UIElements;
using Object = UnityEngine.Object;

namespace io.github.ykysnk.ykyToolkit.Editor
{
    internal sealed partial class ScriptBrowserWindow : EditorWindow
    {
        private void CreateGUI()
        {
            rootVisualElement.Clear();
            titleContent = ToolkitIcons.Content(ScriptBrowserText.L(TitleKey, TitleFallback), "script-browser");

            var tree = uxml!.CloneTree();
            tree.UILocalize(false);
            YkyTheme.Apply(tree);
            rootVisualElement.Add(tree);
            tree.style.flexGrow = 1f;

            _countsLabel = tree.Q<Label>("counts");
            _refreshButton = tree.Q<Button>("refresh");
            _refreshButton.clicked += Rescan;
            _scanningBanner = tree.Q<VisualElement>("scanningBanner");
            var scanningBannerLabel = tree.Q<Label>("scanningBannerLabel");
            if (scanningBannerLabel != null)
                scanningBannerLabel.text = ScriptBrowserText.L("label.script_browser.status.scanning_banner",
                    "Scanning in progress — see the Unity progress bar in the bottom-right corner.");

            var scopePopupHost = tree.Q<VisualElement>("scopePopupHost");
            _scopeChoices.Clear();
            _scopeChoices.Add(ScriptBrowserText.L("label.script_browser.source.assets", "Assets"));
            _scopeChoices.Add(ScriptBrowserText.L("label.script_browser.source.packages", "Packages"));
            _scopeChoices.Add(ScriptBrowserText.L("label.script_browser.scope.both", "Both"));
            _scopePopup = new PopupField<string>(string.Empty, _scopeChoices,
                Mathf.Clamp(_scopeIndex, 0, _scopeChoices.Count - 1));
            _scopePopup.AddToClassList("script-browser__scope-popup");
            _scopePopup.RegisterValueChangedCallback(evt => OnScopeChanged(evt.newValue));
            scopePopupHost.Add(_scopePopup);

            _searchField = tree.Q<ToolbarSearchField>("searchField");
            _searchField.SetupSearchField(OnSearchChanged);
            _searchField.tooltip = ScriptBrowserText.L("label.script_browser.search.tooltip",
                "Search file name, path, namespace, type, base type, attribute, menu item, summary, method and source code in Assets and Packages");
            if (_searchField.Q<Button>("unity-cancel") is { } cancelButton)
                cancelButton.tooltip = ScriptBrowserText.L("label.script_browser.search.clear_tooltip", "Clear search text");

            _clearSearchButton = tree.Q<Button>("clearSearch");
            _clearSearchButton.clicked += ClearSearch;
            _resultCountLabel = tree.Q<Label>("resultCount");

            _folderList = tree.Q<ListView>("folderList");
            _folderList.fixedItemHeight = 24f;
            _folderList.virtualizationMethod = CollectionVirtualizationMethod.FixedHeight;
            _folderList.showAlternatingRowBackgrounds = AlternatingRowBackground.None;
            _folderList.makeItem = CreateFolderRow;
            _folderList.bindItem = BindFolderRow;
            _folderList.selectionChanged += _ => OnFolderSelectionChanged();
            _folderList.itemsSource = _visibleFolderRows;

            _scriptList = tree.Q<ListView>("scriptList");
            _scriptList.fixedItemHeight = 48f;
            _scriptList.virtualizationMethod = CollectionVirtualizationMethod.FixedHeight;
            _scriptList.showAlternatingRowBackgrounds = AlternatingRowBackground.None;
            _scriptList.makeItem = CreateScriptRow;
            _scriptList.bindItem = BindScriptRow;
            _scriptList.selectionChanged += _ => OnScriptSelectionChanged();
            _scriptList.itemsSource = _visibleEntries;

            _emptyListLabel = tree.Q<Label>("emptyListLabel");

            _pingButton = tree.Q<Button>("ping");
            _openButton = tree.Q<Button>("open");
            _copyPathButton = tree.Q<Button>("copyPath");
            _copySummaryButton = tree.Q<Button>("copySummary");
            _pingButton.clicked += PingSelected;
            _openButton.clicked += OpenSelected;
            _copyPathButton.clicked += CopyPath;
            _copySummaryButton.clicked += CopySummary;

            _detailScroll = tree.Q<ScrollView>("detailScroll");
            _detailContent = tree.Q<VisualElement>("detailContent");
            _detailEmptyLabel = tree.Q<Label>("detailEmptyLabel");

            _statusLabel = tree.Q<Label>("status");

            UpdateDetail(null);
            Rescan();
        }

    }
}
