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

        private void BindOverviewTab(VisualElement tree)
        {
            _cpuMetric = BindMetric(tree, "cpuMetric");
            _workingSetMetric = BindMetric(tree, "workingSetMetric");
            _privateMetric = BindMetric(tree, "privateMetric");
            _monoMetric = BindMetric(tree, "monoMetric");
            _reservedMetric = BindMetric(tree, "reservedMetric");
            _allocatedMetric = BindMetric(tree, "allocatedMetric");
            _gcMetric = BindMetric(tree, "gcMetric");
            _stateMetric = BindMetric(tree, "stateMetric");
            _sceneMetric = BindMetric(tree, "sceneMetric");

            var stallToggle = tree.Q<Toggle>("stallToggle");
            if (stallToggle != null)
            {
                stallToggle.SetValueWithoutNotify(MainThreadStallMonitor.Enabled);
                stallToggle.RegisterValueChangedCallback(evt =>
                {
                    MainThreadStallMonitor.SetEnabled(evt.newValue);
                    _stallLastVersion = -1;
                    UpdateStallState(true);
                });
            }

            _stallThresholdChoices = new List<string>();
            foreach (var option in MainThreadStallMonitor.ThresholdOptions)
                _stallThresholdChoices.Add(PerformanceText.Lf("label.performance.stall.threshold_option",
                    "{0} ms", option));

            var thresholdPopup = new PopupField<string>(
                PerformanceText.L("label.performance.stall.threshold", "Gap threshold"),
                _stallThresholdChoices, ThresholdIndex(MainThreadStallMonitor.ThresholdMs));
            thresholdPopup.AddToClassList("pdw-threshold-popup");
            thresholdPopup.RegisterValueChangedCallback(evt =>
            {
                var index = _stallThresholdChoices.IndexOf(evt.newValue);
                if (index < 0) return;
                MainThreadStallMonitor.SetThreshold(MainThreadStallMonitor.ThresholdOptions[index]);
                _stallLastVersion = -1;
                UpdateStallState(true);
            });
            tree.Q<VisualElement>("stallThresholdHost")?.Add(thresholdPopup);

            var clearButton = tree.Q<Button>("stallClearButton");
            if (clearButton != null)
            {
                clearButton.clicked += () =>
                {
                    MainThreadStallMonitor.Clear();
                    _stallLastVersion = -1;
                    UpdateStallState(true);
                };
            }

            _stallStatusLabel = tree.Q<Label>("stallStatusLabel");
            _stallStatsLabel = tree.Q<Label>("stallStatsLabel");
            _stallScroll = tree.Q<ScrollView>("stallScroll");
            _stallEmptyLabel = tree.Q<Label>("stallEmptyLabel");
        }

        private static MetricBinding BindMetric(VisualElement tree, string metricName)
        {
            var metric = tree.Q<VisualElement>(metricName)!;
            return new MetricBinding(
                metric.Q<Label>("value")!,
                metric.Q<VisualElement>("meter")!,
                metric.Q<VisualElement>("fill")!);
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
