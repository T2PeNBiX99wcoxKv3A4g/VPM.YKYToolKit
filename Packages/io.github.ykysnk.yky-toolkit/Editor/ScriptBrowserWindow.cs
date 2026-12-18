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
    /// <summary>
    ///     Editor window that lists C# scripts under <c>Assets/</c> and <c>Packages/</c>, keeps both roots separated in
    ///     the folder tree and counts, and shows a generated description of what each script appears to do. Parsed entries
    ///     are cached between searches; files are only read again on Rescan.
    /// </summary>
    internal sealed class ScriptBrowserWindow : EditorWindow
    {
        private const string ThemePath = "Packages/io.github.ykysnk.yky-toolkit/Editor/YkyToolkitTheme.uss";
        private const string TitleKey = "label.script_browser.window.title";
        private const string TitleFallback = "Script Browser";

        private readonly List<ScriptBrowserEntry> _allEntries = new();
        private readonly List<ScriptBrowserEntry> _visibleEntries = new();
        private readonly List<ScriptBrowserFolderNode> _folderRows = new();
        private readonly List<ScriptBrowserFolderNode> _visibleFolderRows = new();
        private readonly List<string> _searchTokens = new();
        private readonly List<string> _scopeChoices = new();

        private ScriptBrowserScanResult? _result;
        private ScriptBrowserFolderNode? _combinedFolderNode;
        private bool _hasScanned;
        private string _selectedFolderPath = string.Empty;
        private string _query = string.Empty;
        private string _selectedAssetPath = string.Empty;
        private ScriptBrowserEntry? _selectedEntry;
        private bool _suppressSelection;
        private int _scopeIndex = 2;

        private ToolbarSearchField? _searchField;
        private Button? _clearSearchButton;
        private PopupField<string>? _scopePopup;
        private Label? _countsLabel;
        private Label? _resultCountLabel;
        private Label? _statusLabel;
        private Label? _emptyListLabel;
        private ListView? _folderList;
        private ListView? _scriptList;
        private ScrollView? _detailScroll;
        private VisualElement? _detailContent;
        private Label? _detailEmptyLabel;
        private Button? _pingButton;
        private Button? _openButton;
        private Button? _copyPathButton;
        private Button? _copySummaryButton;
        private Button? _refreshButton;
        private VisualElement? _progressRow;
        private Label? _progressLabel;
        private VisualElement? _progressFill;
        private Button? _cancelScanButton;
        private ScriptBrowserScanner? _scanner;
        private CancellationTokenSource? _scanCancel;
        private Task<ScriptBrowserScanResult>? _scanTask;
        private readonly Stopwatch _scanStopwatch = new();
        private bool _scanning;
        private double _nextProgressUiTime;

        private void OnDestroy()
        {
            EditorApplication.update -= PollScanTask;
            if (_scanCancel != null)
            {
                _scanCancel.Cancel();
                _scanCancel = null;
            }

            _scanTask = null;
            _scanner = null;
            _scanning = false;
        }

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

            var title = new Label(ScriptBrowserText.L(TitleKey, TitleFallback));
            title.style.fontSize = 14f;
            title.style.unityFontStyleAndWeight = FontStyle.Bold;
            title.style.marginRight = 12f;
            top.Add(title);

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

        private static VisualElement CreateFolderRow()
        {
            var row = new VisualElement();
            row.style.flexDirection = FlexDirection.Row;
            row.style.alignItems = Align.Center;
            row.style.height = 24f;
            row.style.paddingRight = 6f;

            var name = new Label { name = "folder-name" };
            name.style.flexGrow = 1f;
            name.style.flexShrink = 1f;
            name.style.minWidth = 0f;
            name.style.fontSize = 11f;
            name.style.overflow = Overflow.Hidden;
            name.style.whiteSpace = WhiteSpace.NoWrap;
            row.Add(name);

            var count = new Label { name = "folder-count" };
            count.style.minWidth = 32f;
            count.style.fontSize = 10f;
            count.style.unityTextAlign = TextAnchor.MiddleRight;
            count.style.color = new Color(0.62f, 0.68f, 0.78f, 1f);
            count.style.flexShrink = 0f;
            row.Add(count);

            var lines = new Label { name = "folder-lines" };
            lines.style.minWidth = 54f;
            lines.style.fontSize = 10f;
            lines.style.unityTextAlign = TextAnchor.MiddleRight;
            lines.style.color = new Color(0.58f, 0.62f, 0.70f, 1f);
            lines.style.flexShrink = 0f;
            row.Add(lines);
            return row;
        }

        private void BindFolderRow(VisualElement element, int index)
        {
            var name = element.Q<Label>("folder-name");
            var count = element.Q<Label>("folder-count");
            var lines = element.Q<Label>("folder-lines");
            if (name == null || count == null || lines == null) return;

            if (index < 0 || index >= _visibleFolderRows.Count)
            {
                name.text = string.Empty;
                count.text = string.Empty;
                lines.text = string.Empty;
                element.tooltip = string.Empty;
                return;
            }

            var node = _visibleFolderRows[index];
            var isRoot = node.IsRoot;
            var isCombined = node.IsCombined;
            if (isCombined)
                name.text = ScriptBrowserText.L("label.script_browser.folder.all_sources", "All Sources");
            else if (isRoot)
                name.text = node.Source == ScriptBrowserSource.Assets
                    ? ScriptBrowserText.L("label.script_browser.folder.all_assets", "All Assets")
                    : ScriptBrowserText.L("label.script_browser.folder.all_packages", "All Packages");
            else
                name.text = node.DisplayName;

            name.style.unityFontStyleAndWeight = isRoot || isCombined ? FontStyle.Bold : FontStyle.Normal;
            name.style.paddingLeft = 6f + node.Depth * 12f;
            count.text = node.ScriptCount.ToString(CultureInfo.InvariantCulture);
            lines.text = node.TotalLines.ToString(CultureInfo.InvariantCulture);
            var pathText = isCombined
                ? ScriptBrowserText.L("label.script_browser.folder.all_sources", "All Sources")
                : node.FolderPath;
            element.tooltip = ScriptBrowserText.Lf("label.script_browser.folder.tooltip",
                "{0}\nScripts: {1} | Lines: {2}", pathText, node.ScriptCount, node.TotalLines);
        }

        private VisualElement CreateScriptRow()
        {
            var row = new VisualElement();
            row.style.flexDirection = FlexDirection.Column;
            row.style.justifyContent = Justify.Center;
            row.style.height = 48f;
            row.style.paddingLeft = 8f;
            row.style.paddingRight = 8f;
            row.style.paddingTop = 3f;
            row.style.paddingBottom = 3f;
            row.style.borderBottomWidth = 1f;
            row.style.borderBottomColor = new Color(128f / 255f, 128f / 255f, 128f / 255f, 0.22f);

            var top = new VisualElement();
            top.style.flexDirection = FlexDirection.Row;
            top.style.alignItems = Align.Center;

            var fileName = new Label { name = "file-name" };
            fileName.style.fontSize = 11f;
            fileName.style.unityFontStyleAndWeight = FontStyle.Bold;
            fileName.style.flexShrink = 1f;
            fileName.style.minWidth = 0f;
            fileName.style.overflow = Overflow.Hidden;
            fileName.style.whiteSpace = WhiteSpace.NoWrap;
            fileName.style.marginRight = 6f;
            top.Add(fileName);

            var badge = new Label { name = "kind" };
            badge.style.height = 18f;
            badge.style.minWidth = 84f;
            badge.style.paddingLeft = 4f;
            badge.style.paddingRight = 4f;
            badge.style.marginRight = 6f;
            badge.style.fontSize = 9f;
            badge.style.unityFontStyleAndWeight = FontStyle.Bold;
            badge.style.unityTextAlign = TextAnchor.MiddleCenter;
            badge.style.flexShrink = 0f;
            top.Add(badge);

            var sourceBadge = new Label { name = "source" };
            sourceBadge.style.height = 18f;
            sourceBadge.style.minWidth = 52f;
            sourceBadge.style.paddingLeft = 4f;
            sourceBadge.style.paddingRight = 4f;
            sourceBadge.style.marginRight = 6f;
            sourceBadge.style.fontSize = 9f;
            sourceBadge.style.unityFontStyleAndWeight = FontStyle.Bold;
            sourceBadge.style.unityTextAlign = TextAnchor.MiddleCenter;
            sourceBadge.style.flexShrink = 0f;
            top.Add(sourceBadge);

            var folder = new Label { name = "folder" };
            folder.style.fontSize = 10f;
            folder.style.color = new Color(0.62f, 0.68f, 0.78f, 1f);
            folder.style.flexGrow = 1f;
            folder.style.flexShrink = 1f;
            folder.style.minWidth = 0f;
            folder.style.overflow = Overflow.Hidden;
            folder.style.whiteSpace = WhiteSpace.NoWrap;
            top.Add(folder);

            var lineCount = new Label { name = "lines" };
            lineCount.style.fontSize = 10f;
            lineCount.style.color = new Color(0.58f, 0.62f, 0.70f, 1f);
            lineCount.style.minWidth = 52f;
            lineCount.style.unityTextAlign = TextAnchor.MiddleRight;
            lineCount.style.flexShrink = 0f;
            top.Add(lineCount);
            row.Add(top);

            var summary = new Label { name = "summary" };
            summary.style.fontSize = 10f;
            summary.style.color = new Color(0.68f, 0.68f, 0.68f, 1f);
            summary.style.whiteSpace = WhiteSpace.NoWrap;
            summary.style.overflow = Overflow.Hidden;
            summary.style.marginTop = 2f;
            row.Add(summary);

            row.RegisterCallback<MouseDownEvent>(evt =>
            {
                if (evt.button != 0 || evt.clickCount != 2) return;
                if (row.userData is ScriptBrowserEntry entry) OpenScript(entry);
            });
            return row;
        }

        private void BindScriptRow(VisualElement element, int index)
        {
            var fileName = element.Q<Label>("file-name");
            var badge = element.Q<Label>("kind");
            var sourceBadge = element.Q<Label>("source");
            var folder = element.Q<Label>("folder");
            var lineCount = element.Q<Label>("lines");
            var summary = element.Q<Label>("summary");
            if (fileName == null || badge == null || sourceBadge == null || folder == null || lineCount == null ||
                summary == null) return;

            if (index < 0 || index >= _visibleEntries.Count)
            {
                element.userData = null;
                element.tooltip = string.Empty;
                fileName.text = string.Empty;
                badge.text = string.Empty;
                sourceBadge.text = string.Empty;
                folder.text = string.Empty;
                lineCount.text = string.Empty;
                summary.text = string.Empty;
                return;
            }

            var entry = _visibleEntries[index];
            element.userData = entry;
            element.tooltip = entry.AssetPath + "\n" + entry.Summary;

            fileName.text = entry.FileName;
            badge.text = entry.KindBadge;
            var color = KindColor(entry.Kind);
            badge.style.color = color;
            badge.style.backgroundColor = new Color(color.r, color.g, color.b, 0.18f);
            sourceBadge.text = SourceLabel(entry.Source);
            var sourceColor = SourceColor(entry.Source);
            sourceBadge.style.color = sourceColor;
            sourceBadge.style.backgroundColor = new Color(sourceColor.r, sourceColor.g, sourceColor.b, 0.18f);
            folder.text = entry.FolderDisplay;
            lineCount.text = entry.LineCount.ToString(CultureInfo.InvariantCulture);
            summary.text = string.IsNullOrEmpty(entry.SearchMatchLine)
                ? entry.ShortSummary
                : ScriptBrowserText.Lf("label.script_browser.row.match_prefix", "Match: {0}",
                    entry.SearchMatchLine);
        }

        private static string SourceLabel(ScriptBrowserSource source) => source == ScriptBrowserSource.Assets
            ? ScriptBrowserText.L("label.script_browser.source.assets", "Assets")
            : ScriptBrowserText.L("label.script_browser.source.packages", "Packages");

        private static Color SourceColor(ScriptBrowserSource source) => source == ScriptBrowserSource.Assets
            ? new Color(0.45f, 0.68f, 0.95f)
            : new Color(0.76f, 0.60f, 0.94f);

        private static Color KindColor(string kind) => kind switch
        {
            "EditorWindow" => new Color(0.55f, 0.72f, 0.95f),
            "Editor" => new Color(0.68f, 0.62f, 0.96f),
            "PropertyDrawer" => new Color(0.68f, 0.62f, 0.96f),
            "Editor Utility" => new Color(0.55f, 0.78f, 0.95f),
            "AssetPostprocessor" => new Color(0.94f, 0.65f, 0.20f),
            "AssetModificationProcessor" => new Color(0.94f, 0.65f, 0.20f),
            "UdonSharpBehaviour" => new Color(0.32f, 0.82f, 0.78f),
            "StateMachineBehaviour" => new Color(0.94f, 0.78f, 0.30f),
            "MonoBehaviour" => new Color(0.45f, 0.82f, 0.55f),
            "ScriptableObject" => new Color(0.95f, 0.62f, 0.34f),
            "ScriptableSingleton" => new Color(0.95f, 0.62f, 0.34f),
            "Interface" => new Color(0.86f, 0.58f, 0.80f),
            "Enum" => new Color(0.86f, 0.58f, 0.80f),
            "Struct" => new Color(0.62f, 0.72f, 0.86f),
            "Record" => new Color(0.62f, 0.72f, 0.86f),
            "Delegate" => new Color(0.62f, 0.72f, 0.86f),
            "Static Class" => new Color(0.62f, 0.72f, 0.86f),
            "Class" => new Color(0.62f, 0.72f, 0.86f),
            _ => new Color(0.65f, 0.65f, 0.65f)
        };

        private void OnFolderSelectionChanged()
        {
            if (_suppressSelection) return;
            var index = _folderList != null ? _folderList.selectedIndex : -1;
            if (index < 0 || index >= _visibleFolderRows.Count) return;
            var folder = _visibleFolderRows[index].FolderPath;
            if (folder.Equals(_selectedFolderPath, StringComparison.OrdinalIgnoreCase)) return;
            _selectedFolderPath = folder;
            ApplyFilter(true);
        }

        private void OnScriptSelectionChanged()
        {
            if (_suppressSelection) return;
            var index = _scriptList != null ? _scriptList.selectedIndex : -1;
            if (index < 0 || index >= _visibleEntries.Count)
            {
                _selectedEntry = null;
                _selectedAssetPath = string.Empty;
                UpdateDetail(null);
                return;
            }

            var entry = _visibleEntries[index];
            _selectedEntry = entry;
            _selectedAssetPath = entry.AssetPath;
            UpdateDetail(entry);
        }

        private void OnScopeChanged(string value)
        {
            var index = _scopeChoices.IndexOf(value);
            if (index < 0 || index == _scopeIndex) return;
            _scopeIndex = index;
            if (!IsSourceVisible(SourceOfFolder(_selectedFolderPath)))
                _selectedFolderPath = DefaultFolderForScope();
            UpdateVisibleFolders();
            ApplyFilter(true);
        }

        private void OnSearchChanged(string text)
        {
            _query = string.IsNullOrEmpty(text) ? string.Empty : text.Trim();
            if (_clearSearchButton != null) _clearSearchButton.SetEnabled(_query.Length > 0);
            ApplyFilter(false);
        }

        private void ClearSearch()
        {
            if (_searchField != null) _searchField.SetValueWithoutNotify(string.Empty);
            OnSearchChanged(string.Empty);
        }

        private string DefaultFolderForScope() => _scopeIndex switch
        {
            0 => "Assets",
            1 => "Packages",
            _ => string.Empty
        };

        private static ScriptBrowserSource SourceOfFolder(string folderPath) =>
            folderPath.StartsWith("Packages", StringComparison.OrdinalIgnoreCase)
                ? ScriptBrowserSource.Packages
                : ScriptBrowserSource.Assets;

        private bool IsSourceVisible(ScriptBrowserSource source) => _scopeIndex switch
        {
            0 => source == ScriptBrowserSource.Assets,
            1 => source == ScriptBrowserSource.Packages,
            _ => true
        };

        private void UpdateVisibleFolders()
        {
            _visibleFolderRows.Clear();
            if (_scopeIndex == 2 && _combinedFolderNode != null) _visibleFolderRows.Add(_combinedFolderNode);
            foreach (var node in _folderRows)
                if (IsSourceVisible(node.Source))
                    _visibleFolderRows.Add(node);

            var index = -1;
            for (var i = 0; i < _visibleFolderRows.Count; i++)
            {
                if (!_visibleFolderRows[i].FolderPath.Equals(_selectedFolderPath, StringComparison.OrdinalIgnoreCase))
                    continue;
                index = i;
                break;
            }

            if (index < 0)
            {
                var fallback = DefaultFolderForScope();
                _selectedFolderPath = fallback;
                for (var i = 0; i < _visibleFolderRows.Count; i++)
                {
                    if (!_visibleFolderRows[i].FolderPath.Equals(fallback, StringComparison.OrdinalIgnoreCase))
                        continue;
                    index = i;
                    break;
                }

                if (index < 0 && _visibleFolderRows.Count > 0)
                {
                    index = 0;
                    _selectedFolderPath = _visibleFolderRows[0].FolderPath;
                }
            }

            _suppressSelection = true;
            if (_folderList != null)
            {
                _folderList.itemsSource = _visibleFolderRows;
                _folderList.Rebuild();
                _folderList.selectedIndex = index;
            }

            _suppressSelection = false;
        }

        private void Rescan()
        {
            if (_scriptList == null || _scanning) return;

            var projectRoot = Directory.GetParent(Application.dataPath)?.FullName ?? string.Empty;
            _scanner = new ScriptBrowserScanner();
            _scanCancel = new CancellationTokenSource();
            var token = _scanCancel.Token;
            var scanner = _scanner;

            _scanning = true;
            _nextProgressUiTime = 0.0;
            _scanStopwatch.Restart();
            if (_refreshButton != null) _refreshButton.SetEnabled(false);
            if (_progressRow != null) _progressRow.style.display = DisplayStyle.Flex;
            if (_cancelScanButton != null) _cancelScanButton.SetEnabled(true);
            if (_statusLabel != null)
                _statusLabel.text = ScriptBrowserText.L("label.script_browser.status.collecting",
                    "Collecting script files from Assets/ and Packages/...");

            UpdateScanProgressUi(true);
            _scanTask = Task.Run(() => scanner.Scan(projectRoot, token));
            EditorApplication.update += PollScanTask;
        }

        private void UpdateScanProgressUi(bool force = false)
        {
            if (_scanner == null || _progressLabel == null) return;

            var now = EditorApplication.timeSinceStartup;
            if (!force && now < _nextProgressUiTime) return;
            _nextProgressUiTime = now + 0.05;

            if (_scanner.ProgressStage == 0)
            {
                _progressLabel.text = ScriptBrowserText.L("label.script_browser.status.collecting",
                    "Collecting script files from Assets/ and Packages/...");
                SetProgress(0.03f);
                return;
            }

            var current = _scanner.ProgressCurrent;
            var total = _scanner.ProgressTotal;
            var path = _scanner.ProgressPath;
            _progressLabel.text = ScriptBrowserText.Lf("label.script_browser.status.scanning_file",
                "Analyzing {0} ({1}/{2})", path, current, total);
            SetProgress(total > 0 ? (float)current / total : 0f);
        }

        private void SetProgress(float value)
        {
            if (_progressFill == null) return;
            _progressFill.style.width = Length.Percent(Mathf.Clamp01(value) * 100f);
        }

        private void PollScanTask()
        {
            if (_scanTask == null) return;

            UpdateScanProgressUi();
            if (!_scanTask.IsCompleted) return;

            EditorApplication.update -= PollScanTask;
            var task = _scanTask;
            _scanTask = null;
            var scanner = _scanner;
            _scanner = null;
            _scanning = false;
            _scanStopwatch.Stop();
            var elapsed = _scanStopwatch.Elapsed.TotalSeconds;

            if (_scanCancel != null)
            {
                _scanCancel.Dispose();
                _scanCancel = null;
            }

            if (_progressRow != null) _progressRow.style.display = DisplayStyle.None;
            if (_refreshButton != null) _refreshButton.SetEnabled(true);

            ScriptBrowserScanResult result;
            if (task.IsFaulted || task.IsCanceled)
            {
                result = new ScriptBrowserScanResult { Cancelled = true, Failed = true };
                if (task.Exception != null)
                    Utils.LogError(nameof(ScriptBrowserWindow), $"Script scan failed: {task.Exception}");
            }
            else
            {
                result = task.Result;
            }

            if (scanner != null)
            {
                foreach (var warning in scanner.Warnings)
                    Utils.LogWarning(nameof(ScriptBrowserScanner), warning);
                foreach (var error in scanner.Errors)
                    Utils.LogError(nameof(ScriptBrowserScanner), error);
            }

            ApplyScanResult(result, elapsed);
        }

        private void ApplyScanResult(ScriptBrowserScanResult result, double elapsedSeconds)
        {
            _result = result;
            _hasScanned = true;
            _allEntries.Clear();
            _allEntries.AddRange(result.Entries);
            _folderRows.Clear();
            _folderRows.AddRange(result.FolderRows);
            _combinedFolderNode = new ScriptBrowserFolderNode(ScriptBrowserSource.Assets, string.Empty,
                string.Empty, 0)
            {
                ScriptCount = result.ScriptCount,
                TotalLines = result.TotalLines
            };

            if (_countsLabel != null)
                _countsLabel.text = ScriptBrowserText.Lf("label.script_browser.summary.scan_format",
                    "Assets: {0} scripts, {1} folders, {2} lines | Packages: {3} scripts, {4} folders, {5} lines | Total: {6} scripts, {7} folders, {8} lines",
                    result.AssetsScriptCount, result.AssetsFolderCount, result.AssetsTotalLines,
                    result.PackagesScriptCount, result.PackagesFolderCount, result.PackagesTotalLines,
                    result.ScriptCount, result.FolderCount, result.TotalLines);

            if (_statusLabel != null)
            {
                if (result.Failed)
                {
                    _statusLabel.text = ScriptBrowserText.L("label.script_browser.status.failed",
                        "Scan failed. See the Console for details.");
                }
                else if (result.Cancelled)
                {
                    _statusLabel.text = ScriptBrowserText.L("label.script_browser.status.cancelled",
                        "Scan cancelled; showing partial results.");
                }
                else if (result.SkippedCount > 0)
                {
                    _statusLabel.text = ScriptBrowserText.Lf("label.script_browser.status.done_with_skips_format",
                        "Scanned {0} scripts in {1:0.00} s ({2} skipped).", result.ScriptCount,
                        elapsedSeconds, result.SkippedCount);
                }
                else
                {
                    _statusLabel.text = ScriptBrowserText.Lf("label.script_browser.status.done_format",
                        "Scanned {0} scripts in {1:0.00} s.", result.ScriptCount, elapsedSeconds);
                }
            }

            UpdateVisibleFolders();
            ApplyFilter(true);
        }

        private void ApplyFilter(bool selectFirstIfNone)
        {
            _searchTokens.Clear();
            if (!string.IsNullOrEmpty(_query))
            {
                var tokens = _query.Split(new[] { ' ', '\t', '\n', '\r' }, StringSplitOptions.RemoveEmptyEntries);
                foreach (var token in tokens) _searchTokens.Add(token.ToLowerInvariant());
            }

            foreach (var entry in _allEntries)
            {
                entry.SearchMatchLine = null;
                entry.SearchMatchLineNumber = 0;
            }

            _visibleEntries.Clear();
            foreach (var entry in _allEntries)
            {
                if (!IsSourceVisible(entry.Source)) continue;
                if (!IsInSelectedFolder(entry)) continue;
                if (!MatchesQuery(entry)) continue;
                _visibleEntries.Add(entry);
            }

            ScriptBrowserEntry? selection = null;
            if (!string.IsNullOrEmpty(_selectedAssetPath))
            {
                foreach (var entry in _visibleEntries)
                {
                    if (!entry.AssetPath.Equals(_selectedAssetPath, StringComparison.OrdinalIgnoreCase)) continue;
                    selection = entry;
                    break;
                }
            }

            if (selection == null && selectFirstIfNone && _visibleEntries.Count > 0) selection = _visibleEntries[0];
            _selectedEntry = selection;
            _selectedAssetPath = selection != null ? selection.AssetPath : string.Empty;

            _suppressSelection = true;
            if (_scriptList != null)
            {
                _scriptList.itemsSource = _visibleEntries;
                _scriptList.Rebuild();
                _scriptList.selectedIndex = selection != null ? _visibleEntries.IndexOf(selection) : -1;
            }

            _suppressSelection = false;

            UpdateResultCount();
            UpdateEmptyState();
            UpdateDetail(selection);
        }

        private bool IsInSelectedFolder(ScriptBrowserEntry entry)
        {
            if (string.IsNullOrEmpty(_selectedFolderPath)) return true;
            if (entry.FolderPath.Equals(_selectedFolderPath, StringComparison.OrdinalIgnoreCase)) return true;
            return entry.FolderPath.StartsWith(_selectedFolderPath + "/", StringComparison.OrdinalIgnoreCase);
        }

        private bool MatchesQuery(ScriptBrowserEntry entry)
        {
            if (_searchTokens.Count == 0) return true;
            string? matchLine = null;
            var matchLineNumber = 0;
            foreach (var token in _searchTokens)
            {
                if (entry.SearchHaystack.IndexOf(token, StringComparison.Ordinal) >= 0) continue;
                if (token.Length >= 2 && entry.RawSource != null)
                {
                    var source = entry.RawSource;
                    var index = source.IndexOf(token, StringComparison.OrdinalIgnoreCase);
                    if (index >= 0)
                    {
                        if (matchLine == null)
                        {
                            FindSourceMatch(source, index, out var foundLine, out var foundLineNumber);
                            matchLine = foundLine;
                            matchLineNumber = foundLineNumber;
                        }

                        continue;
                    }
                }

                entry.SearchMatchLine = null;
                entry.SearchMatchLineNumber = 0;
                return false;
            }

            entry.SearchMatchLine = matchLine;
            entry.SearchMatchLineNumber = matchLineNumber;
            return true;
        }

        private static void FindSourceMatch(string source, int index, out string line, out int lineNumber)
        {
            var lineStart = source.LastIndexOf('\n', Math.Max(0, index - 1)) + 1;
            var lineEnd = source.IndexOf('\n', index);
            if (lineEnd < 0) lineEnd = source.Length;

            lineNumber = 1;
            for (var i = 0; i < index; i++)
                if (source[i] == '\n') lineNumber++;

            var windowStart = Math.Max(lineStart, index - 80);
            var windowEnd = Math.Min(lineEnd, index + 140);
            var text = source.Substring(windowStart, windowEnd - windowStart).Trim();
            if (windowStart > lineStart) text = "..." + text;
            if (windowEnd < lineEnd) text += "...";
            if (text.Length > 220) text = text.Substring(0, 217) + "...";
            line = text;
        }

        private void UpdateResultCount()
        {
            if (_resultCountLabel == null) return;
            var assets = _result != null ? _result.AssetsScriptCount : 0;
            var packages = _result != null ? _result.PackagesScriptCount : 0;
            _resultCountLabel.text = ScriptBrowserText.Lf("label.script_browser.summary.results_format",
                "{0} shown / {1} scripts (Assets: {2} | Packages: {3})", _visibleEntries.Count, _allEntries.Count,
                assets, packages);
        }

        private void UpdateEmptyState()
        {
            if (_scriptList == null || _emptyListLabel == null) return;
            var hasVisible = _visibleEntries.Count > 0;
            _scriptList.style.display = hasVisible ? DisplayStyle.Flex : DisplayStyle.None;
            _emptyListLabel.style.display = hasVisible ? DisplayStyle.None : DisplayStyle.Flex;
            if (hasVisible) return;

            if (!_hasScanned)
                _emptyListLabel.text = ScriptBrowserText.L("label.script_browser.empty.initial",
                    "No scripts scanned yet. Click Rescan to scan Assets/ and Packages/.");
            else if (_allEntries.Count == 0)
                _emptyListLabel.text = ScriptBrowserText.L("label.script_browser.empty.no_scripts",
                    "No .cs scripts were found under Assets/ or Packages/.");
            else
                _emptyListLabel.text = ScriptBrowserText.L("label.script_browser.empty.no_results",
                    "No scripts match the current folder and search filters.");
        }

        private void UpdateDetail(ScriptBrowserEntry? entry)
        {
            var hasEntry = entry != null;
            if (_detailScroll != null)
                _detailScroll.style.display = hasEntry ? DisplayStyle.Flex : DisplayStyle.None;
            if (_detailEmptyLabel != null)
                _detailEmptyLabel.style.display = hasEntry ? DisplayStyle.None : DisplayStyle.Flex;
            SetDetailButtonsEnabled(hasEntry);
            if (_detailContent == null) return;
            _detailContent.Clear();
            if (entry == null) return;

            var titleRow = new VisualElement();
            titleRow.style.flexDirection = FlexDirection.Row;
            titleRow.style.alignItems = Align.Center;
            titleRow.style.marginBottom = 4f;

            var nameLabel = new Label(entry.FileName);
            nameLabel.style.fontSize = 12f;
            nameLabel.style.unityFontStyleAndWeight = FontStyle.Bold;
            nameLabel.style.flexShrink = 1f;
            nameLabel.style.minWidth = 0f;
            nameLabel.style.overflow = Overflow.Hidden;
            nameLabel.style.whiteSpace = WhiteSpace.NoWrap;
            titleRow.Add(nameLabel);

            var badge = new Label(entry.KindBadge);
            badge.style.marginLeft = 8f;
            badge.style.height = 18f;
            badge.style.paddingLeft = 4f;
            badge.style.paddingRight = 4f;
            badge.style.fontSize = 9f;
            badge.style.unityFontStyleAndWeight = FontStyle.Bold;
            badge.style.unityTextAlign = TextAnchor.MiddleCenter;
            badge.style.flexShrink = 0f;
            var badgeColor = KindColor(entry.Kind);
            badge.style.color = badgeColor;
            badge.style.backgroundColor = new Color(badgeColor.r, badgeColor.g, badgeColor.b, 0.18f);
            titleRow.Add(badge);

            var sourceBadge = new Label(SourceLabel(entry.Source));
            sourceBadge.style.marginLeft = 6f;
            sourceBadge.style.height = 18f;
            sourceBadge.style.paddingLeft = 4f;
            sourceBadge.style.paddingRight = 4f;
            sourceBadge.style.fontSize = 9f;
            sourceBadge.style.unityFontStyleAndWeight = FontStyle.Bold;
            sourceBadge.style.unityTextAlign = TextAnchor.MiddleCenter;
            sourceBadge.style.flexShrink = 0f;
            var sourceColor = SourceColor(entry.Source);
            sourceBadge.style.color = sourceColor;
            sourceBadge.style.backgroundColor = new Color(sourceColor.r, sourceColor.g, sourceColor.b, 0.18f);
            titleRow.Add(sourceBadge);
            _detailContent.Add(titleRow);

            AddDetailRow(_detailContent, ScriptBrowserText.L("label.script_browser.detail.source", "Source"),
                SourceLabel(entry.Source));
            AddDetailRow(_detailContent, ScriptBrowserText.L("label.script_browser.detail.path", "Path"),
                entry.AssetPath);
            AddDetailRow(_detailContent, ScriptBrowserText.L("label.script_browser.detail.kind", "Kind"), entry.Kind);
            AddDetailRow(_detailContent, ScriptBrowserText.L("label.script_browser.detail.lines", "Lines"),
                entry.LineCount.ToString(CultureInfo.InvariantCulture));
            AddDetailRow(_detailContent, ScriptBrowserText.L("label.script_browser.detail.namespace", "Namespace"),
                string.IsNullOrEmpty(entry.NamespaceDisplay)
                    ? ScriptBrowserText.L("label.script_browser.detail.namespace_global", "(global)")
                    : entry.NamespaceDisplay);
            AddDetailRow(_detailContent, ScriptBrowserText.L("label.script_browser.detail.assembly", "Assembly"),
                string.IsNullOrEmpty(entry.AssemblyName)
                    ? ScriptBrowserText.L("label.script_browser.detail.none", "(none)")
                    : entry.AssemblyName);

            if (entry.Types.Count == 0)
            {
                AddDetailRow(_detailContent, ScriptBrowserText.L("label.script_browser.detail.types", "Types"),
                    ScriptBrowserText.L("label.script_browser.detail.no_types",
                        "No type declarations were parsed."));
            }
            else
            {
                var typeValues = new List<string>();
                foreach (var type in entry.Types) typeValues.Add(type.Display);
                AddDetailRow(_detailContent, ScriptBrowserText.L("label.script_browser.detail.types", "Types"),
                    BuildLimitedText(typeValues, 16, "\n"));
            }

            AddDetailRow(_detailContent, ScriptBrowserText.L("label.script_browser.detail.summary", "What it does"),
                entry.Summary);

            if (entry.Attributes.Count > 0)
            {
                var attributeValues = new List<string>();
                foreach (var attribute in entry.Attributes) attributeValues.Add(attribute.Raw);
                AddDetailRow(_detailContent, ScriptBrowserText.L("label.script_browser.detail.attributes", "Attributes"),
                    BuildLimitedText(attributeValues, 24, "\n"));
            }

            if (entry.MenuItems.Count > 0 || entry.MenuCommands.Count > 0)
            {
                var menuValues = new List<string>();
                if (entry.MenuCommands.Count > 0)
                {
                    foreach (var command in entry.MenuCommands)
                        menuValues.Add(string.IsNullOrEmpty(command.MethodName)
                            ? command.Path
                            : command.Path + " -> " + command.MethodName);
                }
                else
                {
                    menuValues.AddRange(entry.MenuItems);
                }

                AddDetailRow(_detailContent, ScriptBrowserText.L("label.script_browser.detail.menu_items", "Menu Items"),
                    BuildLimitedText(menuValues, 16, "\n"));
            }

            var methodValues = new List<string>();
            foreach (var method in entry.PublicMethods) methodValues.Add(method.Name);
            AddDetailRow(_detailContent,
                ScriptBrowserText.Lf("label.script_browser.detail.methods_count", "Public methods ({0})",
                    entry.PublicMethods.Count),
                BuildLimitedText(methodValues, 40, ", "));

            if (entry.Usings.Count > 0)
                AddDetailRow(_detailContent, ScriptBrowserText.L("label.script_browser.detail.usings", "Usings"),
                    BuildLimitedText(entry.Usings, 30, ", "));

            if (entry.Defines.Count > 0)
                AddDetailRow(_detailContent, ScriptBrowserText.L("label.script_browser.detail.defines", "Preprocessor"),
                    BuildLimitedText(entry.Defines, 20, ", "));

            if (!string.IsNullOrEmpty(entry.SearchMatchLine))
                AddDetailRow(_detailContent, ScriptBrowserText.L("label.script_browser.detail.match", "Source match"),
                    ScriptBrowserText.Lf("label.script_browser.detail.match_format", "Line {0}: {1}",
                        entry.SearchMatchLineNumber, entry.SearchMatchLine));
        }

        private static void AddDetailRow(VisualElement parent, string caption, string value)
        {
            var row = new VisualElement();
            row.style.flexDirection = FlexDirection.Row;
            row.style.alignItems = Align.FlexStart;
            row.style.marginBottom = 3f;

            var captionLabel = new Label(caption);
            captionLabel.style.minWidth = 96f;
            captionLabel.style.marginRight = 8f;
            captionLabel.style.fontSize = 10f;
            captionLabel.style.unityFontStyleAndWeight = FontStyle.Bold;
            captionLabel.style.color = new Color(0.62f, 0.68f, 0.78f, 1f);
            captionLabel.style.flexShrink = 0f;
            row.Add(captionLabel);

            var valueLabel = new Label(value);
            valueLabel.style.flexGrow = 1f;
            valueLabel.style.flexShrink = 1f;
            valueLabel.style.minWidth = 0f;
            valueLabel.style.fontSize = 11f;
            valueLabel.style.whiteSpace = WhiteSpace.Normal;
            row.Add(valueLabel);
            parent.Add(row);
        }

        private static string BuildLimitedText(List<string> values, int max, string separator)
        {
            if (values.Count == 0)
                return ScriptBrowserText.L("label.script_browser.detail.none", "(none)");
            var builder = new StringBuilder();
            var count = Math.Min(values.Count, max);
            for (var i = 0; i < count; i++)
            {
                if (i > 0) builder.Append(separator);
                builder.Append(values[i]);
            }

            if (values.Count > max)
            {
                if (builder.Length > 0) builder.Append(separator);
                builder.Append(ScriptBrowserText.Lf("label.script_browser.detail.more_format", "+{0} more",
                    values.Count - max));
            }

            return builder.ToString();
        }

        private void SetDetailButtonsEnabled(bool enabled)
        {
            _pingButton?.SetEnabled(enabled);
            _openButton?.SetEnabled(enabled);
            _copyPathButton?.SetEnabled(enabled);
            _copySummaryButton?.SetEnabled(enabled);
        }

        private void PingSelected()
        {
            var entry = _selectedEntry;
            if (entry == null) return;
            var asset = LoadScriptAsset(entry);
            if (asset == null)
            {
                SetStatus(ScriptBrowserText.L("label.script_browser.status.asset_missing",
                    "The script asset could not be loaded from the AssetDatabase."));
                return;
            }

            Selection.activeObject = asset;
            EditorGUIUtility.PingObject(asset);
        }

        private void OpenSelected()
        {
            if (_selectedEntry != null) OpenScript(_selectedEntry);
        }

        private void OpenScript(ScriptBrowserEntry entry)
        {
            var asset = LoadScriptAsset(entry);
            if (asset == null)
            {
                SetStatus(ScriptBrowserText.L("label.script_browser.status.asset_missing",
                    "The script asset could not be loaded from the AssetDatabase."));
                return;
            }

            Selection.activeObject = asset;
            AssetDatabase.OpenAsset(asset);
        }

        private static Object? LoadScriptAsset(ScriptBrowserEntry entry)
        {
            var asset = AssetDatabase.LoadAssetAtPath<Object>(entry.AssetPath);
            if (asset == null) asset = AssetDatabase.LoadMainAssetAtPath(entry.AssetPath);
            return asset;
        }

        private void CopyPath()
        {
            var entry = _selectedEntry;
            if (entry == null) return;
            EditorGUIUtility.systemCopyBuffer = entry.AssetPath;
            SetStatus(ScriptBrowserText.L("label.script_browser.status.copied_path",
                "Asset path copied to clipboard."));
        }

        private void CopySummary()
        {
            var entry = _selectedEntry;
            if (entry == null) return;
            EditorGUIUtility.systemCopyBuffer = entry.Summary + "\n" + entry.AssetPath;
            SetStatus(ScriptBrowserText.L("label.script_browser.status.copied_summary",
                "Summary copied to clipboard."));
        }

        private void SetStatus(string text)
        {
            if (_statusLabel != null) _statusLabel.text = text;
        }

        [MenuItem("Tools/YKYToolkit/Script Browser", false, Util.Three)]
        private static void ShowWindow()
        {
            var window = GetWindow<ScriptBrowserWindow>();
            window.titleContent = ToolkitIcons.Content(ScriptBrowserText.L(TitleKey, TitleFallback), "script-browser");
            window.minSize = new Vector2(960f, 600f);
        }
    }
}
