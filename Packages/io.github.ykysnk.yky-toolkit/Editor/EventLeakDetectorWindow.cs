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
        private const string TitleKey = "label.event_leak.window.title";
        private const string TitleFallback = "Event Leak Detector";

        [SerializeField] private VisualTreeAsset? uxml;

        private readonly List<EventLeakFinding> _allFindings = new();
        private readonly List<EventLeakFinding> _visibleFindings = new();

        private EventLeakScanResult? _result;
        private bool _hasScanned;
        private EventLeakScanner? _scanner;
        private bool _scanning;
        private double _nextProgressUiTime;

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
        private Button? _scanButton;
        private Button? _copyButton;
        private Button? _clearButton;
        private VisualElement? _progressRow;
        private Label? _progressLabel;
        private VisualElement? _progressFill;
        private Button? _cancelScanButton;

        private void OnDestroy()
        {
            EditorApplication.update -= DriveScan;
            _scanner?.RequestCancel();
            _scanner = null;
            _scanning = false;
        }

        private void CreateGUI()
        {
            rootVisualElement.Clear();
            titleContent = ToolkitIcons.Content(EventLeakText.L(TitleKey, TitleFallback), "event-leak");

            var tree = uxml!.CloneTree();
            tree.UILocalize(false);
            tree.style.flexGrow = 1f;
            YkyTheme.Apply(tree);
            rootVisualElement.Add(tree);

            _openScenesToggle = tree.Q<Toggle>("openScenesToggle");
            _selectedAssetsToggle = tree.Q<Toggle>("selectedAssetsToggle");
            _allPrefabsToggle = tree.Q<Toggle>("allPrefabsToggle");
            _summaryLabel = tree.Q<Label>("summaryLabel");
            _statusLabel = tree.Q<Label>("statusLabel");
            _emptyLabel = tree.Q<Label>("emptyLabel");

            _listView = tree.Q<ListView>("listView");
            _listView.itemsSource = _visibleFindings;
            _listView.makeItem = CreateFindingRow;
            _listView.bindItem = BindFindingRow;
            _listView.selectionChanged += _ => OnSelectionChanged();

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
            _severityFilter.AddToClassList("event-leak__filter");
            _severityFilter.RegisterValueChangedCallback(evt => OnSeverityFilterChanged(evt.newValue));
            tree.Q<VisualElement>("severityFilterHost")?.Add(_severityFilter);

            _scanButton = tree.Q<Button>("scanButton");
            _scanButton.clicked += RunScan;
            _copyButton = tree.Q<Button>("copyButton");
            _clearButton = tree.Q<Button>("clearButton");
            _copyButton.clicked += CopyReport;
            _clearButton.clicked += ClearResults;
            _progressRow = tree.Q<VisualElement>("progressRow");
            _progressLabel = tree.Q<Label>("progressLabel");
            _progressFill = tree.Q<VisualElement>("progressFill");
            _cancelScanButton = tree.Q<Button>("cancelScan");
            _cancelScanButton.clicked += CancelScan;

            UpdateSummary();
            UpdateEmptyState();
            UpdateScanControls();
        }

        private void RunScan()
        {
            if (_scanning) return;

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
            scanner.Begin(scope);
            _scanner = scanner;
            _scanning = true;
            _nextProgressUiTime = 0.0;
            if (_progressRow != null) _progressRow.style.display = DisplayStyle.Flex;
            UpdateScanControls();
            UpdateScanProgressUi(true);
            EditorApplication.update += DriveScan;
        }

        private void CancelScan()
        {
            if (_scanner == null) return;
            _scanner.RequestCancel();
            if (_cancelScanButton != null) _cancelScanButton.SetEnabled(false);
        }

        private void DriveScan()
        {
            if (_scanner == null) return;

            UpdateScanProgressUi();
            if (!_scanner.Step(6.0)) return;
            FinishScan();
        }

        private void FinishScan()
        {
            EditorApplication.update -= DriveScan;
            var scanner = _scanner;
            _scanner = null;
            _scanning = false;

            if (_progressRow != null) _progressRow.style.display = DisplayStyle.None;
            UpdateScanControls();

            var result = scanner?.Result ?? new EventLeakScanResult();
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

        private void UpdateScanControls()
        {
            var idle = !_scanning;
            if (_scanButton != null) _scanButton.SetEnabled(idle);
            if (_openScenesToggle != null) _openScenesToggle.SetEnabled(idle);
            if (_selectedAssetsToggle != null) _selectedAssetsToggle.SetEnabled(idle);
            if (_allPrefabsToggle != null) _allPrefabsToggle.SetEnabled(idle);
            if (_copyButton != null) _copyButton.SetEnabled(idle);
            if (_clearButton != null) _clearButton.SetEnabled(idle);
            if (_severityFilter != null) _severityFilter.SetEnabled(idle);
            if (_cancelScanButton != null) _cancelScanButton.SetEnabled(_scanning);
        }

        private void UpdateScanProgressUi(bool force = false)
        {
            if (_scanner == null || _progressLabel == null) return;

            var now = EditorApplication.timeSinceStartup;
            if (!force && now < _nextProgressUiTime) return;
            _nextProgressUiTime = now + 0.05;

            if (_scanner.ProgressStage == 0)
            {
                _progressLabel.text = EventLeakText.L("label.event_leak.status.preparing", "Preparing scan...");
                SetProgress(0.03f);
                return;
            }

            if (_scanner.ProgressStage >= 2)
            {
                _progressLabel.text = EventLeakText.L("label.event_leak.status.validating",
                    "Checking listener methods and types...");
                SetProgress(0.9f);
                return;
            }

            var info = _scanner.ProgressInfo;
            var current = _scanner.ProgressCurrent;
            var total = _scanner.ProgressTotal;
            _progressLabel.text = string.IsNullOrEmpty(info)
                ? EventLeakText.L("label.event_leak.status.scanning_generic", "Scanning...")
                : EventLeakText.Lf("label.event_leak.status.scanning", "Scanning {0} ({1}/{2})", info, current, total);
            SetProgress(total > 0 ? (float)current / total : 0f);
        }

        private void SetProgress(float value)
        {
            if (_progressFill == null) return;
            _progressFill.style.width = Length.Percent(Mathf.Clamp01(value) * 100f);
        }

        private static VisualElement CreateFindingRow()
        {
            var row = new VisualElement();
            row.AddToClassList("event-leak-row");

            var badge = new Label { name = "severity" };
            badge.AddToClassList("event-leak-row__badge");
            row.Add(badge);

            var content = new VisualElement { name = "content" };
            content.AddToClassList("event-leak-row__content");
            row.Add(content);

            var description = new Label { name = "description" };
            description.AddToClassList("event-leak-row__description");
            content.Add(description);

            var location = new Label { name = "location" };
            location.AddToClassList("event-leak-row__location");
            content.Add(location);

            var detail = new Label { name = "detail" };
            detail.AddToClassList("event-leak-row__detail");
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
            if (_scanning) return;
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
