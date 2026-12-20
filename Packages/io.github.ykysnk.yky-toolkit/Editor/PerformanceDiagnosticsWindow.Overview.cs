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
    internal sealed partial class PerformanceDiagnosticsWindow : EditorWindow
    {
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

    }
}
