using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Text;
using io.github.ykysnk.Localization.Editor;
using io.github.ykysnk.utils;
using UnityEditor;
using UnityEngine;
using UnityEngine.Profiling;
using UnityEngine.SceneManagement;
using UnityEngine.UIElements;

namespace io.github.ykysnk.ykyToolkit.Editor
{
    /// <summary>
    ///     Performance diagnostics window with three tabs: live editor overview including a main-thread stall monitor,
    ///     a scene complexity analyzer and a project asset bloat scan. Heavy scans only run when the user presses the
    ///     scan button and can be cancelled.
    /// </summary>
    internal sealed class PerformanceDiagnosticsWindow : EditorWindow
    {
        private const string ThemePath = "Packages/io.github.ykysnk.yky-toolkit/Editor/YkyToolkitTheme.uss";
        private const string TitleKey = "label.performance.window.title";
        private const string TitleFallback = "Performance Diagnostics";
        private const long Megabyte = 1024L * 1024L;
        private const long RefreshIntervalMs = 250;

        private static readonly Color NormalColor = new(0.34f, 0.78f, 0.48f);
        private static readonly Color WarningColor = new(0.94f, 0.65f, 0.20f);
        private static readonly Color CriticalColor = new(0.97f, 0.36f, 0.36f);
        private static readonly Color InfoColor = new(0.72f, 0.78f, 0.86f);
        private static readonly Color MutedColor = new(0.58f, 0.62f, 0.70f);
        private static readonly Color BodyTextColor = new(0.80f, 0.82f, 0.86f, 1f);
        private static readonly Color DetailTextColor = new(0.72f, 0.76f, 0.82f, 1f);
        private static readonly Color PathTextColor = new(0.58f, 0.62f, 0.70f, 1f);
        private static readonly Color RowBorderColor = new(128f / 255f, 128f / 255f, 128f / 255f, 0.22f);

        private static readonly string[] ProjectCategoryKeys =
        {
            "label.performance.project.cat.scripts",
            "label.performance.project.cat.prefabs",
            "label.performance.project.cat.materials",
            "label.performance.project.cat.textures",
            "label.performance.project.cat.models",
            "label.performance.project.cat.animations",
            "label.performance.project.cat.scenes",
            "label.performance.project.cat.shaders",
            "label.performance.project.cat.audio",
            "label.performance.project.cat.fonts",
            "label.performance.project.cat.other"
        };

        private static readonly string[] ProjectCategoryFallbacks =
        {
            "Scripts (.cs)",
            "Prefabs",
            "Materials",
            "Textures",
            "Models / meshes",
            "Animations / controllers",
            "Scenes",
            "Shaders",
            "Audio",
            "Fonts",
            "Other assets"
        };

        private readonly List<Button> _tabButtons = new();
        private readonly List<VisualElement> _tabPages = new();

        // Live overview.
        private Process? _process;
        private double _lastCpuCheckTime;
        private double _lastCpuTimeMs;
        private long _lastGc0;
        private double _lastGcSampleTime;
        private MetricBinding? _cpuMetric;
        private MetricBinding? _workingSetMetric;
        private MetricBinding? _privateMetric;
        private MetricBinding? _monoMetric;
        private MetricBinding? _reservedMetric;
        private MetricBinding? _allocatedMetric;
        private MetricBinding? _gcMetric;
        private MetricBinding? _stateMetric;
        private MetricBinding? _sceneMetric;

        // Stall monitor controls.
        private List<string> _stallThresholdChoices = new();
        private Label? _stallStatusLabel;
        private Label? _stallStatsLabel;
        private Label? _stallEmptyLabel;
        private ScrollView? _stallScroll;
        private int _stallLastVersion = -1;

        // Scene tab.
        private PopupField<string>? _sceneScopePopup;
        private List<string> _sceneScopeChoices = new();
        private Label? _sceneStatusLabel;
        private Label? _sceneSummaryLabel;
        private VisualElement? _sceneAdviceContainer;
        private ListView? _sceneListView;
        private Label? _sceneListEmptyLabel;
        private readonly List<Button> _sceneListTabButtons = new();
        private readonly List<SceneRankRow> _visibleSceneRows = new();
        private readonly List<SceneRankRow>[] _sceneRowSets =
        {
            new List<SceneRankRow>(),
            new List<SceneRankRow>(),
            new List<SceneRankRow>()
        };
        private int _sceneListTabIndex;
        private SceneComplexityResult? _sceneResult;

        // Project tab.
        private Label? _projectStatusLabel;
        private Label? _projectSummaryLabel;
        private ListView? _projectListView;
        private Label? _projectListEmptyLabel;
        private readonly List<Button> _projectListTabButtons = new();
        private readonly List<ProjectAssetRankRow> _visibleProjectRows = new();
        private int _projectListTabIndex;
        private ProjectAssetScanResult? _projectResult;

        private bool _scanning;

        private void CreateGUI()
        {
            rootVisualElement.Clear();
            titleContent = ToolkitIcons.Content(PerformanceText.L(TitleKey, TitleFallback), "resource-monitor");
            // Make sure the localization assets are loaded before the C#-built labels ask for their strings.
            rootVisualElement.UILocalize(false);

            DisposeProcess();
            try
            {
                _process = Process.GetCurrentProcess();
            }
            catch (Exception)
            {
                _process = null;
            }

            _tabButtons.Clear();
            _tabPages.Clear();
            _sceneListTabButtons.Clear();
            _projectListTabButtons.Clear();
            _sceneResult = null;
            _projectResult = null;
            _visibleSceneRows.Clear();
            foreach (var set in _sceneRowSets) set.Clear();
            _visibleProjectRows.Clear();
            _sceneListTabIndex = 0;
            _projectListTabIndex = 0;
            _stallLastVersion = -1;
            _scanning = false;

            var root = new VisualElement();
            root.AddToClassList("root");
            var theme = AssetDatabase.LoadAssetAtPath<StyleSheet>(ThemePath);
            if (theme != null) root.styleSheets.Add(theme);
            YkyTheme.Apply(root);
            rootVisualElement.Add(root);

            var header = new VisualElement();
            header.AddToClassList("yky-row");
            header.style.marginBottom = 6f;
            var title = new Label(PerformanceText.L(TitleKey, TitleFallback));
            title.style.fontSize = 14f;
            title.style.unityFontStyleAndWeight = FontStyle.Bold;
            title.style.marginLeft = 2f;
            header.Add(title);
            root.Add(header);

            var tabBar = new VisualElement();
            tabBar.AddToClassList("yky-toolbar");
            tabBar.style.marginBottom = 4f;
            AddTabButton(tabBar, 0, "label.performance.tab.overview", "Overview");
            AddTabButton(tabBar, 1, "label.performance.tab.scenes", "Scene Complexity");
            AddTabButton(tabBar, 2, "label.performance.tab.projects", "Project Assets");
            root.Add(tabBar);

            var tabContent = new VisualElement();
            tabContent.style.flexGrow = 1f;
            tabContent.style.minHeight = 0f;
            root.Add(tabContent);

            var overview = BuildOverviewTab();
            var scenes = BuildSceneTab();
            var projects = BuildProjectTab();
            _tabPages.Add(overview);
            _tabPages.Add(scenes);
            _tabPages.Add(projects);
            foreach (var page in _tabPages) tabContent.Add(page);
            SelectTab(0);

            ResetLiveSamples();
            UpdateLive();
            UpdateStallState(true);

            rootVisualElement.schedule.Execute(UpdateLive).Every(RefreshIntervalMs);
        }

        private void OnDestroy() => DisposeProcess();

        private void DisposeProcess()
        {
            if (_process == null) return;
            try
            {
                _process.Dispose();
            }
            catch (Exception)
            {
                // Ignore a process handle that is already gone.
            }

            _process = null;
        }

        private void AddTabButton(VisualElement parent, int index, string key, string fallback)
        {
            var button = new Button(() => SelectTab(index))
            {
                text = PerformanceText.L(key, fallback)
            };
            button.style.minWidth = 110f;
            button.style.marginRight = 4f;
            _tabButtons.Add(button);
            parent.Add(button);
        }

        private void SelectTab(int index)
        {
            for (var i = 0; i < _tabPages.Count; i++)
                _tabPages[i].style.display = i == index ? DisplayStyle.Flex : DisplayStyle.None;

            for (var i = 0; i < _tabButtons.Count; i++)
            {
                if (i == index)
                    _tabButtons[i].AddToClassList("yky-button--primary");
                else
                    _tabButtons[i].RemoveFromClassList("yky-button--primary");
            }
        }

        // ------------------------------------------------------------------ overview

        private VisualElement BuildOverviewTab()
        {
            var scroll = new ScrollView();
            scroll.AddToClassList("yky-scroll");
            scroll.style.flexGrow = 1f;
            scroll.style.minHeight = 0f;

            var liveCard = new VisualElement();
            liveCard.AddToClassList("yky-card");
            var liveTitle = new Label(PerformanceText.L("label.performance.live.title", "Live Editor Overview"));
            liveTitle.AddToClassList("yky-section");
            liveTitle.style.marginTop = 0f;
            liveCard.Add(liveTitle);
            var liveHint = new Label(PerformanceText.L("label.performance.live.hint",
                "Refreshes every 250 ms. Memory values come from the Unity Profiler and the editor process."));
            liveHint.AddToClassList("yky-hint");
            liveHint.style.marginBottom = 6f;
            liveCard.Add(liveHint);

            _cpuMetric = CreateMetric(liveCard,
                PerformanceText.L("label.performance.live.metric.cpu", "CPU usage"),
                PerformanceText.L("label.performance.live.metric.cpu.tip",
                    "Editor process CPU time over the last refresh interval, divided by all logical cores."));
            _workingSetMetric = CreateMetric(liveCard,
                PerformanceText.L("label.performance.live.metric.working_set", "Working set"),
                PerformanceText.L("label.performance.live.metric.working_set.tip",
                    "Operating system working set of the Unity Editor process. Shows n/a when the counter is unavailable."));
            _privateMetric = CreateMetric(liveCard,
                PerformanceText.L("label.performance.live.metric.private_memory", "Private memory"),
                PerformanceText.L("label.performance.live.metric.private_memory.tip",
                    "Private bytes committed by the Unity Editor process."));
            _monoMetric = CreateMetric(liveCard,
                PerformanceText.L("label.performance.live.metric.mono", "Mono used / heap"),
                PerformanceText.L("label.performance.live.metric.mono.tip",
                    "Managed heap in use divided by the managed heap size."));
            _reservedMetric = CreateMetric(liveCard,
                PerformanceText.L("label.performance.live.metric.reserved", "Reserved memory"),
                PerformanceText.L("label.performance.live.metric.reserved.tip",
                    "Native memory Unity has reserved, compared with total system memory."));
            _allocatedMetric = CreateMetric(liveCard,
                PerformanceText.L("label.performance.live.metric.allocated", "Allocated memory"),
                PerformanceText.L("label.performance.live.metric.allocated.tip",
                    "Native memory Unity is using divided by the memory it has reserved."));
            _gcMetric = CreateMetric(liveCard,
                PerformanceText.L("label.performance.live.metric.gc", "GC collections"),
                PerformanceText.L("label.performance.live.metric.gc.tip",
                    "Cumulative GC.CollectionCount for generations 0, 1 and 2; the Gen0 rate is per second since the last refresh."));
            _stateMetric = CreateMetric(liveCard,
                PerformanceText.L("label.performance.live.metric.state", "Editor state"),
                PerformanceText.L("label.performance.live.metric.state.tip",
                    "Current editor activity: compiling, importing, building, play mode or idle."));
            _sceneMetric = CreateMetric(liveCard,
                PerformanceText.L("label.performance.live.metric.scene", "Active scene"),
                PerformanceText.L("label.performance.live.metric.scene.tip",
                    "Name, root count and loaded scene count of the active scene. Object totals are collected only by the scene scan."));
            scroll.Add(liveCard);

            scroll.Add(BuildStallCard());
            scroll.Add(BuildHelpCard());
            return scroll;
        }

        private static MetricBinding CreateMetric(VisualElement parent, string nameText, string tooltip)
        {
            var metric = new VisualElement();
            metric.style.marginTop = 2f;
            metric.style.marginBottom = 6f;
            metric.tooltip = tooltip;

            var head = new VisualElement();
            head.style.flexDirection = FlexDirection.Row;
            head.style.alignItems = Align.Center;

            var name = new Label(nameText);
            name.style.fontSize = 11f;
            name.style.color = new Color(0.67f, 0.71f, 0.76f, 1f);
            name.style.flexGrow = 1f;
            head.Add(name);

            var value = new Label("-");
            value.style.fontSize = 11f;
            value.style.unityFontStyleAndWeight = FontStyle.Bold;
            value.style.unityTextAlign = TextAnchor.MiddleRight;
            head.Add(value);
            metric.Add(head);

            var meter = new VisualElement();
            meter.style.height = 5f;
            meter.style.marginTop = 4f;
            meter.style.backgroundColor = new Color(0.5f, 0.5f, 0.5f, 0.22f);
            meter.style.borderTopLeftRadius = 3f;
            meter.style.borderTopRightRadius = 3f;
            meter.style.borderBottomLeftRadius = 3f;
            meter.style.borderBottomRightRadius = 3f;

            var fill = new VisualElement();
            fill.style.height = Length.Percent(100f);
            fill.style.width = Length.Percent(0f);
            fill.style.backgroundColor = NormalColor;
            fill.style.borderTopLeftRadius = 3f;
            fill.style.borderTopRightRadius = 3f;
            fill.style.borderBottomLeftRadius = 3f;
            fill.style.borderBottomRightRadius = 3f;
            meter.Add(fill);
            metric.Add(meter);

            parent.Add(metric);
            return new MetricBinding(value, meter, fill);
        }

        private static void SetMetric(MetricBinding? metric, string text, Color color, double ratio = -1.0)
        {
            if (metric == null) return;

            metric.Value.text = text;
            metric.Value.style.color = color;

            if (ratio < 0.0)
            {
                metric.Meter.style.display = DisplayStyle.None;
                return;
            }

            metric.Meter.style.display = DisplayStyle.Flex;
            metric.Fill.style.width = Length.Percent(Mathf.Clamp01((float)ratio) * 100f);
            metric.Fill.style.backgroundColor = color;
        }

        private VisualElement BuildStallCard()
        {
            var card = new VisualElement();
            card.AddToClassList("yky-card");

            var title = new Label(PerformanceText.L("label.performance.stall.title", "Main-Thread Stall Monitor"));
            title.AddToClassList("yky-section");
            title.style.marginTop = 0f;
            card.Add(title);

            var hint = new Label(PerformanceText.L("label.performance.stall.hint",
                "Measures gaps between EditorApplication.update ticks with a stopwatch. It shows when and how long the editor stalled, not which plugin or asset caused it; use the Unity Profiler to attribute a stall. Editor sleep, window focus loss and script/domain reloads also affect gaps, and history resets on a domain reload."));
            hint.AddToClassList("yky-hint");
            hint.style.whiteSpace = WhiteSpace.Normal;
            hint.style.marginBottom = 6f;
            card.Add(hint);

            var controls = new VisualElement();
            controls.AddToClassList("yky-toolbar");

            var stallToggle = new Toggle(PerformanceText.L("label.performance.stall.toggle", "Monitor enabled"))
            {
                value = MainThreadStallMonitor.Enabled
            };
            stallToggle.style.marginRight = 14f;
            stallToggle.RegisterValueChangedCallback(evt =>
            {
                MainThreadStallMonitor.SetEnabled(evt.newValue);
                _stallLastVersion = -1;
                UpdateStallState(true);
            });
            controls.Add(stallToggle);

            _stallThresholdChoices = new List<string>();
            foreach (var option in MainThreadStallMonitor.ThresholdOptions)
                _stallThresholdChoices.Add(PerformanceText.Lf("label.performance.stall.threshold_option",
                    "{0} ms", option));

            var thresholdPopup = new PopupField<string>(
                PerformanceText.L("label.performance.stall.threshold", "Gap threshold"),
                _stallThresholdChoices, ThresholdIndex(MainThreadStallMonitor.ThresholdMs));
            thresholdPopup.style.marginTop = 0f;
            thresholdPopup.style.marginBottom = 0f;
            thresholdPopup.style.marginLeft = 4f;
            thresholdPopup.style.marginRight = 10f;
            thresholdPopup.style.minWidth = 250f;
            thresholdPopup.RegisterValueChangedCallback(evt =>
            {
                var index = _stallThresholdChoices.IndexOf(evt.newValue);
                if (index < 0) return;
                MainThreadStallMonitor.SetThreshold(MainThreadStallMonitor.ThresholdOptions[index]);
                _stallLastVersion = -1;
                UpdateStallState(true);
            });
            controls.Add(thresholdPopup);

            var clearButton = new Button(() =>
            {
                MainThreadStallMonitor.Clear();
                _stallLastVersion = -1;
                UpdateStallState(true);
            })
            {
                text = PerformanceText.L("label.performance.stall.clear", "Clear Spikes")
            };
            controls.Add(clearButton);
            card.Add(controls);

            _stallStatusLabel = new Label(string.Empty);
            _stallStatusLabel.style.fontSize = 11f;
            _stallStatusLabel.style.unityFontStyleAndWeight = FontStyle.Bold;
            _stallStatusLabel.style.marginTop = 4f;
            _stallStatusLabel.style.marginBottom = 2f;
            card.Add(_stallStatusLabel);

            _stallStatsLabel = new Label(string.Empty);
            _stallStatsLabel.AddToClassList("yky-hint");
            _stallStatsLabel.style.marginBottom = 6f;
            card.Add(_stallStatsLabel);

            var recentTitle = new Label(PerformanceText.L("label.performance.stall.recent",
                "Recent Stalls (newest first)"));
            recentTitle.style.fontSize = 10f;
            recentTitle.style.unityFontStyleAndWeight = FontStyle.Bold;
            recentTitle.style.marginBottom = 3f;
            card.Add(recentTitle);

            _stallScroll = new ScrollView();
            _stallScroll.style.height = 180f;
            _stallScroll.style.minHeight = 100f;
            _stallScroll.style.backgroundColor = new Color(0.5f, 0.5f, 0.5f, 0.06f);
            _stallScroll.style.borderTopWidth = 1f;
            _stallScroll.style.borderBottomWidth = 1f;
            _stallScroll.style.borderLeftWidth = 1f;
            _stallScroll.style.borderRightWidth = 1f;
            _stallScroll.style.borderTopColor = RowBorderColor;
            _stallScroll.style.borderBottomColor = RowBorderColor;
            _stallScroll.style.borderLeftColor = RowBorderColor;
            _stallScroll.style.borderRightColor = RowBorderColor;
            card.Add(_stallScroll);

            _stallEmptyLabel = new Label(PerformanceText.L("label.performance.stall.empty",
                "No gaps at or above the threshold have been recorded yet."));
            _stallEmptyLabel.AddToClassList("yky-list-empty");
            _stallEmptyLabel.style.whiteSpace = WhiteSpace.Normal;
            card.Add(_stallEmptyLabel);

            return card;
        }

        private VisualElement BuildHelpCard()
        {
            var help = new Foldout
            {
                text = PerformanceText.L("label.performance.help.title", "How to use / What to look for"),
                value = false
            };
            var body = new VisualElement();
            body.style.marginTop = 4f;
            AddHelpParagraph(body, "label.performance.help.intro",
                "Use this window when the editor feels slow: check the live overview and stalls first, then scan the open scenes and the project assets. Every heavy scan runs only when you press its button, shows a cancelable progress bar and can be copied as a text report.");
            AddHelpParagraph(body, "label.performance.help.overview",
                "Overview: CPU, working set, managed heap, GC counts and editor state refresh every 250 ms. A rising Mono heap or reserved memory with slow GC activity suggests managed allocations or domain reload churn.");
            AddHelpParagraph(body, "label.performance.help.stalls",
                "Stalls: gaps between editor update ticks show when the main thread froze. Gaps tagged Compiling or Importing point at script compilation, domain reloads or asset imports; gaps tagged Idle with a large duration often come from window focus loss, a dialog or a long editor operation. Enable the Unity Profiler (and Deep Profile only if needed) to see which calls caused a stall.");
            AddHelpParagraph(body, "label.performance.help.scenes",
                "Scene Complexity: scans loaded scenes without changing them. Huge hierarchies (thousands of GameObjects), many SkinnedMeshRenderers or Animators, deep transform trees and heavy material/texture counts make scene editing, avatar building and VRChat uploads slow. Click Heavy Roots to find oversized outfit or clothing roots, and Heaviest GameObjects or Subtrees to find groups that can be disabled, split or removed.");
            AddHelpParagraph(body, "label.performance.help.project",
                "Project Assets: counts scripts, prefabs, materials, textures, models, animations, shaders and audio separately for Assets/ and Packages/, and ranks the largest files and folders for each source. Oversized textures or models and duplicate packages bloat import time, memory and upload size.");
            AddHelpParagraph(body, "label.performance.help.vrchat",
                "For VRChat avatars: reduce SkinnedMeshRenderers by merging outfits, cut unused blendshapes and materials, avoid one Animator per accessory, hide unused clothing groups, compress oversized textures and remove unused assets from the project. The scene triangles and memory values are load estimates, not runtime VRChat performance guarantees.");
            AddHelpParagraph(body, "label.performance.help.limits",
                "Limits: mesh counts are unique shared meshes referenced by MeshFilters and SkinnedMeshRenderers; triangles assume triangle topology. Material textures are counted from texture properties of unique materials. Files and folders are measured on disk and exclude .meta files. The stall monitor cannot attribute a stall to a specific plugin or asset and its history resets on a domain reload.");
            help.Add(body);
            return help;
        }

        private static void AddHelpParagraph(VisualElement parent, string key, string fallback)
        {
            var label = new Label(PerformanceText.L(key, fallback));
            label.AddToClassList("yky-hint");
            label.style.whiteSpace = WhiteSpace.Normal;
            label.style.fontSize = 10f;
            label.style.marginBottom = 4f;
            parent.Add(label);
        }

        private void ResetLiveSamples()
        {
            _lastCpuCheckTime = EditorApplication.timeSinceStartup;
            _lastCpuTimeMs = 0.0;
            if (_process != null)
            {
                try
                {
                    _process.Refresh();
                    _lastCpuTimeMs = _process.TotalProcessorTime.TotalMilliseconds;
                }
                catch (Exception)
                {
                    // CPU sampling will report n/a when the process counters are unavailable.
                }
            }

            _lastGcSampleTime = EditorApplication.timeSinceStartup;
            _lastGc0 = GC.CollectionCount(0);
        }

        private void UpdateLive()
        {
            if (rootVisualElement.panel == null || _cpuMetric == null) return;

            try
            {
                SampleProcess(out var cpuPercent, out var workingSetMb, out var privateMb, out var processOk);
                var systemMemoryMb = (long)SystemInfo.systemMemorySize;

                if (processOk)
                {
                    var cpuColor = cpuPercent >= 80.0 ? CriticalColor : cpuPercent >= 50.0 ? WarningColor : NormalColor;
                    SetMetric(_cpuMetric,
                        PerformanceText.Lf("label.performance.live.value.cpu", "{0}%",
                            cpuPercent.ToString("0", CultureInfo.InvariantCulture)), cpuColor, cpuPercent / 100.0);

                    if (workingSetMb > 0)
                    {
                        var ratio = systemMemoryMb > 0 ? (double)workingSetMb / systemMemoryMb : -1.0;
                        var suffix = systemMemoryMb > 0
                            ? PerformanceText.Lf("label.performance.live.value.working_set_total", " / {0} MB",
                                N(systemMemoryMb))
                            : string.Empty;
                        var color = ratio >= 0.8 ? CriticalColor : ratio >= 0.6 ? WarningColor : NormalColor;
                        SetMetric(_workingSetMetric,
                            PerformanceText.Lf("label.performance.live.value.working_set", "{0} MB{1}",
                                N(workingSetMb), suffix), ratio >= 0.0 ? color : InfoColor, ratio);
                    }
                    else
                    {
                        SetMetric(_workingSetMetric,
                            PerformanceText.L("label.performance.live.value.na", "n/a"), MutedColor);
                    }

                    SetMetric(_privateMetric,
                        privateMb > 0
                            ? PerformanceText.Lf("label.performance.live.value.private", "{0} MB", N(privateMb))
                            : PerformanceText.L("label.performance.live.value.na", "n/a"), InfoColor);
                }
                else
                {
                    var na = PerformanceText.L("label.performance.live.value.na", "n/a");
                    SetMetric(_cpuMetric, na, MutedColor);
                    SetMetric(_workingSetMetric, na, MutedColor);
                    SetMetric(_privateMetric, na, MutedColor);
                }

                var monoUsedMb = Profiler.GetMonoUsedSizeLong() / Megabyte;
                var monoHeapMb = Profiler.GetMonoHeapSizeLong() / Megabyte;
                var monoRatio = monoHeapMb > 0 ? (double)monoUsedMb / monoHeapMb : -1.0;
                var monoColor = monoRatio >= 0.8 ? CriticalColor : monoRatio >= 0.6 ? WarningColor : NormalColor;
                SetMetric(_monoMetric,
                    PerformanceText.Lf("label.performance.live.value.mono", "{0} MB / {1} MB", N(monoUsedMb),
                        N(monoHeapMb)), monoColor, monoRatio);

                var reservedMb = Profiler.GetTotalReservedMemoryLong() / Megabyte;
                var allocatedMb = Profiler.GetTotalAllocatedMemoryLong() / Megabyte;
                var reservedRatio = systemMemoryMb > 0 ? (double)reservedMb / systemMemoryMb : -1.0;
                var reservedColor = reservedRatio >= 0.8 ? CriticalColor
                    : reservedRatio >= 0.6 ? WarningColor : NormalColor;
                SetMetric(_reservedMetric,
                    PerformanceText.Lf("label.performance.live.value.reserved", "{0} MB / {1} MB", N(reservedMb),
                        N(systemMemoryMb)), reservedRatio >= 0.0 ? reservedColor : InfoColor, reservedRatio);

                var allocatedRatio = reservedMb > 0 ? (double)allocatedMb / reservedMb : -1.0;
                var allocatedColor = allocatedRatio >= 0.8 ? CriticalColor
                    : allocatedRatio >= 0.6 ? WarningColor : NormalColor;
                SetMetric(_allocatedMetric,
                    PerformanceText.Lf("label.performance.live.value.allocated", "{0} MB / {1} MB",
                        N(allocatedMb), N(reservedMb)), allocatedColor, allocatedRatio);

                var gc0 = (long)GC.CollectionCount(0);
                var gc1 = (long)GC.CollectionCount(1);
                var gc2 = (long)GC.CollectionCount(2);
                var now = EditorApplication.timeSinceStartup;
                var gcElapsed = now - _lastGcSampleTime;
                double gen0Rate = 0.0;
                if (gcElapsed >= 0.05)
                {
                    gen0Rate = Math.Max(0.0, (gc0 - _lastGc0) / gcElapsed);
                    _lastGc0 = gc0;
                    _lastGcSampleTime = now;
                }

                SetMetric(_gcMetric,
                    PerformanceText.Lf("label.performance.live.value.gc",
                        "Gen0: {0} (+{1}/s)  |  Gen1: {2}  |  Gen2: {3}", N(gc0),
                        gen0Rate.ToString("0", CultureInfo.InvariantCulture), N(gc1), N(gc2)), InfoColor);

                SetMetric(_stateMetric, CurrentEditorStateText(), InfoColor);
                SetMetric(_sceneMetric, CurrentSceneText(), InfoColor);
            }
            catch (Exception)
            {
                // Live metrics must never break the window; leave the last values on screen.
            }

            UpdateStallState(false);
        }

        private static string CurrentEditorStateText()
        {
            if (EditorApplication.isCompiling)
                return PerformanceText.L("label.performance.live.state.compiling", "Compiling / reloading scripts");
            if (BuildPipeline.isBuildingPlayer)
                return PerformanceText.L("label.performance.live.state.building", "Building player");
            if (EditorApplication.isUpdating)
                return PerformanceText.L("label.performance.live.state.updating", "Importing / updating assets");
            if (EditorApplication.isPlaying)
            {
                return EditorApplication.isPaused
                    ? PerformanceText.L("label.performance.live.state.paused", "Play mode (paused)")
                    : PerformanceText.L("label.performance.live.state.playing", "Play mode");
            }

            return PerformanceText.L("label.performance.live.state.idle", "Idle");
        }

        private static string CurrentSceneText()
        {
            try
            {
                var scene = SceneManager.GetActiveScene();
                if (scene.IsValid() && scene.isLoaded)
                {
                    var name = string.IsNullOrEmpty(scene.name)
                        ? PerformanceText.L("label.performance.scene.untitled", "(untitled)")
                        : scene.name;
                    return PerformanceText.Lf("label.performance.live.scene.value",
                        "{0}  |  {1} roots  |  {2} loaded scene(s)", name, N(scene.rootCount),
                        N(SceneManager.sceneCount));
                }
            }
            catch (Exception)
            {
                // Fall through to the unavailable label.
            }

            return PerformanceText.L("label.performance.live.value.na", "n/a");
        }

        private void SampleProcess(out double cpuPercent, out long workingSetMb, out long privateMb, out bool ok)
        {
            cpuPercent = 0.0;
            workingSetMb = 0;
            privateMb = 0;
            ok = false;
            if (_process == null) return;

            try
            {
                _process.Refresh();
                var currentCpu = _process.TotalProcessorTime.TotalMilliseconds;
                var currentTime = EditorApplication.timeSinceStartup;
                var cpuDelta = currentCpu - _lastCpuTimeMs;
                var timeDelta = (currentTime - _lastCpuCheckTime) * 1000.0;
                if (timeDelta > 0.0)
                    cpuPercent = Math.Max(0.0, cpuDelta / timeDelta * 100.0 / Environment.ProcessorCount);

                _lastCpuTimeMs = currentCpu;
                _lastCpuCheckTime = currentTime;

                var workingSet = _process.WorkingSet64;
                var privateBytes = _process.PrivateMemorySize64;
                workingSetMb = workingSet > 0 ? workingSet / Megabyte : 0;
                privateMb = privateBytes > 0 ? privateBytes / Megabyte : 0;
                ok = true;
            }
            catch (Exception)
            {
                ok = false;
            }
        }

        private static int ThresholdIndex(double thresholdMs)
        {
            var bestIndex = 0;
            var bestDistance = double.MaxValue;
            for (var i = 0; i < MainThreadStallMonitor.ThresholdOptions.Length; i++)
            {
                var distance = Math.Abs(MainThreadStallMonitor.ThresholdOptions[i] - thresholdMs);
                if (distance >= bestDistance) continue;
                bestDistance = distance;
                bestIndex = i;
            }

            return bestIndex;
        }

        private void UpdateStallState(bool force)
        {
            if (_stallStatusLabel == null || _stallStatsLabel == null) return;

            var thresholdText = MainThreadStallMonitor.ThresholdMs.ToString("0", CultureInfo.InvariantCulture);
            _stallStatusLabel.text = MainThreadStallMonitor.Enabled
                ? PerformanceText.Lf("label.performance.stall.status.running",
                    "Monitoring: ON  |  showing gaps >= {0} ms", thresholdText)
                : PerformanceText.Lf("label.performance.stall.status.paused",
                    "Monitoring: PAUSED  |  showing gaps >= {0} ms", thresholdText);
            _stallStatusLabel.style.color = MainThreadStallMonitor.Enabled ? NormalColor : MutedColor;

            _stallStatsLabel.text = PerformanceText.Lf("label.performance.stall.stats",
                "Recorded: {0}  |  >100 ms: {1}  |  >250 ms: {2}  |  >500 ms: {3}  |  max: {4} ms  |  avg: {5} ms",
                N(MainThreadStallMonitor.TotalRecorded), N(MainThreadStallMonitor.Count100),
                N(MainThreadStallMonitor.Count250), N(MainThreadStallMonitor.Count500),
                MainThreadStallMonitor.MaxMs.ToString("0.0", CultureInfo.InvariantCulture),
                MainThreadStallMonitor.AverageMs.ToString("0.0", CultureInfo.InvariantCulture));

            var version = MainThreadStallMonitor.Version;
            if (!force && version == _stallLastVersion) return;

            _stallLastVersion = version;
            RebuildStallRows();
        }

        private void RebuildStallRows()
        {
            if (_stallScroll == null || _stallEmptyLabel == null) return;

            _stallScroll.Clear();
            var spikes = MainThreadStallMonitor.Spikes;
            var threshold = MainThreadStallMonitor.ThresholdMs;
            var shown = 0;

            for (var i = spikes.Count - 1; i >= 0; i--)
            {
                var spike = spikes[i];
                if (spike.DurationMs < threshold) continue;

                var tags = new List<string>();
                if (spike.Compiling) tags.Add(PerformanceText.L("label.performance.stall.tag.compiling", "Compiling"));
                if (spike.Updating) tags.Add(PerformanceText.L("label.performance.stall.tag.updating", "Importing"));
                if (spike.Building) tags.Add(PerformanceText.L("label.performance.stall.tag.building", "Building"));
                if (spike.Playing) tags.Add(PerformanceText.L("label.performance.stall.tag.playing", "Play mode"));
                if (tags.Count == 0) tags.Add(PerformanceText.L("label.performance.stall.tag.idle", "Idle"));

                var row = new Label(PerformanceText.Lf("label.performance.stall.row",
                    "{0}  |  {1} ms  |  {2}",
                    spike.Time.ToString("HH:mm:ss.fff", CultureInfo.InvariantCulture),
                    spike.DurationMs.ToString("0", CultureInfo.InvariantCulture),
                    string.Join(", ", tags)));
                row.style.fontSize = 10f;
                row.style.paddingLeft = 6f;
                row.style.paddingRight = 6f;
                row.style.paddingTop = 3f;
                row.style.paddingBottom = 3f;
                row.style.borderBottomWidth = 1f;
                row.style.borderBottomColor = RowBorderColor;
                row.style.color = spike.DurationMs >= 500.0 ? CriticalColor
                    : spike.DurationMs >= 250.0 ? WarningColor : InfoColor;
                _stallScroll.Add(row);
                shown++;
            }

            _stallScroll.style.display = shown > 0 ? DisplayStyle.Flex : DisplayStyle.None;
            _stallEmptyLabel.style.display = shown > 0 ? DisplayStyle.None : DisplayStyle.Flex;
        }

        // ------------------------------------------------------------------ scene tab

        private VisualElement BuildSceneTab()
        {
            var tab = new VisualElement();
            tab.style.flexGrow = 1f;
            tab.style.minHeight = 0f;
            tab.style.flexDirection = FlexDirection.Column;

            var toolbar = new VisualElement();
            toolbar.AddToClassList("yky-toolbar");

            _sceneScopeChoices = new List<string>
            {
                PerformanceText.L("label.performance.scene.scope.active", "Active scene"),
                PerformanceText.L("label.performance.scene.scope.all", "All open scenes")
            };
            _sceneScopePopup = new PopupField<string>(string.Empty, _sceneScopeChoices, 0);
            _sceneScopePopup.style.marginTop = 0f;
            _sceneScopePopup.style.marginBottom = 0f;
            _sceneScopePopup.style.marginLeft = 0f;
            _sceneScopePopup.style.marginRight = 8f;
            _sceneScopePopup.style.minWidth = 170f;
            toolbar.Add(_sceneScopePopup);

            var scanButton = new Button(RunSceneScan)
            {
                text = PerformanceText.L("label.performance.scene.action.scan", "Scan Open Scenes")
            };
            scanButton.AddToClassList("yky-button--primary");
            toolbar.Add(scanButton);

            var copyButton = new Button(CopySceneReport)
            {
                text = PerformanceText.L("label.performance.action.copy_report", "Copy Report")
            };
            copyButton.AddToClassList("yky-button--icon");
            copyButton.AddToClassList("yky-button--copy");
            toolbar.Add(copyButton);

            var clearButton = new Button(ClearSceneResults)
            {
                text = PerformanceText.L("label.performance.action.clear", "Clear")
            };
            toolbar.Add(clearButton);
            tab.Add(toolbar);

            _sceneStatusLabel = new Label(string.Empty);
            _sceneStatusLabel.AddToClassList("yky-hint");
            _sceneStatusLabel.style.marginLeft = 2f;
            _sceneStatusLabel.style.marginBottom = 4f;
            tab.Add(_sceneStatusLabel);

            var columns = new VisualElement();
            columns.AddToClassList("yky-columns");
            columns.style.flexGrow = 1f;
            columns.style.minHeight = 0f;

            var left = new VisualElement();
            left.AddToClassList("yky-column");
            left.style.flexGrow = 42f;
            left.style.marginLeft = 0f;

            var leftScroll = new ScrollView();
            leftScroll.AddToClassList("yky-scroll");

            var summaryCard = new VisualElement();
            summaryCard.AddToClassList("yky-card");
            var summaryTitle = new Label(PerformanceText.L("label.performance.scene.summary.title", "Scene Summary"));
            summaryTitle.AddToClassList("yky-section");
            summaryTitle.style.marginTop = 0f;
            summaryCard.Add(summaryTitle);
            _sceneSummaryLabel = new Label(PerformanceText.L("label.performance.scene.summary.initial",
                "No scene scan yet. Choose a scope and press Scan Open Scenes."));
            _sceneSummaryLabel.style.fontSize = 11f;
            _sceneSummaryLabel.style.whiteSpace = WhiteSpace.Normal;
            _sceneSummaryLabel.style.marginBottom = 6f;
            summaryCard.Add(_sceneSummaryLabel);
            var scoreHint = new Label(PerformanceText.L("label.performance.scene.advice.score_hint",
                "Score = objects + components + renderers x5 + skinned x10 + triangles/1000 (roots add materials x2). Higher is heavier."));
            scoreHint.AddToClassList("yky-hint");
            scoreHint.style.whiteSpace = WhiteSpace.Normal;
            summaryCard.Add(scoreHint);
            leftScroll.Add(summaryCard);

            var adviceCard = new VisualElement();
            adviceCard.AddToClassList("yky-card");
            var adviceTitle = new Label(PerformanceText.L("label.performance.scene.advice.title", "Hints & Thresholds"));
            adviceTitle.AddToClassList("yky-section");
            adviceTitle.style.marginTop = 0f;
            adviceCard.Add(adviceTitle);
            _sceneAdviceContainer = new VisualElement();
            adviceCard.Add(_sceneAdviceContainer);
            SetContainerHint(_sceneAdviceContainer,
                PerformanceText.L("label.performance.scene.advice.initial", "Threshold hints appear after a scan."));
            leftScroll.Add(adviceCard);
            left.Add(leftScroll);
            columns.Add(left);

            var right = new VisualElement();
            right.AddToClassList("yky-column");
            right.style.flexGrow = 58f;
            right.style.marginRight = 0f;

            var listTabs = new VisualElement();
            listTabs.AddToClassList("yky-toolbar");
            AddSceneListTabButton(listTabs, 0, "label.performance.scene.tab.roots", "Heaviest Roots");
            AddSceneListTabButton(listTabs, 1, "label.performance.scene.tab.objects", "Heaviest GameObjects");
            AddSceneListTabButton(listTabs, 2, "label.performance.scene.tab.subtrees", "Heaviest Subtrees");
            right.Add(listTabs);

            var listContainer = new VisualElement();
            listContainer.style.flexGrow = 1f;
            listContainer.style.minHeight = 0f;
            listContainer.style.flexDirection = FlexDirection.Column;

            _sceneListView = new ListView
            {
                itemsSource = _visibleSceneRows,
                virtualizationMethod = CollectionVirtualizationMethod.DynamicHeight,
                showAlternatingRowBackgrounds = AlternatingRowBackground.None,
                makeItem = MakeSceneRow,
                bindItem = BindSceneRow
            };
            _sceneListView.AddToClassList("yky-list");
            _sceneListView.style.flexGrow = 1f;
            _sceneListView.style.minHeight = 120f;
            _sceneListView.tooltip = PerformanceText.L("label.performance.scene.list.hint",
                "Click a row to select and ping the object in the scene.");
            listContainer.Add(_sceneListView);

            _sceneListEmptyLabel = new Label(PerformanceText.L("label.performance.scene.empty.initial",
                "Run a scene scan to rank the heaviest roots, GameObjects and subtrees."));
            _sceneListEmptyLabel.AddToClassList("yky-list-empty");
            _sceneListEmptyLabel.style.whiteSpace = WhiteSpace.Normal;
            listContainer.Add(_sceneListEmptyLabel);
            right.Add(listContainer);
            columns.Add(right);

            tab.Add(columns);
            SyncSceneListTabButtons();
            UpdateSceneEmptyState();
            return tab;
        }

        private void AddSceneListTabButton(VisualElement parent, int index, string key, string fallback)
        {
            var button = new Button(() => SelectSceneListTab(index))
            {
                text = PerformanceText.L(key, fallback)
            };
            button.style.marginRight = 4f;
            _sceneListTabButtons.Add(button);
            parent.Add(button);
        }

        private void SelectSceneListTab(int index)
        {
            _sceneListTabIndex = Mathf.Clamp(index, 0, 2);
            SyncSceneListTabButtons();
            _visibleSceneRows.Clear();
            _visibleSceneRows.AddRange(_sceneRowSets[_sceneListTabIndex]);
            if (_sceneListView != null)
            {
                _sceneListView.itemsSource = _visibleSceneRows;
                _sceneListView.Rebuild();
            }

            UpdateSceneEmptyState();
        }

        private void SyncSceneListTabButtons()
        {
            for (var i = 0; i < _sceneListTabButtons.Count; i++)
            {
                if (i == _sceneListTabIndex)
                    _sceneListTabButtons[i].AddToClassList("yky-button--primary");
                else
                    _sceneListTabButtons[i].RemoveFromClassList("yky-button--primary");
            }
        }

        private void UpdateSceneEmptyState()
        {
            if (_sceneListView == null || _sceneListEmptyLabel == null) return;

            var hasRows = _visibleSceneRows.Count > 0;
            _sceneListView.style.display = hasRows ? DisplayStyle.Flex : DisplayStyle.None;
            _sceneListEmptyLabel.style.display = hasRows ? DisplayStyle.None : DisplayStyle.Flex;
            if (hasRows) return;

            if (_sceneResult == null)
                _sceneListEmptyLabel.text = PerformanceText.L("label.performance.scene.empty.initial",
                    "Run a scene scan to rank the heaviest roots, GameObjects and subtrees.");
            else if (_sceneResult.Empty)
                _sceneListEmptyLabel.text = PerformanceText.L("label.performance.scene.empty.empty_scan",
                    "No loaded scenes were found to scan.");
            else if (_sceneResult.Cancelled)
                _sceneListEmptyLabel.text = PerformanceText.L("label.performance.scene.empty.cancelled",
                    "Scan was cancelled before any entries were ranked.");
            else
                _sceneListEmptyLabel.text = PerformanceText.L("label.performance.scene.empty.none",
                    "No entries in this category.");
        }

        private VisualElement MakeSceneRow()
        {
            var row = new VisualElement();
            row.pickingMode = PickingMode.Position;
            row.style.flexDirection = FlexDirection.Row;
            row.style.alignItems = Align.FlexStart;
            row.style.paddingLeft = 8f;
            row.style.paddingRight = 8f;
            row.style.paddingTop = 6f;
            row.style.paddingBottom = 6f;
            row.style.borderBottomWidth = 1f;
            row.style.borderBottomColor = RowBorderColor;

            var badge = new Label { name = "badge" };
            badge.style.minWidth = 46f;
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

            var title = new Label { name = "title" };
            title.style.fontSize = 11f;
            title.style.unityFontStyleAndWeight = FontStyle.Bold;
            title.style.whiteSpace = WhiteSpace.Normal;
            title.style.marginBottom = 2f;
            content.Add(title);

            var detail = new Label { name = "detail" };
            detail.style.fontSize = 10f;
            detail.style.color = DetailTextColor;
            detail.style.whiteSpace = WhiteSpace.Normal;
            detail.style.marginBottom = 1f;
            content.Add(detail);

            var path = new Label { name = "path" };
            path.style.fontSize = 9f;
            path.style.color = PathTextColor;
            path.style.whiteSpace = WhiteSpace.Normal;
            content.Add(path);

            row.RegisterCallback<ClickEvent>(_ =>
            {
                if (row.userData is SceneRankRow item) FocusSceneRow(item);
            });

            return row;
        }

        private void BindSceneRow(VisualElement element, int index)
        {
            var badge = element.Q<Label>("badge");
            var title = element.Q<Label>("title");
            var detail = element.Q<Label>("detail");
            var path = element.Q<Label>("path");

            if (index < 0 || index >= _visibleSceneRows.Count || badge == null || title == null ||
                detail == null || path == null)
            {
                element.userData = null;
                element.tooltip = string.Empty;
                if (badge != null) badge.text = string.Empty;
                if (title != null) title.text = string.Empty;
                if (detail != null) detail.text = string.Empty;
                if (path != null) path.text = string.Empty;
                return;
            }

            var item = _visibleSceneRows[index];
            element.userData = item;

            var color = SeverityColor(item.Severity);
            badge.text = SeverityLabel(item.Severity);
            badge.style.color = color;
            badge.style.backgroundColor = new Color(color.r, color.g, color.b, 0.18f);

            title.text = PerformanceText.Lf("label.performance.scene.row.title", "{0}  |  scene: {1}",
                item.Title, item.SceneName);
            detail.text = BuildSceneRowDetail(item, _sceneListTabIndex);
            path.text = item.HierarchyPath;
            element.tooltip = item.HierarchyPath + "\n" + detail.text;
        }

        private static string BuildSceneRowDetail(SceneRankRow row, int kind)
        {
            switch (kind)
            {
                case 0:
                    return PerformanceText.Lf("label.performance.scene.detail.root",
                        "{0} objects | {1} components | {2} renderers ({3} skinned) | {4} triangles | {5} materials | depth {6} | score {7}",
                        N(row.SubtreeObjects), N(row.SubtreeComponents), N(row.SubtreeRenderers),
                        N(row.SubtreeSkinnedRenderers), N(row.SubtreeTriangles), N(row.SubtreeMaterials),
                        N(row.MaxDepth), ScoreText(row.Score));
                case 1:
                    return PerformanceText.Lf("label.performance.scene.detail.object",
                        "{0} components | {1} renderers ({2} skinned) | {3} triangles | {4} children | subtree {5} objects | score {6}",
                        N(row.DirectComponents), N(row.DirectRenderers), N(row.DirectSkinnedRenderers),
                        N(row.DirectTriangles), N(row.DirectChildren), N(row.SubtreeObjects), ScoreText(row.Score));
                default:
                    return PerformanceText.Lf("label.performance.scene.detail.subtree",
                        "{0} objects | {1} components | {2} renderers ({3} skinned) | {4} triangles | depth {5} | score {6}",
                        N(row.SubtreeObjects), N(row.SubtreeComponents), N(row.SubtreeRenderers),
                        N(row.SubtreeSkinnedRenderers), N(row.SubtreeTriangles), N(row.MaxDepth), ScoreText(row.Score));
            }
        }

        private void FocusSceneRow(SceneRankRow row)
        {
            if (row.Target == null)
            {
                SetSceneStatus(PerformanceText.L("label.performance.scene.status.stale",
                    "The scanned object no longer exists; run the scan again."));
                return;
            }

            Selection.activeObject = row.Target;
            EditorGUIUtility.PingObject(row.Target);
        }

        private void RunSceneScan()
        {
            if (_scanning) return;
            _scanning = true;
            try
            {
                var scope = _sceneScopePopup != null && _sceneScopeChoices.Count > 1 &&
                            _sceneScopePopup.value == _sceneScopeChoices[1]
                    ? PerformanceSceneScope.AllOpenScenes
                    : PerformanceSceneScope.ActiveScene;
                var scanner = new SceneComplexityScanner();
                var result = scanner.Scan(scope);
                PopulateSceneResult(result);

                if (result.Cancelled)
                    SetSceneStatus(PerformanceText.L("label.performance.scene.status.cancelled",
                        "Scene scan cancelled; partial totals are shown."));
                else if (result.Empty)
                    SetSceneStatus(PerformanceText.L("label.performance.scene.status.empty",
                        "No loaded scenes were found to scan."));
                else
                    SetSceneStatus(PerformanceText.Lf("label.performance.scene.status.done",
                        "Scene scan complete in {0:0.00} s.", result.ElapsedSeconds));
            }
            catch (Exception e)
            {
                Utils.LogError(nameof(PerformanceDiagnosticsWindow), $"Scene scan failed: {e}");
                SetSceneStatus(PerformanceText.L("label.performance.scene.status.error",
                    "Scene scan failed; see the Console for details."));
            }
            finally
            {
                _scanning = false;
            }
        }

        private void PopulateSceneResult(SceneComplexityResult result)
        {
            _sceneResult = result;

            _sceneRowSets[0].Clear();
            _sceneRowSets[0].AddRange(result.HeaviestRoots);
            _sceneRowSets[1].Clear();
            _sceneRowSets[1].AddRange(result.HeaviestGameObjects);
            _sceneRowSets[2].Clear();
            _sceneRowSets[2].AddRange(result.HeaviestSubtrees);
            SelectSceneListTab(_sceneListTabIndex);

            if (_sceneSummaryLabel == null || _sceneAdviceContainer == null) return;

            _sceneSummaryLabel.text = string.Join("\n", BuildSceneSummaryLines(result));
            _sceneAdviceContainer.Clear();

            if (result.Empty)
            {
                SetContainerHint(_sceneAdviceContainer,
                    PerformanceText.L("label.performance.scene.summary.empty", "No loaded scenes were found to scan."));
            }
            else if (result.Cancelled)
            {
                SetContainerHint(_sceneAdviceContainer,
                    PerformanceText.L("label.performance.scene.advice.cancelled",
                        "Run a complete scan to see threshold hints."));
            }
            else if (result.Advice.Count == 0)
            {
                SetContainerHint(_sceneAdviceContainer,
                    PerformanceText.L("label.performance.scene.advice.initial", "Threshold hints appear after a scan."));
            }
            else
            {
                foreach (var advice in result.Advice)
                    AddAdviceRow(_sceneAdviceContainer, advice.Severity, advice.Text);
            }
        }

        private void SetSceneStatus(string text)
        {
            if (_sceneStatusLabel != null) _sceneStatusLabel.text = text;
        }

        private static List<string> BuildSceneSummaryLines(SceneComplexityResult result)
        {
            var lines = new List<string>();
            if (result.Empty)
            {
                lines.Add(PerformanceText.L("label.performance.scene.summary.empty",
                    "No loaded scenes were found to scan."));
                return lines;
            }

            lines.Add(PerformanceText.Lf("label.performance.scene.summary.scenes", "Scenes ({0}): {1}",
                N(result.SceneCount), result.SceneNames));
            lines.Add(PerformanceText.Lf("label.performance.scene.summary.objects",
                "GameObjects: {0}  ({1} active in hierarchy / {2} inactive)  |  Roots: {3}  |  Max depth: {4}",
                N(result.GameObjects), N(result.ActiveGameObjects), N(result.InactiveGameObjects),
                N(result.Roots), N(result.MaxDepth)));
            lines.Add(PerformanceText.Lf("label.performance.scene.summary.components",
                "Components: {0}  (missing scripts: {1})  |  Behaviours: {2}  |  MonoBehaviours: {3}",
                N(result.Components), N(result.MissingComponents), N(result.Behaviours),
                N(result.MonoBehaviours)));
            lines.Add(PerformanceText.Lf("label.performance.scene.summary.renderers",
                "Renderers: {0}  |  SkinnedMeshRenderers: {1}  |  MeshRenderers: {2}  |  MeshFilters: {3}",
                N(result.Renderers), N(result.SkinnedMeshRenderers), N(result.MeshRenderers),
                N(result.MeshFilters)));
            lines.Add(PerformanceText.Lf("label.performance.scene.summary.others",
                "Animators: {0}  |  ParticleSystems: {1}  |  AudioSources: {2}  |  Lights: {3}  |  Cameras: {4}  |  Canvases: {5}",
                N(result.Animators), N(result.ParticleSystems), N(result.AudioSources), N(result.Lights),
                N(result.Cameras), N(result.Canvases)));
            lines.Add(PerformanceText.Lf("label.performance.scene.summary.meshes",
                "Unique meshes: {0}  |  Vertices: {1}  |  Triangles: {2}",
                N(result.UniqueMeshes), N(result.TotalVertices), N(result.TotalTriangles)));
            lines.Add(PerformanceText.Lf("label.performance.scene.summary.materials",
                "Unique materials: {0}  |  Unique textures: {1}", N(result.UniqueMaterials),
                N(result.UniqueTextures)));
            if (result.Cancelled)
                lines.Add(PerformanceText.L("label.performance.scene.summary.cancelled",
                    "Scan was cancelled (partial); only completed scene roots are included."));
            return lines;
        }

        private static void SetContainerHint(VisualElement container, string text)
        {
            container.Clear();
            var hint = new Label(text);
            hint.AddToClassList("yky-hint");
            hint.style.whiteSpace = WhiteSpace.Normal;
            hint.style.fontSize = 10f;
            container.Add(hint);
        }

        private static void AddAdviceRow(VisualElement parent, PerformanceSeverity severity, string text)
        {
            var row = new VisualElement();
            row.style.flexDirection = FlexDirection.Row;
            row.style.alignItems = Align.FlexStart;
            row.style.marginBottom = 4f;

            var badge = new Label(SeverityLabel(severity));
            var color = SeverityColor(severity);
            badge.style.minWidth = 44f;
            badge.style.height = 16f;
            badge.style.marginRight = 6f;
            badge.style.marginTop = 1f;
            badge.style.fontSize = 9f;
            badge.style.unityFontStyleAndWeight = FontStyle.Bold;
            badge.style.unityTextAlign = TextAnchor.MiddleCenter;
            badge.style.color = color;
            badge.style.backgroundColor = new Color(color.r, color.g, color.b, 0.18f);
            row.Add(badge);

            var label = new Label(text);
            label.style.fontSize = 10f;
            label.style.color = BodyTextColor;
            label.style.whiteSpace = WhiteSpace.Normal;
            label.style.flexGrow = 1f;
            label.style.flexShrink = 1f;
            label.style.minWidth = 0f;
            row.Add(label);
            parent.Add(row);
        }

        private void CopySceneReport()
        {
            if (_sceneResult == null)
            {
                SetSceneStatus(PerformanceText.L("label.performance.scene.status.report_missing",
                    "Run a scene scan before copying the report."));
                return;
            }

            EditorGUIUtility.systemCopyBuffer = BuildSceneReport(_sceneResult);
            SetSceneStatus(PerformanceText.L("label.performance.scene.status.copied", "Report copied to clipboard."));
        }

        private void ClearSceneResults()
        {
            _sceneResult = null;
            _sceneRowSets[0].Clear();
            _sceneRowSets[1].Clear();
            _sceneRowSets[2].Clear();
            SelectSceneListTab(_sceneListTabIndex);

            if (_sceneSummaryLabel != null)
                _sceneSummaryLabel.text = PerformanceText.L("label.performance.scene.summary.initial",
                    "No scene scan yet. Choose a scope and press Scan Open Scenes.");
            if (_sceneAdviceContainer != null)
                SetContainerHint(_sceneAdviceContainer,
                    PerformanceText.L("label.performance.scene.advice.initial", "Threshold hints appear after a scan."));
            SetSceneStatus(PerformanceText.L("label.performance.scene.status.cleared",
                "Scene scan results cleared."));
        }

        private static string BuildSceneReport(SceneComplexityResult result)
        {
            var builder = new StringBuilder();
            builder.AppendLine(PerformanceText.L("label.performance.report.title", "Performance Diagnostics Report"));
            builder.AppendLine(PerformanceText.Lf("label.performance.report.generated", "Generated: {0}",
                DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture)));
            builder.AppendLine(PerformanceText.Lf("label.performance.report.scene.scope",
                "Scene scope: {0} | elapsed: {1:0.00} s", DescribeSceneScope(result.Scope), result.ElapsedSeconds));
            foreach (var line in BuildSceneSummaryLines(result)) builder.AppendLine(line);

            if (result.Advice.Count > 0)
            {
                builder.AppendLine();
                builder.AppendLine(PerformanceText.L("label.performance.report.scene.advice", "Hints:"));
                foreach (var advice in result.Advice)
                    builder.Append('[').Append(SeverityLabel(advice.Severity)).Append("] ")
                        .AppendLine(advice.Text);
            }

            AppendSceneRows(builder, PerformanceText.L("label.performance.scene.tab.roots", "Heaviest Roots"),
                result.HeaviestRoots, 0);
            AppendSceneRows(builder,
                PerformanceText.L("label.performance.scene.tab.objects", "Heaviest GameObjects"),
                result.HeaviestGameObjects, 1);
            AppendSceneRows(builder,
                PerformanceText.L("label.performance.scene.tab.subtrees", "Heaviest Subtrees"),
                result.HeaviestSubtrees, 2);
            return builder.ToString();
        }

        private static void AppendSceneRows(StringBuilder builder, string title, List<SceneRankRow> rows, int kind)
        {
            builder.AppendLine();
            builder.AppendLine("== " + title + " ==");
            if (rows.Count == 0)
            {
                builder.AppendLine(PerformanceText.L("label.performance.report.none", "(none)"));
                return;
            }

            for (var i = 0; i < rows.Count; i++)
            {
                var row = rows[i];
                builder.Append('#').Append((i + 1).ToString(CultureInfo.InvariantCulture)).Append(" [")
                    .Append(SeverityLabel(row.Severity)).Append("] ").Append(row.HierarchyPath).Append(" (")
                    .Append(row.SceneName).AppendLine(")");
                builder.Append("   ").AppendLine(BuildSceneRowDetail(row, kind));
            }
        }

        private static string DescribeSceneScope(PerformanceSceneScope scope) =>
            scope == PerformanceSceneScope.ActiveScene
                ? PerformanceText.L("label.performance.scene.scope.active", "Active scene")
                : PerformanceText.L("label.performance.scene.scope.all", "All open scenes");

        // ------------------------------------------------------------------ project tab

        private VisualElement BuildProjectTab()
        {
            var tab = new VisualElement();
            tab.style.flexGrow = 1f;
            tab.style.minHeight = 0f;
            tab.style.flexDirection = FlexDirection.Column;

            var toolbar = new VisualElement();
            toolbar.AddToClassList("yky-toolbar");

            var scanButton = new Button(RunProjectScan)
            {
                text = PerformanceText.L("label.performance.project.action.scan", "Scan Project Assets")
            };
            scanButton.AddToClassList("yky-button--primary");
            toolbar.Add(scanButton);

            var copyButton = new Button(CopyProjectReport)
            {
                text = PerformanceText.L("label.performance.action.copy_report", "Copy Report")
            };
            copyButton.AddToClassList("yky-button--icon");
            copyButton.AddToClassList("yky-button--copy");
            toolbar.Add(copyButton);

            var clearButton = new Button(ClearProjectResults)
            {
                text = PerformanceText.L("label.performance.action.clear", "Clear")
            };
            toolbar.Add(clearButton);
            tab.Add(toolbar);

            _projectStatusLabel = new Label(string.Empty);
            _projectStatusLabel.AddToClassList("yky-hint");
            _projectStatusLabel.style.marginLeft = 2f;
            _projectStatusLabel.style.marginBottom = 4f;
            tab.Add(_projectStatusLabel);

            var columns = new VisualElement();
            columns.AddToClassList("yky-columns");
            columns.style.flexGrow = 1f;
            columns.style.minHeight = 0f;

            var left = new VisualElement();
            left.AddToClassList("yky-column");
            left.style.flexGrow = 42f;
            left.style.marginLeft = 0f;

            var leftScroll = new ScrollView();
            leftScroll.AddToClassList("yky-scroll");

            var summaryCard = new VisualElement();
            summaryCard.AddToClassList("yky-card");
            var summaryTitle = new Label(PerformanceText.L("label.performance.project.summary.title",
                "Project Assets Summary"));
            summaryTitle.AddToClassList("yky-section");
            summaryTitle.style.marginTop = 0f;
            summaryCard.Add(summaryTitle);
            _projectSummaryLabel = new Label(PerformanceText.L("label.performance.project.summary.initial",
                "No project asset scan yet. Press Scan Project Assets."));
            _projectSummaryLabel.style.fontSize = 11f;
            _projectSummaryLabel.style.whiteSpace = WhiteSpace.Normal;
            _projectSummaryLabel.style.marginBottom = 6f;
            summaryCard.Add(_projectSummaryLabel);
            var note = new Label(PerformanceText.L("label.performance.project.summary.note",
                "Sizes are read from disk and exclude .meta files. Assets/ and Packages/ are measured separately; folder sizes include all subfolders."));
            note.AddToClassList("yky-hint");
            note.style.whiteSpace = WhiteSpace.Normal;
            summaryCard.Add(note);
            leftScroll.Add(summaryCard);
            left.Add(leftScroll);
            columns.Add(left);

            var right = new VisualElement();
            right.AddToClassList("yky-column");
            right.style.flexGrow = 58f;
            right.style.marginRight = 0f;

            var listTabs = new VisualElement();
            listTabs.AddToClassList("yky-toolbar");
            AddProjectListTabButton(listTabs, 0, "label.performance.project.tab.asset_files", "Assets Files (20)");
            AddProjectListTabButton(listTabs, 1, "label.performance.project.tab.asset_folders", "Assets Folders (15)");
            AddProjectListTabButton(listTabs, 2, "label.performance.project.tab.package_files", "Packages Files (20)");
            AddProjectListTabButton(listTabs, 3, "label.performance.project.tab.package_folders", "Packages Folders (15)");
            right.Add(listTabs);

            var listContainer = new VisualElement();
            listContainer.style.flexGrow = 1f;
            listContainer.style.minHeight = 0f;
            listContainer.style.flexDirection = FlexDirection.Column;

            _projectListView = new ListView
            {
                itemsSource = _visibleProjectRows,
                virtualizationMethod = CollectionVirtualizationMethod.DynamicHeight,
                showAlternatingRowBackgrounds = AlternatingRowBackground.None,
                makeItem = MakeProjectRow,
                bindItem = BindProjectRow
            };
            _projectListView.AddToClassList("yky-list");
            _projectListView.style.flexGrow = 1f;
            _projectListView.style.minHeight = 120f;
            _projectListView.tooltip = PerformanceText.L("label.performance.project.list.hint",
                "Click a row to select and ping the asset or folder.");
            listContainer.Add(_projectListView);

            _projectListEmptyLabel = new Label(PerformanceText.L("label.performance.project.empty.initial",
                "Run a project asset scan to list the largest files and folders."));
            _projectListEmptyLabel.AddToClassList("yky-list-empty");
            _projectListEmptyLabel.style.whiteSpace = WhiteSpace.Normal;
            listContainer.Add(_projectListEmptyLabel);
            right.Add(listContainer);
            columns.Add(right);

            tab.Add(columns);
            SyncProjectListTabButtons();
            UpdateProjectEmptyState();
            return tab;
        }

        private void AddProjectListTabButton(VisualElement parent, int index, string key, string fallback)
        {
            var button = new Button(() => SelectProjectListTab(index))
            {
                text = PerformanceText.L(key, fallback)
            };
            button.style.marginRight = 4f;
            _projectListTabButtons.Add(button);
            parent.Add(button);
        }

        private void SelectProjectListTab(int index)
        {
            _projectListTabIndex = Mathf.Clamp(index, 0, 3);
            SyncProjectListTabButtons();
            _visibleProjectRows.Clear();
            if (_projectResult != null)
            {
                switch (_projectListTabIndex)
                {
                    case 0:
                        _visibleProjectRows.AddRange(_projectResult.LargestAssetFiles);
                        break;
                    case 1:
                        _visibleProjectRows.AddRange(_projectResult.LargestAssetFolders);
                        break;
                    case 2:
                        _visibleProjectRows.AddRange(_projectResult.LargestPackageFiles);
                        break;
                    default:
                        _visibleProjectRows.AddRange(_projectResult.LargestPackageFolders);
                        break;
                }
            }

            if (_projectListView != null)
            {
                _projectListView.itemsSource = _visibleProjectRows;
                _projectListView.Rebuild();
            }

            UpdateProjectEmptyState();
        }

        private void SyncProjectListTabButtons()
        {
            for (var i = 0; i < _projectListTabButtons.Count; i++)
            {
                if (i == _projectListTabIndex)
                    _projectListTabButtons[i].AddToClassList("yky-button--primary");
                else
                    _projectListTabButtons[i].RemoveFromClassList("yky-button--primary");
            }
        }

        private void UpdateProjectEmptyState()
        {
            if (_projectListView == null || _projectListEmptyLabel == null) return;

            var hasRows = _visibleProjectRows.Count > 0;
            _projectListView.style.display = hasRows ? DisplayStyle.Flex : DisplayStyle.None;
            _projectListEmptyLabel.style.display = hasRows ? DisplayStyle.None : DisplayStyle.Flex;
            if (hasRows) return;

            if (_projectResult == null)
                _projectListEmptyLabel.text = PerformanceText.L("label.performance.project.empty.initial",
                    "Run a project asset scan to list the largest files and folders.");
            else if (_projectResult.Cancelled)
                _projectListEmptyLabel.text = PerformanceText.L("label.performance.project.status.cancelled",
                    "Project asset scan cancelled; partial totals are shown.");
            else if ((_projectListTabIndex == 1 && _projectResult.LargestAssetFolders.Count == 0) ||
                     (_projectListTabIndex == 3 && _projectResult.LargestPackageFolders.Count == 0))
                _projectListEmptyLabel.text = PerformanceText.L("label.performance.project.empty.folders_none",
                    "No folders were found for this source.");
            else
                _projectListEmptyLabel.text = PerformanceText.L("label.performance.project.empty.none",
                    "No entries were collected.");
        }

        private VisualElement MakeProjectRow()
        {
            var row = new VisualElement();
            row.pickingMode = PickingMode.Position;
            row.style.flexDirection = FlexDirection.Row;
            row.style.alignItems = Align.Center;
            row.style.paddingLeft = 8f;
            row.style.paddingRight = 8f;
            row.style.paddingTop = 5f;
            row.style.paddingBottom = 5f;
            row.style.borderBottomWidth = 1f;
            row.style.borderBottomColor = RowBorderColor;

            var sizeBadge = new Label { name = "size" };
            sizeBadge.style.minWidth = 64f;
            sizeBadge.style.height = 18f;
            sizeBadge.style.marginRight = 8f;
            sizeBadge.style.fontSize = 10f;
            sizeBadge.style.unityFontStyleAndWeight = FontStyle.Bold;
            sizeBadge.style.unityTextAlign = TextAnchor.MiddleRight;
            sizeBadge.style.color = InfoColor;
            row.Add(sizeBadge);

            var content = new VisualElement { name = "content" };
            content.style.flexGrow = 1f;
            content.style.flexShrink = 1f;
            content.style.minWidth = 0f;
            row.Add(content);

            var title = new Label { name = "title" };
            title.style.fontSize = 11f;
            title.style.unityFontStyleAndWeight = FontStyle.Bold;
            title.style.whiteSpace = WhiteSpace.Normal;
            content.Add(title);

            var detail = new Label { name = "detail" };
            detail.style.fontSize = 10f;
            detail.style.color = DetailTextColor;
            detail.style.whiteSpace = WhiteSpace.Normal;
            content.Add(detail);

            row.RegisterCallback<ClickEvent>(_ =>
            {
                if (row.userData is ProjectAssetRankRow item) FocusProjectRow(item);
            });

            return row;
        }

        private void BindProjectRow(VisualElement element, int index)
        {
            var sizeBadge = element.Q<Label>("size");
            var title = element.Q<Label>("title");
            var detail = element.Q<Label>("detail");

            if (index < 0 || index >= _visibleProjectRows.Count || sizeBadge == null || title == null ||
                detail == null)
            {
                element.userData = null;
                element.tooltip = string.Empty;
                if (sizeBadge != null) sizeBadge.text = string.Empty;
                if (title != null) title.text = string.Empty;
                if (detail != null) detail.text = string.Empty;
                return;
            }

            var item = _visibleProjectRows[index];
            element.userData = item;
            sizeBadge.text = FormatSize(item.SizeBytes);
            title.text = item.Name;
            detail.text = item.Path;
            element.tooltip = item.Path + "\n" + FormatSize(item.SizeBytes);
        }

        private void FocusProjectRow(ProjectAssetRankRow row)
        {
            if (row.IsFolder)
            {
                var folder = AssetDatabase.LoadAssetAtPath<DefaultAsset>(row.Path);
                if (folder != null)
                {
                    Selection.activeObject = folder;
                    EditorGUIUtility.PingObject(folder);
                    return;
                }

                try
                {
                    var revealPath = string.IsNullOrEmpty(row.FullPath) ? GetProjectFullPath(row.Path) : row.FullPath;
                    EditorUtility.RevealInFinder(revealPath);
                }
                catch (Exception e)
                {
                    Utils.LogWarning(nameof(PerformanceDiagnosticsWindow), $"Could not reveal folder '{row.Path}': {e.Message}");
                }

                return;
            }

            var asset = AssetDatabase.LoadMainAssetAtPath(row.Path);
            if (asset == null) asset = AssetDatabase.LoadAssetAtPath<DefaultAsset>(row.Path);
            if (asset == null)
            {
                SetProjectStatus(PerformanceText.L("label.performance.project.status.missing",
                    "The asset could not be loaded; it may have been moved or deleted since the scan."));
                return;
            }

            Selection.activeObject = asset;
            EditorGUIUtility.PingObject(asset);
        }

        private static string GetProjectFullPath(string assetPath)
        {
            var root = Path.GetDirectoryName(Application.dataPath);
            if (string.IsNullOrEmpty(root)) root = Application.dataPath;
            return Path.Combine(root!, assetPath.Replace('/', Path.DirectorySeparatorChar));
        }

        private void RunProjectScan()
        {
            if (_scanning) return;
            _scanning = true;
            try
            {
                var scanner = new ProjectAssetScanner();
                var result = scanner.Scan();
                PopulateProjectResult(result);

                if (result.Cancelled)
                    SetProjectStatus(PerformanceText.L("label.performance.project.status.cancelled",
                        "Project asset scan cancelled; partial totals are shown."));
                else
                    SetProjectStatus(PerformanceText.Lf("label.performance.project.status.done",
                        "Project asset scan complete in {0:0.00} s.", result.ElapsedSeconds));
            }
            catch (Exception e)
            {
                Utils.LogError(nameof(PerformanceDiagnosticsWindow), $"Project asset scan failed: {e}");
                SetProjectStatus(PerformanceText.L("label.performance.project.status.error",
                    "Project asset scan failed; see the Console for details."));
            }
            finally
            {
                _scanning = false;
            }
        }

        private void PopulateProjectResult(ProjectAssetScanResult result)
        {
            _projectResult = result;
            SelectProjectListTab(_projectListTabIndex);
            if (_projectSummaryLabel != null)
                _projectSummaryLabel.text = string.Join("\n", BuildProjectSummaryLines(result));
        }

        private void SetProjectStatus(string text)
        {
            if (_projectStatusLabel != null) _projectStatusLabel.text = text;
        }

        private static List<string> BuildProjectSummaryLines(ProjectAssetScanResult result)
        {
            var lines = new List<string>();
            lines.Add(PerformanceText.Lf("label.performance.project.summary.total",
                "Assets folder: {0} files | {1}  (scan {2:0.00} s)", N(result.AssetFiles),
                FormatSize(result.AssetBytes), result.ElapsedSeconds));
            for (var i = 0; i < ProjectAssetScanResult.CategoryCount; i++)
            {
                var categoryName = PerformanceText.L(ProjectCategoryKeys[i], ProjectCategoryFallbacks[i]);
                lines.Add(PerformanceText.Lf("label.performance.project.category_line", "{0}: {1} files | {2}",
                    categoryName, N(result.CategoryFileCounts[i]), FormatSize(result.CategoryBytes[i])));
            }

            lines.Add(string.Empty);
            lines.Add(PerformanceText.Lf("label.performance.project.summary.packages",
                "Packages: {0} files | {1}", N(result.PackageFiles), FormatSize(result.PackageBytes)));
            for (var i = 0; i < ProjectAssetScanResult.CategoryCount; i++)
            {
                var categoryName = PerformanceText.L(ProjectCategoryKeys[i], ProjectCategoryFallbacks[i]);
                lines.Add(PerformanceText.Lf("label.performance.project.package_category_line",
                    "Packages - {0}: {1} files | {2}", categoryName, N(result.PackageCategoryFileCounts[i]),
                    FormatSize(result.PackageCategoryBytes[i])));
            }

            if (result.Cancelled)
                lines.Add(PerformanceText.L("label.performance.project.summary.cancelled",
                    "Scan was cancelled; totals are partial."));
            return lines;
        }

        private void CopyProjectReport()
        {
            if (_projectResult == null)
            {
                SetProjectStatus(PerformanceText.L("label.performance.project.status.report_missing",
                    "Run a project asset scan before copying the report."));
                return;
            }

            EditorGUIUtility.systemCopyBuffer = BuildProjectReport(_projectResult);
            SetProjectStatus(PerformanceText.L("label.performance.project.status.copied",
                "Report copied to clipboard."));
        }

        private void ClearProjectResults()
        {
            _projectResult = null;
            SelectProjectListTab(_projectListTabIndex);
            if (_projectSummaryLabel != null)
                _projectSummaryLabel.text = PerformanceText.L("label.performance.project.summary.initial",
                    "No project asset scan yet. Press Scan Project Assets.");
            SetProjectStatus(PerformanceText.L("label.performance.project.status.cleared",
                "Project asset scan results cleared."));
        }

        private static string BuildProjectReport(ProjectAssetScanResult result)
        {
            var builder = new StringBuilder();
            builder.AppendLine(PerformanceText.L("label.performance.report.title", "Performance Diagnostics Report"));
            builder.AppendLine(PerformanceText.Lf("label.performance.report.generated", "Generated: {0}",
                DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture)));
            foreach (var line in BuildProjectSummaryLines(result)) builder.AppendLine(line);

            AppendProjectRows(builder, PerformanceText.L("label.performance.project.tab.asset_files",
                "Assets Files (20)"), result.LargestAssetFiles);
            AppendProjectRows(builder, PerformanceText.L("label.performance.project.tab.asset_folders",
                "Assets Folders (15)"), result.LargestAssetFolders);
            AppendProjectRows(builder, PerformanceText.L("label.performance.project.tab.package_files",
                "Packages Files (20)"), result.LargestPackageFiles);
            AppendProjectRows(builder, PerformanceText.L("label.performance.project.tab.package_folders",
                "Packages Folders (15)"), result.LargestPackageFolders);

            return builder.ToString();
        }

        private static void AppendProjectRows(StringBuilder builder, string title, List<ProjectAssetRankRow> rows)
        {
            builder.AppendLine();
            builder.AppendLine("== " + title + " ==");
            if (rows.Count == 0)
            {
                builder.AppendLine(PerformanceText.L("label.performance.report.none", "(none)"));
                return;
            }

            for (var i = 0; i < rows.Count; i++)
            {
                var row = rows[i];
                builder.Append('#').Append((i + 1).ToString(CultureInfo.InvariantCulture)).Append("  ")
                    .Append(FormatSize(row.SizeBytes)).Append("  ").AppendLine(row.Path);
            }
        }

        // ------------------------------------------------------------------ helpers

        private static string SeverityLabel(PerformanceSeverity severity) => severity switch
        {
            PerformanceSeverity.Critical => PerformanceText.L("label.performance.severity.critical", "HIGH"),
            PerformanceSeverity.Warning => PerformanceText.L("label.performance.severity.warning", "WARN"),
            _ => PerformanceText.L("label.performance.severity.info", "INFO")
        };

        private static Color SeverityColor(PerformanceSeverity severity) => severity switch
        {
            PerformanceSeverity.Critical => CriticalColor,
            PerformanceSeverity.Warning => WarningColor,
            _ => new Color(0.55f, 0.72f, 0.95f)
        };

        private static string N(long value) => value.ToString("N0", CultureInfo.InvariantCulture);

        private static string ScoreText(double score) => score.ToString("N0", CultureInfo.InvariantCulture);

        private static string FormatSize(long bytes)
        {
            if (bytes < 1024) return bytes.ToString(CultureInfo.InvariantCulture) + " B";
            var value = bytes / 1024.0;
            if (value < 1024.0) return value.ToString("0.0", CultureInfo.InvariantCulture) + " KB";
            value /= 1024.0;
            if (value < 1024.0) return value.ToString("0.0", CultureInfo.InvariantCulture) + " MB";
            value /= 1024.0;
            return value.ToString("0.00", CultureInfo.InvariantCulture) + " GB";
        }

        [MenuItem("Tools/YKYToolkit/Performance Diagnostics", false, Util.Three)]
        private static void ShowWindow()
        {
            var window = GetWindow<PerformanceDiagnosticsWindow>();
            window.titleContent = ToolkitIcons.Content(PerformanceText.L(TitleKey, TitleFallback), "resource-monitor");
            window.minSize = new Vector2(1000f, 640f);
        }

        private sealed class MetricBinding
        {
            internal MetricBinding(Label value, VisualElement meter, VisualElement fill)
            {
                Value = value;
                Meter = meter;
                Fill = fill;
            }

            internal Label Value { get; }
            internal VisualElement Meter { get; }
            internal VisualElement Fill { get; }
        }
    }
}
