using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using io.github.ykysnk.Localization.Editor;
using UnityEditor;
using UnityEngine;
using UnityEngine.UIElements;

namespace io.github.ykysnk.ykyToolkit.Editor
{
    /// <summary>
    ///     Editor window for auditing serialized UnityEvent persistent listeners across open scenes, selected assets and
    ///     project prefabs. It intentionally reports only what serialized data can prove; runtime-added C# delegates
    ///     are not visible to static editor inspection.
    /// </summary>
    internal sealed class EventLeakDetectorWindow : EditorWindow
    {
        private const string ThemePath = "Packages/io.github.ykysnk.yky-toolkit/Editor/YkyToolkitTheme.uss";
        private const string TitleKey = "label.event_leak.window.title";
        private const string TitleFallback = "Event Leak Detector";

        private const string HelpFallback =
            "Scans serialized UnityEvent persistent call lists (m_PersistentCalls.m_Calls) on scene components, selected assets and prefab assets. Checks: missing or unassigned targets; methods that no longer exist on a live target (including inherited and non-public methods, with argument-mode checks); recorded target types that cannot be resolved; and duplicate identical enabled listeners on the same event. Limitations: runtime-added C# delegates (for example button.onClick.AddListener in code), UdonSharp or other custom event systems that do not use UnityEvent persistent calls, and duplicates across different event fields or between prefab variants/instances are not visible to this scan. Disabled persistent calls (Call State = Off) are ignored. A clean scan is not a guarantee that no runtime event leak exists.";

        private readonly List<EventLeakFinding> _allFindings = new();
        private readonly List<EventLeakFinding> _visibleFindings = new();

        private EventLeakScanResult? _result;
        private bool _hasScanned;

        private Toggle? _openScenesToggle;
        private Toggle? _selectedAssetsToggle;
        private Toggle? _allPrefabsToggle;
        private Label? _summaryLabel;
        private Label? _statusLabel;
        private Label? _emptyLabel;
        private ListView? _listView;
        private PopupField<string>? _severityFilter;
        private List<string> _severityFilterChoices = new();
        private int _severityFilterIndex;

        private void CreateGUI()
        {
            rootVisualElement.Clear();
            titleContent = ToolkitIcons.Content(EventLeakText.L(TitleKey, TitleFallback), "event-leak");
            // Make sure the localization assets are loaded before the C#-built labels ask for their strings.
            rootVisualElement.UILocalize(false);

            var root = new VisualElement();
            root.AddToClassList("root");
            var theme = AssetDatabase.LoadAssetAtPath<StyleSheet>(ThemePath);
            if (theme != null) root.styleSheets.Add(theme);
            YkyTheme.Apply(root);
            rootVisualElement.Add(root);

            var titleRow = new VisualElement();
            titleRow.AddToClassList("yky-card__title");
            var title = new Label(EventLeakText.L(TitleKey, TitleFallback));
            title.AddToClassList("yky-section");
            title.style.marginTop = 0f;
            title.style.marginBottom = 0f;
            title.style.paddingBottom = 0f;
            title.style.borderBottomWidth = 0f;
            title.style.fontSize = 14f;
            titleRow.Add(title);
            root.Add(titleRow);

            root.Add(CreateScopeCard());
            root.Add(CreateActionRow());
            root.Add(CreateSummaryAndFilter());

            var listContainer = new VisualElement();
            listContainer.style.flexDirection = FlexDirection.Column;
            listContainer.style.flexGrow = 1f;
            listContainer.style.minHeight = 140f;

            _listView = new ListView
            {
                itemsSource = _visibleFindings,
                virtualizationMethod = CollectionVirtualizationMethod.DynamicHeight,
                showAlternatingRowBackgrounds = AlternatingRowBackground.None,
                makeItem = CreateFindingRow,
                bindItem = BindFindingRow
            };
            _listView.AddToClassList("yky-list");
            _listView.style.flexGrow = 1f;
            _listView.style.minHeight = 140f;
            _listView.selectionChanged += _ => OnSelectionChanged();
            listContainer.Add(_listView);

            _emptyLabel = new Label(EventLeakText.L("label.event_leak.empty.initial",
                "Run a scan to inspect UnityEvent persistent listeners in scenes and assets."));
            _emptyLabel.AddToClassList("yky-list-empty");
            _emptyLabel.style.whiteSpace = WhiteSpace.Normal;
            listContainer.Add(_emptyLabel);
            root.Add(listContainer);

            _statusLabel = new Label(string.Empty);
            _statusLabel.AddToClassList("yky-hint");
            _statusLabel.style.marginTop = 4f;
            root.Add(_statusLabel);

            var help = new Foldout
            {
                text = EventLeakText.L("label.event_leak.help.title", "How it works & limitations"),
                value = false
            };
            var helpBody = new Label(EventLeakText.L("label.event_leak.help.body", HelpFallback));
            helpBody.AddToClassList("yky-hint");
            helpBody.style.whiteSpace = WhiteSpace.Normal;
            helpBody.style.marginTop = 4f;
            help.Add(helpBody);
            root.Add(help);

            UpdateSummary();
            UpdateEmptyState();
        }

        private VisualElement CreateScopeCard()
        {
            var card = new VisualElement();
            card.AddToClassList("yky-card");

            var title = new Label(EventLeakText.L("label.event_leak.scope.title", "Scan Scope"));
            title.AddToClassList("yky-section");
            title.style.marginTop = 0f;
            card.Add(title);

            var row = new VisualElement();
            row.style.flexDirection = FlexDirection.Row;
            row.style.alignItems = Align.Center;

            var openScenesToggle = new Toggle(EventLeakText.L("label.event_leak.scope.open_scenes", "Open scenes"))
            {
                value = true
            };
            var selectedAssetsToggle = new Toggle(EventLeakText.L("label.event_leak.scope.selected_assets",
                "Selected assets and folders"));
            var allPrefabsToggle = new Toggle(EventLeakText.L("label.event_leak.scope.all_prefabs",
                "All prefabs in Assets/"));
            _openScenesToggle = openScenesToggle;
            _selectedAssetsToggle = selectedAssetsToggle;
            _allPrefabsToggle = allPrefabsToggle;

            foreach (var toggle in new[] { openScenesToggle, selectedAssetsToggle, allPrefabsToggle })
            {
                toggle.style.marginRight = 16f;
                toggle.style.marginTop = 2f;
                toggle.style.marginBottom = 2f;
                row.Add(toggle);
            }

            card.Add(row);

            var hint = new Label(EventLeakText.L("label.event_leak.scope.hint",
                "Detects broken, duplicate and stale UnityEvent persistent listeners in serialized objects. Runtime-added C# delegates are not visible to the editor and are not scanned."));
            hint.AddToClassList("yky-hint");
            hint.style.whiteSpace = WhiteSpace.Normal;
            hint.style.marginTop = 4f;
            card.Add(hint);

            return card;
        }

        private VisualElement CreateActionRow()
        {
            var actions = new VisualElement();
            actions.style.flexDirection = FlexDirection.Row;
            actions.style.alignItems = Align.Center;
            actions.style.marginBottom = 6f;

            var scanButton = new Button(RunScan)
            {
                text = EventLeakText.L("label.event_leak.action.scan", "Scan")
            };
            scanButton.AddToClassList("yky-button--primary");
            scanButton.style.minWidth = 86f;

            var copyButton = new Button(CopyReport)
            {
                text = EventLeakText.L("label.event_leak.action.copy_report", "Copy Report")
            };
            copyButton.AddToClassList("yky-button--icon");
            copyButton.AddToClassList("yky-button--copy");

            var clearButton = new Button(ClearResults)
            {
                text = EventLeakText.L("label.event_leak.action.clear", "Clear")
            };

            actions.Add(scanButton);
            actions.Add(copyButton);
            actions.Add(clearButton);
            return actions;
        }

        private VisualElement CreateSummaryAndFilter()
        {
            var container = new VisualElement();
            container.style.marginBottom = 2f;

            _summaryLabel = new Label(EventLeakText.L("label.event_leak.summary.initial", "No scan yet."));
            _summaryLabel.style.fontSize = 11f;
            _summaryLabel.style.unityFontStyleAndWeight = FontStyle.Bold;
            _summaryLabel.style.marginBottom = 2f;
            _summaryLabel.style.marginLeft = 2f;
            container.Add(_summaryLabel);

            var filterRow = new VisualElement();
            filterRow.style.flexDirection = FlexDirection.Row;
            filterRow.style.alignItems = Align.Center;

            _severityFilterChoices = new List<string>
            {
                EventLeakText.L("label.event_leak.filter.all", "All severities"),
                EventLeakText.L("label.event_leak.filter.error", "Errors only"),
                EventLeakText.L("label.event_leak.filter.warning", "Warnings only"),
                EventLeakText.L("label.event_leak.filter.info", "Info only")
            };
            _severityFilter = new PopupField<string>(
                EventLeakText.L("label.event_leak.filter.label", "Severity filter"),
                _severityFilterChoices, 0);
            _severityFilter.style.marginTop = 0f;
            _severityFilter.style.marginBottom = 0f;
            _severityFilter.RegisterValueChangedCallback(evt => OnSeverityFilterChanged(evt.newValue));
            filterRow.Add(_severityFilter);
            container.Add(filterRow);

            return container;
        }

        private static VisualElement CreateFindingRow()
        {
            var row = new VisualElement();
            row.style.flexDirection = FlexDirection.Row;
            row.style.alignItems = Align.FlexStart;
            row.style.paddingLeft = 8f;
            row.style.paddingRight = 8f;
            row.style.paddingTop = 6f;
            row.style.paddingBottom = 6f;
            row.style.borderBottomWidth = 1f;
            row.style.borderBottomColor = new Color(128f / 255f, 128f / 255f, 128f / 255f, 0.22f);

            var badge = new Label { name = "severity" };
            badge.style.minWidth = 52f;
            badge.style.height = 18f;
            badge.style.marginRight = 8f;
            badge.style.marginTop = 1f;
            badge.style.fontSize = 9f;
            badge.style.unityFontStyleAndWeight = FontStyle.Bold;
            badge.style.unityTextAlign = TextAnchor.MiddleCenter;
            row.Add(badge);

            var content = new VisualElement { name = "content" };
            content.style.flexGrow = 1f;
            content.style.flexShrink = 1f;
            content.style.minWidth = 0f;
            row.Add(content);

            var description = new Label { name = "description" };
            description.style.fontSize = 11f;
            description.style.whiteSpace = WhiteSpace.Normal;
            description.style.marginBottom = 2f;
            content.Add(description);

            var location = new Label { name = "location" };
            location.style.fontSize = 10f;
            location.style.color = new Color(0.62f, 0.68f, 0.78f, 1f);
            location.style.marginBottom = 1f;
            location.style.whiteSpace = WhiteSpace.Normal;
            content.Add(location);

            var detail = new Label { name = "detail" };
            detail.style.fontSize = 10f;
            detail.style.color = new Color(0.58f, 0.62f, 0.70f, 1f);
            detail.style.whiteSpace = WhiteSpace.Normal;
            content.Add(detail);

            return row;
        }

        private void BindFindingRow(VisualElement element, int index)
        {
            var badge = element.Q<Label>("severity");
            var description = element.Q<Label>("description");
            var location = element.Q<Label>("location");
            var detail = element.Q<Label>("detail");

            if (index < 0 || index >= _visibleFindings.Count || badge == null || description == null ||
                location == null || detail == null)
            {
                element.userData = null;
                element.tooltip = string.Empty;
                if (badge != null) badge.text = string.Empty;
                if (description != null) description.text = string.Empty;
                if (location != null) location.text = string.Empty;
                if (detail != null) detail.text = string.Empty;
                return;
            }

            var finding = _visibleFindings[index];
            element.userData = finding;

            var color = SeverityColor(finding.Severity);
            badge.text = finding.SeverityLabel;
            badge.style.color = color;
            badge.style.backgroundColor = new Color(color.r, color.g, color.b, 0.18f);

            description.text = finding.Description;
            location.text = finding.LocationPath + " | " + finding.HierarchyPath + " | " + finding.ComponentTypeName;
            detail.text = finding.EventPropertyPath + " | " + finding.TargetSummary + " -> " + finding.MethodName;
            element.tooltip = BuildFindingTooltip(finding);
        }

        private static Color SeverityColor(EventLeakSeverity severity) => severity switch
        {
            EventLeakSeverity.Error => new Color(0.97f, 0.36f, 0.36f),
            EventLeakSeverity.Warning => new Color(0.94f, 0.65f, 0.20f),
            _ => new Color(0.55f, 0.72f, 0.95f)
        };

        private void OnSelectionChanged()
        {
            var index = _listView != null ? _listView.selectedIndex : -1;
            if (index < 0 || index >= _visibleFindings.Count) return;
            FocusFinding(_visibleFindings[index]);
        }

        private void OnSeverityFilterChanged(string value)
        {
            var index = _severityFilterChoices.IndexOf(value);
            if (index < 0 || index == _severityFilterIndex) return;
            _severityFilterIndex = index;
            RebuildVisibleFindings();
        }

        private static void FocusFinding(EventLeakFinding finding)
        {
            if (finding.IsScene && finding.Owner != null)
            {
                Selection.activeObject = finding.Owner;
                EditorGUIUtility.PingObject(finding.Owner);
                return;
            }

            if (!string.IsNullOrEmpty(finding.AssetPath))
            {
                var asset = AssetDatabase.LoadMainAssetAtPath(finding.AssetPath);
                if (asset != null)
                {
                    Selection.activeObject = asset;
                    EditorGUIUtility.PingObject(asset);
                    return;
                }
            }

            if (finding.Owner == null) return;
            Selection.activeObject = finding.Owner;
            EditorGUIUtility.PingObject(finding.Owner);
        }

        private void RunScan()
        {
            var scope = EventLeakScope.None;
            if (_openScenesToggle == null || _openScenesToggle.value) scope |= EventLeakScope.OpenScenes;
            if (_selectedAssetsToggle != null && _selectedAssetsToggle.value) scope |= EventLeakScope.SelectedAssets;
            if (_allPrefabsToggle != null && _allPrefabsToggle.value) scope |= EventLeakScope.AllProjectPrefabs;

            if (_statusLabel != null) _statusLabel.text = string.Empty;

            if (scope == EventLeakScope.None)
            {
                if (_statusLabel != null)
                    _statusLabel.text = EventLeakText.L("label.event_leak.status.no_scope",
                        "Choose at least one scope to scan.");
                return;
            }

            if (scope == EventLeakScope.SelectedAssets && Selection.objects.Length == 0)
            {
                if (_statusLabel != null)
                    _statusLabel.text = EventLeakText.L("label.event_leak.status.no_selection",
                        "No assets are selected.");
                return;
            }

            var scanner = new EventLeakScanner();
            var result = scanner.Scan(scope);
            _result = result;
            _hasScanned = true;
            _allFindings.Clear();
            _allFindings.AddRange(result.Findings);

            if (_statusLabel != null)
            {
                _statusLabel.text = result.Cancelled
                    ? EventLeakText.L("label.event_leak.status.cancelled", "Scan cancelled; partial results are shown.")
                    : EventLeakText.L("label.event_leak.status.done", "Scan complete.");
            }

            RebuildVisibleFindings();
            UpdateSummary();
        }

        private void CopyReport()
        {
            if (_result == null)
            {
                if (_statusLabel != null)
                    _statusLabel.text = EventLeakText.L("label.event_leak.status.no_report",
                        "Run a scan before copying the report.");
                return;
            }

            EditorGUIUtility.systemCopyBuffer = BuildReport(_result);
            if (_statusLabel != null)
                _statusLabel.text = EventLeakText.L("label.event_leak.status.copied",
                    "Report copied to clipboard.");
        }

        private void ClearResults()
        {
            _result = null;
            _hasScanned = false;
            _allFindings.Clear();
            _visibleFindings.Clear();
            if (_statusLabel != null) _statusLabel.text = string.Empty;
            if (_listView != null)
            {
                _listView.itemsSource = _visibleFindings;
                _listView.Rebuild();
            }

            UpdateSummary();
            UpdateEmptyState();
        }

        private void RebuildVisibleFindings()
        {
            _visibleFindings.Clear();
            EventLeakSeverity? filter = _severityFilterIndex switch
            {
                1 => EventLeakSeverity.Error,
                2 => EventLeakSeverity.Warning,
                3 => EventLeakSeverity.Info,
                _ => (EventLeakSeverity?)null
            };

            foreach (var finding in _allFindings)
                if (!filter.HasValue || finding.Severity == filter.Value)
                    _visibleFindings.Add(finding);

            if (_listView != null)
            {
                _listView.itemsSource = _visibleFindings;
                _listView.Rebuild();
            }

            UpdateEmptyState();
        }

        private void UpdateEmptyState()
        {
            if (_emptyLabel == null || _listView == null) return;

            var hasVisible = _visibleFindings.Count > 0;
            _listView.style.display = hasVisible ? DisplayStyle.Flex : DisplayStyle.None;
            _emptyLabel.style.display = hasVisible ? DisplayStyle.None : DisplayStyle.Flex;
            if (hasVisible) return;

            if (!_hasScanned)
            {
                _emptyLabel.text = EventLeakText.L("label.event_leak.empty.initial",
                    "Run a scan to inspect UnityEvent persistent listeners in scenes and assets.");
            }
            else if (_allFindings.Count == 0)
            {
                _emptyLabel.text = EventLeakText.L("label.event_leak.empty.no_findings",
                    "No event leak findings in the scanned scope.");
            }
            else
            {
                _emptyLabel.text = EventLeakText.L("label.event_leak.empty.filtered",
                    "No findings match the current severity filter.");
            }
        }

        private void UpdateSummary()
        {
            if (_summaryLabel == null) return;

            if (_result == null)
            {
                _summaryLabel.text = EventLeakText.L("label.event_leak.summary.initial", "No scan yet.");
                return;
            }

            var errors = _result.CountBySeverity(EventLeakSeverity.Error);
            var warnings = _result.CountBySeverity(EventLeakSeverity.Warning);
            var infos = _result.CountBySeverity(EventLeakSeverity.Info);
            var summary = EventLeakText.Lf("label.event_leak.summary.format",
                "Scanned {0} objects | {1} events | {2} listeners ({3} enabled) | {4} findings (E:{5} W:{6} I:{7})",
                _result.ScannedObjects, _result.ScannedEvents, _result.ScannedListeners, _result.EnabledListeners,
                _result.Findings.Count, errors, warnings, infos);

            if (_result.Cancelled)
                summary += EventLeakText.L("label.event_leak.summary.cancelled_suffix", " | cancelled (partial)");

            _summaryLabel.text = summary;
        }

        private static string BuildFindingTooltip(EventLeakFinding finding)
        {
            var builder = new StringBuilder();
            builder.AppendLine(finding.Description);
            builder.AppendLine(FormatField("label.event_leak.report.location", "Location: {0}", finding.LocationPath));
            builder.AppendLine(FormatField("label.event_leak.report.hierarchy", "Hierarchy: {0}", finding.HierarchyPath));
            builder.AppendLine(FormatField("label.event_leak.report.component", "Component: {0}", finding.ComponentFullTypeName));
            builder.AppendLine(FormatField("label.event_leak.report.event", "Event: {0}", finding.EventPropertyPath));
            builder.AppendLine(FormatField("label.event_leak.report.target", "Target: {0}", finding.TargetSummary));
            builder.Append(FormatField("label.event_leak.report.method", "Method: {0}", finding.MethodName));
            return builder.ToString();
        }

        private static string BuildReport(EventLeakScanResult result)
        {
            var builder = new StringBuilder();
            builder.AppendLine(EventLeakText.L("label.event_leak.report.title", "Event Leak Detector Report"));
            builder.AppendLine(FormatField("label.event_leak.report.generated", "Generated: {0}",
                DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture)));
            builder.AppendLine(FormatField("label.event_leak.report.scope", "Scope: {0}", DescribeScope(result.Scope)));

            var errors = result.CountBySeverity(EventLeakSeverity.Error);
            var warnings = result.CountBySeverity(EventLeakSeverity.Warning);
            var infos = result.CountBySeverity(EventLeakSeverity.Info);
            builder.AppendLine(EventLeakText.Lf("label.event_leak.report.summary",
                "Scanned: {0} objects, {1} events, {2} listeners ({3} enabled) | Findings: {4} errors, {5} warnings, {6} info",
                result.ScannedObjects, result.ScannedEvents, result.ScannedListeners, result.EnabledListeners, errors,
                warnings, infos));
            if (result.Cancelled)
                builder.AppendLine(EventLeakText.L("label.event_leak.report.cancelled",
                    "Scan was cancelled; results are partial."));
            builder.AppendLine();

            if (result.Findings.Count == 0)
            {
                builder.AppendLine(EventLeakText.L("label.event_leak.report.no_findings", "No findings."));
                return builder.ToString();
            }

            foreach (var finding in result.Findings)
            {
                builder.Append('[').Append(finding.SeverityLabel).Append("] ").AppendLine(finding.KindLabel);
                builder.Append("  ").AppendLine(finding.Description);
                builder.Append("  ").AppendLine(FormatField("label.event_leak.report.location", "Location: {0}",
                    finding.LocationPath));
                builder.Append("  ").AppendLine(FormatField("label.event_leak.report.hierarchy", "Hierarchy: {0}",
                    finding.HierarchyPath));
                builder.Append("  ").AppendLine(FormatField("label.event_leak.report.component", "Component: {0}",
                    finding.ComponentFullTypeName));
                builder.Append("  ").AppendLine(FormatField("label.event_leak.report.event", "Event: {0}",
                    finding.EventPropertyPath));
                builder.Append("  ").AppendLine(FormatField("label.event_leak.report.target", "Target: {0}",
                    finding.TargetSummary));
                builder.Append("  ").AppendLine(FormatField("label.event_leak.report.method", "Method: {0}",
                    finding.MethodName));
                builder.AppendLine();
            }

            return builder.ToString();
        }

        private static string FormatField(string key, string fallback, string value) =>
            EventLeakText.Lf(key, fallback, value);

        private static string DescribeScope(EventLeakScope scope)
        {
            var parts = new List<string>();
            if ((scope & EventLeakScope.OpenScenes) != 0)
                parts.Add(EventLeakText.L("label.event_leak.scope_part.scenes", "Open scenes"));
            if ((scope & EventLeakScope.SelectedAssets) != 0)
                parts.Add(EventLeakText.L("label.event_leak.scope_part.selected", "Selected assets"));
            if ((scope & EventLeakScope.AllProjectPrefabs) != 0)
                parts.Add(EventLeakText.L("label.event_leak.scope_part.prefabs", "All prefabs in Assets/"));
            return parts.Count > 0
                ? string.Join(", ", parts)
                : EventLeakText.L("label.event_leak.scope_part.none", "Nothing selected");
        }

        [MenuItem("Tools/YKYToolkit/Event Leak Detector", false, Util.Three)]
        private static void ShowWindow()
        {
            var window = GetWindow<EventLeakDetectorWindow>();
            window.titleContent = ToolkitIcons.Content(EventLeakText.L(TitleKey, TitleFallback), "event-leak");
            window.minSize = new Vector2(760f, 540f);
        }
    }
}
