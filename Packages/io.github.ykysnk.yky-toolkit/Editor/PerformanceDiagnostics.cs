using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using io.github.ykysnk.Localization.Editor;
using UnityEditor;
using UnityEditor.Compilation;
using UnityEditor.SceneManagement;
using UnityEngine;

namespace io.github.ykysnk.ykyToolkit.Editor
{
    /// <summary>
    ///     Localization lookup for the performance diagnostics tools, with an English fallback. Keys stay usable once
    ///     translations are added while the window remains readable before the shared localization files contain them.
    /// </summary>
    internal static class PerformanceText
    {
        internal static string L(string key, string fallback) =>
            LocalizationHelper.For(typeof(PerformanceText).Assembly).S(key, fallback);

        internal static string Lf(string key, string fallback, params object?[] args)
        {
            var format = L(key, fallback);
            try
            {
                return string.Format(CultureInfo.InvariantCulture, format, args);
            }
            catch (FormatException)
            {
                return string.Format(CultureInfo.InvariantCulture, fallback, args);
            }
        }
    }

    internal enum PerformanceSceneScope
    {
        ActiveScene = 0,
        AllOpenScenes = 1
    }

    internal enum PerformanceSeverity
    {
        Info = 0,
        Warning = 1,
        Critical = 2
    }

    /// <summary>One threshold-based hint produced for a scene scan.</summary>
    internal sealed class PerformanceAdvice
    {
        internal PerformanceAdvice(PerformanceSeverity severity, string text)
        {
            Severity = severity;
            Text = text;
        }

        internal PerformanceSeverity Severity { get; }
        internal string Text { get; }
    }

    /// <summary>One ranked scene entry: a scene root, a single GameObject or a nested subtree.</summary>
    internal sealed class SceneRankRow
    {
        internal GameObject? Target;
        internal string SceneName = string.Empty;
        internal string Title = string.Empty;
        internal string HierarchyPath = string.Empty;
        internal int DirectComponents;
        internal int DirectRenderers;
        internal int DirectSkinnedRenderers;
        internal long DirectTriangles;
        internal int DirectChildren;
        internal int SubtreeObjects;
        internal int SubtreeComponents;
        internal int SubtreeRenderers;
        internal int SubtreeSkinnedRenderers;
        internal long SubtreeTriangles;
        internal int SubtreeMaterials;
        internal int MaxDepth;
        internal double Score;
        internal PerformanceSeverity Severity;
    }

    internal sealed class SceneComplexityResult
    {
        internal PerformanceSceneScope Scope { get; set; }
        internal bool Cancelled { get; set; }
        internal bool Empty { get; set; }
        internal double ElapsedSeconds { get; set; }
        internal string SceneNames { get; set; } = string.Empty;
        internal int SceneCount { get; set; }
        internal int Roots { get; set; }
        internal int GameObjects { get; set; }
        internal int ActiveGameObjects { get; set; }
        internal int InactiveGameObjects { get; set; }
        internal int Transforms { get; set; }
        internal int Components { get; set; }
        internal int MissingComponents { get; set; }
        internal int Behaviours { get; set; }
        internal int MonoBehaviours { get; set; }
        internal int Renderers { get; set; }
        internal int MeshRenderers { get; set; }
        internal int SkinnedMeshRenderers { get; set; }
        internal int MeshFilters { get; set; }
        internal int Lights { get; set; }
        internal int Animators { get; set; }
        internal int ParticleSystems { get; set; }
        internal int AudioSources { get; set; }
        internal int Cameras { get; set; }
        internal int Canvases { get; set; }
        internal int MaxDepth { get; set; }
        internal int UniqueMeshes { get; set; }
        internal long TotalVertices { get; set; }
        internal long TotalTriangles { get; set; }
        internal int UniqueMaterials { get; set; }
        internal int UniqueTextures { get; set; }
        internal List<SceneRankRow> HeaviestRoots { get; } = new();
        internal List<SceneRankRow> HeaviestGameObjects { get; } = new();
        internal List<SceneRankRow> HeaviestSubtrees { get; } = new();
        internal List<PerformanceAdvice> Advice { get; } = new();
    }

    /// <summary>
    ///     Last scene/project scan results, kept outside the window so closing and reopening the window shows them
    ///     again. Scene complexity results are tied to the loaded scene objects and clear when open scenes, active scene,
    ///     play mode or undo state changes; project asset sizes clear when assets or the script compilation change.
    /// </summary>
    [InitializeOnLoad]
    internal static class PerformanceDiagnosticsCache
    {
        internal static SceneComplexityResult? SceneResult { get; private set; }
        internal static ProjectAssetScanResult? ProjectResult { get; private set; }

        internal static event Action? Changed;

        static PerformanceDiagnosticsCache()
        {
            EditorSceneManager.sceneOpened += (_, _) => ClearSceneResult();
            EditorSceneManager.sceneClosed += _ => ClearSceneResult();
            EditorSceneManager.newSceneCreated += (_, _, _) => ClearSceneResult();
            EditorSceneManager.sceneDirtied += _ => ClearSceneResult();
            EditorSceneManager.activeSceneChangedInEditMode += (_, _) => ClearSceneResult();
            Undo.undoRedoPerformed += ClearSceneResult;
            EditorApplication.playModeStateChanged += _ => ClearSceneResult();
            EditorApplication.projectChanged += ClearProjectResult;
            CompilationPipeline.compilationStarted += _ => ClearProjectResult();
        }

        internal static void SetSceneResult(SceneComplexityResult result)
        {
            SceneResult = result;
            Changed?.Invoke();
        }

        internal static void ClearSceneResult()
        {
            if (SceneResult == null) return;
            SceneResult = null;
            Changed?.Invoke();
        }

        internal static void SetProjectResult(ProjectAssetScanResult result)
        {
            ProjectResult = result;
            Changed?.Invoke();
        }

        internal static void ClearProjectResult()
        {
            if (ProjectResult == null) return;
            ProjectResult = null;
            Changed?.Invoke();
        }
    }

    /// <summary>One recorded main-thread gap between two <see cref="EditorApplication.update" /> ticks.</summary>
    internal sealed class StallSpike
    {
        internal StallSpike(DateTime time, double durationMs, bool compiling, bool updating, bool building, bool playing)
        {
            Time = time;
            DurationMs = durationMs;
            Compiling = compiling;
            Updating = updating;
            Building = building;
            Playing = playing;
        }

        internal DateTime Time { get; }
        internal double DurationMs { get; }
        internal bool Compiling { get; }
        internal bool Updating { get; }
        internal bool Building { get; }
        internal bool Playing { get; }
    }

    /// <summary>
    ///     Lightweight main-thread stall monitor. It measures the time between consecutive
    ///     <see cref="EditorApplication.update" /> ticks with a stopwatch and keeps the most recent gaps above
    ///     <see cref="MinRecordMs" />. It only shows when and for how long the editor stalled, not what caused it.
    ///     State resets on domain reloads because the editor update loop stops during a reload.
    /// </summary>
    [InitializeOnLoad]
    internal static class MainThreadStallMonitor
    {
        private const string EnabledPrefKey = "YKYToolkit.PerfDiag.StallMonitorEnabled";
        private const string ThresholdPrefKey = "YKYToolkit.PerfDiag.StallThresholdMs";
        private const int MaxSpikes = 200;

        internal const double MinRecordMs = 50.0;
        internal static readonly int[] ThresholdOptions = { 50, 100, 250, 500 };

        private static readonly Stopwatch Clock = Stopwatch.StartNew();
        private static readonly List<StallSpike> RecordedSpikes = new();
        private static bool _enabled;
        private static bool _subscribed;
        private static double _thresholdMs = 100.0;
        private static double _lastTimestampMs;
        private static long _totalRecorded;
        private static double _totalMs;
        private static double _maxMs;
        private static int _count100;
        private static int _count250;
        private static int _count500;
        private static int _version;

        static MainThreadStallMonitor()
        {
            _enabled = EditorPrefs.GetBool(EnabledPrefKey, true);
            _thresholdMs = NormalizeThreshold(EditorPrefs.GetInt(ThresholdPrefKey, 100));
            if (_enabled) Subscribe();
        }

        internal static bool Enabled => _enabled;
        internal static double ThresholdMs => _thresholdMs;
        internal static int Version => _version;
        internal static IReadOnlyList<StallSpike> Spikes => RecordedSpikes;
        internal static long TotalRecorded => _totalRecorded;
        internal static int Count100 => _count100;
        internal static int Count250 => _count250;
        internal static int Count500 => _count500;
        internal static double MaxMs => _maxMs;
        internal static double AverageMs => _totalRecorded > 0 ? _totalMs / _totalRecorded : 0.0;

        internal static void SetEnabled(bool enabled)
        {
            EditorPrefs.SetBool(EnabledPrefKey, enabled);
            if (_enabled == enabled) return;

            _enabled = enabled;
            if (enabled)
            {
                _lastTimestampMs = 0.0;
                Subscribe();
            }
            else
            {
                Unsubscribe();
            }

            _version++;
        }

        internal static void SetThreshold(int milliseconds)
        {
            var normalized = NormalizeThreshold(milliseconds);
            if (Math.Abs(_thresholdMs - normalized) < 0.001) return;

            _thresholdMs = normalized;
            EditorPrefs.SetInt(ThresholdPrefKey, (int)Math.Round(normalized));
            _version++;
        }

        internal static void Clear()
        {
            RecordedSpikes.Clear();
            _totalRecorded = 0;
            _totalMs = 0.0;
            _maxMs = 0.0;
            _count100 = 0;
            _count250 = 0;
            _count500 = 0;
            _version++;
        }

        private static double NormalizeThreshold(int milliseconds)
        {
            var best = ThresholdOptions[0];
            var bestDistance = int.MaxValue;
            foreach (var option in ThresholdOptions)
            {
                var distance = Math.Abs(option - milliseconds);
                if (distance >= bestDistance) continue;
                best = option;
                bestDistance = distance;
            }

            return best;
        }

        private static void Subscribe()
        {
            if (_subscribed) return;
            EditorApplication.update += OnUpdate;
            _subscribed = true;
        }

        private static void Unsubscribe()
        {
            if (!_subscribed) return;
            EditorApplication.update -= OnUpdate;
            _subscribed = false;
        }

        private static void OnUpdate()
        {
            var now = Clock.Elapsed.TotalMilliseconds;
            if (_lastTimestampMs <= 0.0)
            {
                _lastTimestampMs = now;
                return;
            }

            var delta = now - _lastTimestampMs;
            _lastTimestampMs = now;
            if (delta < MinRecordMs) return;

            Record(new StallSpike(DateTime.Now, delta, EditorApplication.isCompiling, EditorApplication.isUpdating,
                BuildPipeline.isBuildingPlayer, EditorApplication.isPlaying));
        }

        private static void Record(StallSpike spike)
        {
            RecordedSpikes.Add(spike);
            if (RecordedSpikes.Count > MaxSpikes) RecordedSpikes.RemoveAt(0);

            _totalRecorded++;
            _totalMs += spike.DurationMs;
            if (spike.DurationMs > _maxMs) _maxMs = spike.DurationMs;
            if (spike.DurationMs > 100.0) _count100++;
            if (spike.DurationMs > 250.0) _count250++;
            if (spike.DurationMs > 500.0) _count500++;
            _version++;
        }
    }
}
