using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using io.github.ykysnk.Localization.Editor;
using UnityEditor;
using UnityEngine;
using UnityEngine.UIElements;
using Progress = UnityEditor.Progress;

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
        private int _progressId = -1;
        private double _nextProgressTime;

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

        private void OnDestroy()
        {
            EventLeakCache.Changed -= OnCacheChanged;
            EditorApplication.update -= DriveScan;
            if (_scanner != null) _scanner.RequestCancel();
            _scanner = null;
            _scanning = false;
            CancelEventLeakProgress();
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
            _listView.LocalizeEmptyLabel();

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

            EventLeakCache.Changed -= OnCacheChanged;
            EventLeakCache.Changed += OnCacheChanged;
            SyncFromCache();
            UpdateScanControls();
        }

        private void OnCacheChanged()
        {
            if (this == null) return;
            SyncFromCache(!_scanning);
        }

        private void SyncFromCache(bool updateStatus = true)
        {
            var result = EventLeakCache.Result;
            _result = result;
            _hasScanned = result != null;
            _allFindings.Clear();
            if (result != null) _allFindings.AddRange(result.Findings);

            RebuildVisibleFindings();
            UpdateSummary();
            UpdateEmptyState();
            if (!updateStatus || _statusLabel == null) return;

            if (result == null)
                _statusLabel.text = string.Empty;
            else if (result.Cancelled)
                _statusLabel.text = EventLeakText.L("label.event_leak.status.cancelled",
                    "Scan cancelled; partial results are shown.");
            else
                _statusLabel.text = EventLeakText.L("label.event_leak.status.done", "Scan complete.");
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
            _nextProgressTime = 0.0;
            UpdateScanControls();

            var progressTitle = EventLeakText.L(TitleKey, TitleFallback);
            var preparingText = EventLeakText.L("label.event_leak.status.preparing", "Preparing scan...");
            _progressId = Progress.Start(progressTitle, preparingText, Progress.Options.Managed);
            var progressId = _progressId;
            if (progressId >= 0)
            {
                Progress.RegisterCancelCallback(progressId, () =>
                {
                    if (_scanner == null || EditorApplication.isCompiling || EditorApplication.isUpdating)
                        return false;
                    _scanner.RequestCancel();
                    return true;
                });
            }

            UpdateEventLeakProgress(true);
            EditorApplication.update += DriveScan;
        }

        private void DriveScan()
        {
            if (_scanner == null) return;

            UpdateEventLeakProgress();
            if (!_scanner.Step(6.0)) return;
            FinishScan();
        }

        private void FinishScan()
        {
            EditorApplication.update -= DriveScan;
            var scanner = _scanner;
            _scanner = null;
            _scanning = false;

            var result = scanner?.Result ?? new EventLeakScanResult();
            FinishEventLeakProgress(result.Cancelled ? Progress.Status.Canceled : Progress.Status.Succeeded);
            UpdateScanControls();
            EventLeakCache.SetResult(result);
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
            UpdateScanningIndicator();
        }

        private void UpdateScanningIndicator()
        {
            if (!_scanning)
            {
                _listView?.SetEmptyLabelText(null);
                return;
            }

            if (_listView != null)
            {
                _listView.style.display = DisplayStyle.Flex;
                _listView.SetEmptyLabelText(EventLeakText.L("label.event_leak.status.scanning_banner",
                    "Scanning in progress — see the Unity progress bar in the bottom-right corner."));
            }

            if (_emptyLabel != null) _emptyLabel.style.display = DisplayStyle.None;
        }

        private void UpdateEventLeakProgress(bool force = false)
        {
            if (_scanner == null || _progressId < 0) return;

            var now = EditorApplication.timeSinceStartup;
            if (!force && now < _nextProgressTime) return;
            _nextProgressTime = now + 0.05;

            if (_scanner.ProgressStage == 0)
            {
                Progress.Report(_progressId, 0.03f,
                    EventLeakText.L("label.event_leak.status.preparing", "Preparing scan..."));
                return;
            }

            if (_scanner.ProgressStage >= 2)
            {
                Progress.Report(_progressId, 0.9f,
                    EventLeakText.L("label.event_leak.status.validating",
                        "Checking listener methods and types..."));
                return;
            }

            var info = _scanner.ProgressInfo;
            var current = _scanner.ProgressCurrent;
            var total = _scanner.ProgressTotal;
            var description = string.IsNullOrEmpty(info)
                ? EventLeakText.L("label.event_leak.status.scanning_generic", "Scanning...")
                : EventLeakText.Lf("label.event_leak.status.scanning", "Scanning {0} ({1}/{2})", info, current, total);
            Progress.Report(_progressId, total > 0 ? (float)current / total : 0f, description);
        }

        private void CancelEventLeakProgress()
        {
            FinishEventLeakProgress(Progress.Status.Canceled);
        }

        private void FinishEventLeakProgress(Progress.Status status)
        {
            var progressId = _progressId;
            _progressId = -1;
            if (progressId < 0) return;
            try
            {
                Progress.UnregisterCancelCallback(progressId);
            }
            catch (Exception)
            {
            }

            try
            {
                Progress.Finish(progressId, status);
            }
            catch (Exception)
            {
            }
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
            EventLeakCache.Clear();
            SyncFromCache();
            if (_statusLabel != null) _statusLabel.text = string.Empty;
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
            if (_scanning)
            {
                _listView.style.display = DisplayStyle.Flex;
                UpdateScanningIndicator();
                return;
            }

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
