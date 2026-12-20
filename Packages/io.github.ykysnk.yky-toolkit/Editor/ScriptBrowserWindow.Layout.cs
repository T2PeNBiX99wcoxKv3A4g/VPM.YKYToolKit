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
            // Make sure the localization assets are loaded before the C#-built labels ask for their strings.
            rootVisualElement.UILocalize(false);

            var root = new VisualElement();
            root.AddToClassList("root");
            root.style.flexDirection = FlexDirection.Column;
            root.style.minHeight = 0f;
            var theme = AssetDatabase.LoadAssetAtPath<StyleSheet>(ThemePath);
            if (theme != null) root.styleSheets.Add(theme);
            YkyTheme.Apply(root);
            rootVisualElement.Add(root);

            root.Add(CreateHeader());
            root.Add(CreateScopeRow());
            root.Add(CreateSearchRow());
            root.Add(CreateMainArea());
            root.Add(CreateProgressRow());

            _statusLabel = new Label(string.Empty);
            _statusLabel.AddToClassList("yky-hint");
            _statusLabel.style.flexShrink = 0f;
            _statusLabel.style.marginTop = 4f;
            root.Add(_statusLabel);

            Rescan();
        }

        private VisualElement CreateProgressRow()
        {
            var row = new VisualElement();
            row.style.flexDirection = FlexDirection.Row;
            row.style.alignItems = Align.Center;
            row.style.flexShrink = 0f;
            row.style.marginTop = 4f;

            _progressLabel = new Label(string.Empty);
            _progressLabel.style.fontSize = 10f;
            _progressLabel.style.color = new Color(0.62f, 0.68f, 0.78f, 1f);
            _progressLabel.style.whiteSpace = WhiteSpace.Normal;
            _progressLabel.style.flexGrow = 1f;
            _progressLabel.style.flexShrink = 1f;
            row.Add(_progressLabel);

            var track = new VisualElement();
            track.style.width = 160f;
            track.style.height = 10f;
            track.style.marginLeft = 8f;
            track.style.marginRight = 8f;
            track.style.backgroundColor = new Color(1f, 1f, 1f, 0.12f);
            _progressFill = new VisualElement();
            _progressFill.style.height = Length.Percent(100f);
            _progressFill.style.width = Length.Percent(0f);
            _progressFill.style.backgroundColor = new Color(0.35f, 0.62f, 1f, 0.9f);
            track.Add(_progressFill);
            row.Add(track);

            _cancelScanButton = new Button(() => _scanCancel?.Cancel())
            {
                text = ScriptBrowserText.L("label.cancel", "Cancel")
            };
            _cancelScanButton.style.minWidth = 72f;
            row.Add(_cancelScanButton);

            _progressRow = row;
            row.style.display = DisplayStyle.None;
            return row;
        }

        private VisualElement CreateHeader()
        {
            var header = new VisualElement();
            header.style.flexDirection = FlexDirection.Column;
            header.style.flexShrink = 0f;
            header.style.marginBottom = 4f;

            var top = new VisualElement();
            top.style.flexDirection = FlexDirection.Row;
            top.style.alignItems = Align.Center;
            top.style.flexShrink = 0f;

            var spacer = new VisualElement();
            spacer.AddToClassList("yky-spacer");
            top.Add(spacer);

            var refreshButton = new Button(Rescan)
            {
                text = ScriptBrowserText.L("label.script_browser.action.refresh", "Rescan")
            };
            _refreshButton = refreshButton;
            refreshButton.AddToClassList("yky-button--primary");
            refreshButton.tooltip = ScriptBrowserText.L("label.script_browser.action.refresh_tooltip",
                "Rescan all .cs scripts under Assets/ and Packages/");
            refreshButton.style.minWidth = 84f;
            top.Add(refreshButton);
            header.Add(top);

            _countsLabel = new Label(string.Empty);
            _countsLabel.style.fontSize = 11f;
            _countsLabel.style.color = new Color(0.62f, 0.68f, 0.78f, 1f);
            _countsLabel.style.whiteSpace = WhiteSpace.Normal;
            _countsLabel.style.flexShrink = 0f;
            _countsLabel.style.marginTop = 2f;
            _countsLabel.style.marginLeft = 2f;
            _countsLabel.style.marginBottom = 2f;
            header.Add(_countsLabel);
            return header;
        }

        private VisualElement CreateScopeRow()
        {
            var row = new VisualElement();
            row.style.flexDirection = FlexDirection.Row;
            row.style.alignItems = Align.Center;
            row.style.flexShrink = 0f;
            row.style.marginBottom = 4f;

            var scopeLabel = new Label(ScriptBrowserText.L("label.script_browser.scope.label", "Scope"));
            scopeLabel.style.fontSize = 10f;
            scopeLabel.style.unityFontStyleAndWeight = FontStyle.Bold;
            scopeLabel.style.color = new Color(0.62f, 0.68f, 0.78f, 1f);
            scopeLabel.style.marginRight = 6f;
            scopeLabel.style.flexShrink = 0f;
            row.Add(scopeLabel);

            _scopeChoices.Clear();
            _scopeChoices.Add(ScriptBrowserText.L("label.script_browser.source.assets", "Assets"));
            _scopeChoices.Add(ScriptBrowserText.L("label.script_browser.source.packages", "Packages"));
            _scopeChoices.Add(ScriptBrowserText.L("label.script_browser.scope.both", "Both"));

            _scopePopup = new PopupField<string>(string.Empty, _scopeChoices,
                Mathf.Clamp(_scopeIndex, 0, _scopeChoices.Count - 1));
            _scopePopup.style.marginTop = 0f;
            _scopePopup.style.marginBottom = 0f;
            _scopePopup.style.marginLeft = 0f;
            _scopePopup.style.marginRight = 8f;
            _scopePopup.style.paddingTop = 0f;
            _scopePopup.style.borderTopWidth = 0f;
            _scopePopup.style.width = 170f;
            _scopePopup.style.flexGrow = 0f;
            _scopePopup.style.flexShrink = 0f;
            _scopePopup.RegisterValueChangedCallback(evt => OnScopeChanged(evt.newValue));
            row.Add(_scopePopup);

            var hint = new Label(ScriptBrowserText.L("label.script_browser.scope.hint",
                "Assets and Packages are listed separately. Choose a scope to filter the folder tree and script list."));
            hint.AddToClassList("yky-hint");
            hint.style.marginTop = 0f;
            hint.style.marginBottom = 0f;
            hint.style.flexGrow = 1f;
            hint.style.flexShrink = 1f;
            hint.style.minWidth = 0f;
            row.Add(hint);
            return row;
        }

        private VisualElement CreateSearchRow()
        {
            var row = new VisualElement();
            row.style.flexDirection = FlexDirection.Row;
            row.style.alignItems = Align.Center;
            row.style.flexShrink = 0f;
            row.style.marginBottom = 6f;

            _searchField = new ToolbarSearchField();
            _searchField.style.flexGrow = 1f;
            _searchField.style.flexShrink = 1f;
            _searchField.style.marginRight = 6f;
            _searchField.SetupSearchField(OnSearchChanged);
            _searchField.tooltip = ScriptBrowserText.L("label.script_browser.search.tooltip",
                "Search file name, path, namespace, type, base type, attribute, menu item, summary, method and source code in Assets and Packages");
            if (_searchField.Q<Button>("unity-cancel") is { } cancelButton)
                cancelButton.tooltip = ScriptBrowserText.L("label.script_browser.search.clear_tooltip", "Clear search text");
            row.Add(_searchField);

            _clearSearchButton = new Button(ClearSearch)
            {
                text = ScriptBrowserText.L("label.script_browser.action.clear_search", "Clear")
            };
            _clearSearchButton.tooltip = ScriptBrowserText.L("label.script_browser.action.clear_search_tooltip",
                "Clear the search query");
            _clearSearchButton.style.minWidth = 58f;
            row.Add(_clearSearchButton);

            _resultCountLabel = new Label(string.Empty);
            _resultCountLabel.style.fontSize = 10f;
            _resultCountLabel.style.marginLeft = 8f;
            _resultCountLabel.style.minWidth = 220f;
            _resultCountLabel.style.flexShrink = 1f;
            _resultCountLabel.style.whiteSpace = WhiteSpace.Normal;
            _resultCountLabel.style.unityTextAlign = TextAnchor.MiddleRight;
            _resultCountLabel.style.color = new Color(0.58f, 0.62f, 0.70f, 1f);
            row.Add(_resultCountLabel);
            return row;
        }

        private VisualElement CreateMainArea()
        {
            var columns = new VisualElement();
            columns.AddToClassList("yky-columns");
            columns.style.flexGrow = 1f;
            columns.style.flexShrink = 1f;
            columns.style.flexBasis = 0f;
            columns.style.minHeight = 0f;

            var left = new VisualElement();
            left.style.width = 270f;
            left.style.minWidth = 210f;
            left.style.maxWidth = 340f;
            left.style.flexShrink = 0f;
            left.style.marginRight = 8f;
            left.style.flexDirection = FlexDirection.Column;
            left.style.minHeight = 0f;

            var folderSection = new Label(ScriptBrowserText.L("label.script_browser.folder.section", "Folders"));
            folderSection.AddToClassList("yky-section");
            folderSection.style.marginTop = 0f;
            left.Add(folderSection);

            _folderList = new ListView
            {
                itemsSource = _visibleFolderRows,
                fixedItemHeight = 24f,
                virtualizationMethod = CollectionVirtualizationMethod.FixedHeight,
                showAlternatingRowBackgrounds = AlternatingRowBackground.None,
                makeItem = CreateFolderRow,
                bindItem = BindFolderRow
            };
            _folderList.AddToClassList("yky-list");
            _folderList.style.flexGrow = 1f;
            _folderList.style.minHeight = 0f;
            _folderList.style.marginTop = 0f;
            _folderList.style.marginBottom = 0f;
            _folderList.selectionChanged += _ => OnFolderSelectionChanged();
            left.Add(_folderList);
            columns.Add(left);

            var right = new VisualElement();
            right.style.flexGrow = 1f;
            right.style.flexShrink = 1f;
            right.style.minWidth = 0f;
            right.style.minHeight = 0f;
            right.style.flexDirection = FlexDirection.Column;

            var scriptsSection = new Label(ScriptBrowserText.L("label.script_browser.scripts.section", "Scripts"));
            scriptsSection.AddToClassList("yky-section");
            scriptsSection.style.marginTop = 0f;
            right.Add(scriptsSection);

            var listWrap = new VisualElement();
            listWrap.style.flexDirection = FlexDirection.Column;
            listWrap.style.flexGrow = 1.25f;
            listWrap.style.flexShrink = 1f;
            listWrap.style.flexBasis = 0f;
            listWrap.style.minHeight = 130f;

            _scriptList = new ListView
            {
                itemsSource = _visibleEntries,
                fixedItemHeight = 48f,
                virtualizationMethod = CollectionVirtualizationMethod.FixedHeight,
                showAlternatingRowBackgrounds = AlternatingRowBackground.None,
                makeItem = CreateScriptRow,
                bindItem = BindScriptRow
            };
            _scriptList.AddToClassList("yky-list");
            _scriptList.style.flexGrow = 1f;
            _scriptList.style.minHeight = 0f;
            _scriptList.style.marginTop = 0f;
            _scriptList.selectionChanged += _ => OnScriptSelectionChanged();
            listWrap.Add(_scriptList);

            _emptyListLabel = new Label(ScriptBrowserText.L("label.script_browser.empty.initial",
                "No scripts scanned yet. Click Rescan to scan Assets/ and Packages/."));
            _emptyListLabel.AddToClassList("yky-list-empty");
            _emptyListLabel.style.whiteSpace = WhiteSpace.Normal;
            listWrap.Add(_emptyListLabel);
            right.Add(listWrap);

            var detailCard = new VisualElement();
            detailCard.AddToClassList("yky-card");
            detailCard.style.flexGrow = 0.95f;
            detailCard.style.flexShrink = 1f;
            detailCard.style.flexBasis = 0f;
            detailCard.style.minHeight = 160f;
            detailCard.style.marginTop = 6f;
            detailCard.style.marginBottom = 0f;
            detailCard.style.flexDirection = FlexDirection.Column;

            var detailHeader = new VisualElement();
            detailHeader.style.flexDirection = FlexDirection.Row;
            detailHeader.style.alignItems = Align.Center;
            detailHeader.style.marginBottom = 4f;
            detailHeader.style.flexShrink = 0f;

            var detailSection = new Label(ScriptBrowserText.L("label.script_browser.details.section", "Details"));
            detailSection.AddToClassList("yky-section");
            detailSection.style.marginTop = 0f;
            detailSection.style.marginBottom = 0f;
            detailSection.style.paddingBottom = 0f;
            detailSection.style.borderBottomWidth = 0f;
            detailSection.style.fontSize = 12f;
            detailHeader.Add(detailSection);

            var spacer = new VisualElement();
            spacer.AddToClassList("yky-spacer");
            detailHeader.Add(spacer);

            _pingButton = CreateSmallButton(ScriptBrowserText.L("label.script_browser.action.ping", "Ping"),
                ScriptBrowserText.L("label.script_browser.action.ping_tooltip",
                    "Select and reveal this script in the Project window"), PingSelected);
            _openButton = CreateSmallButton(ScriptBrowserText.L("label.script_browser.action.open", "Open"),
                ScriptBrowserText.L("label.script_browser.action.open_tooltip",
                    "Open this script in the script editor"), OpenSelected);
            _copyPathButton = CreateSmallButton(ScriptBrowserText.L("label.script_browser.action.copy_path", "Copy Path"),
                ScriptBrowserText.L("label.script_browser.action.copy_path_tooltip",
                    "Copy the asset path to the clipboard"), CopyPath);
            _copySummaryButton = CreateSmallButton(
                ScriptBrowserText.L("label.script_browser.action.copy_summary", "Copy Summary"),
                ScriptBrowserText.L("label.script_browser.action.copy_summary_tooltip",
                    "Copy the generated summary to the clipboard"), CopySummary);

            detailHeader.Add(_pingButton);
            detailHeader.Add(_openButton);
            detailHeader.Add(_copyPathButton);
            detailHeader.Add(_copySummaryButton);
            detailCard.Add(detailHeader);

            _detailScroll = new ScrollView();
            _detailScroll.AddToClassList("yky-scroll");
            _detailScroll.style.flexGrow = 1f;
            _detailScroll.style.minHeight = 0f;
            _detailScroll.style.marginTop = 2f;
            _detailContent = new VisualElement();
            _detailContent.style.flexDirection = FlexDirection.Column;
            _detailContent.style.paddingRight = 6f;
            _detailScroll.Add(_detailContent);
            detailCard.Add(_detailScroll);

            _detailEmptyLabel = new Label(ScriptBrowserText.L("label.script_browser.detail.placeholder",
                "Select a script to view its details."));
            _detailEmptyLabel.AddToClassList("yky-list-empty");
            _detailEmptyLabel.style.whiteSpace = WhiteSpace.Normal;
            detailCard.Add(_detailEmptyLabel);

            right.Add(detailCard);
            columns.Add(right);

            UpdateDetail(null);
            return columns;
        }

        private static Button CreateSmallButton(string text, string tooltip, Action onClick)
        {
            var button = new Button(onClick) { text = text };
            button.AddToClassList("yky-button--small");
            button.tooltip = tooltip;
            button.style.marginLeft = 4f;
            return button;
        }

    }
}
