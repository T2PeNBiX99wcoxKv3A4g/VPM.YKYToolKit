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
