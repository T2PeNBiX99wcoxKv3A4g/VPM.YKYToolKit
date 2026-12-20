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

    }
}
