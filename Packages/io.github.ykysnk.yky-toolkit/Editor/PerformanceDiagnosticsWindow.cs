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
    internal sealed partial class PerformanceDiagnosticsWindow : EditorWindow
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

    }
}
