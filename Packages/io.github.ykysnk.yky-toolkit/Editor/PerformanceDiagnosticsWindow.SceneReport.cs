using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Text;
using Cysharp.Threading.Tasks;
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
        private void RunSceneScan() => RunSceneScanAsync().Forget();

        private async UniTask RunSceneScanAsync()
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
                var result = await scanner.ScanAsync(scope);
                PerformanceDiagnosticsCache.SetSceneResult(result);
                if (this == null) return;
                SetSceneStatus(SceneResultStatusText(result));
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

        private static string SceneResultStatusText(SceneComplexityResult result)
        {
            if (result.Cancelled)
                return PerformanceText.L("label.performance.scene.status.cancelled",
                    "Scene scan cancelled; partial totals are shown.");
            if (result.Empty)
                return PerformanceText.L("label.performance.scene.status.empty",
                    "No loaded scenes were found to scan.");
            return PerformanceText.Lf("label.performance.scene.status.done",
                "Scene scan complete in {0:0.00} s.", result.ElapsedSeconds);
        }

        private void ApplySceneResult(SceneComplexityResult? result)
        {
            _sceneResult = result;

            _sceneRowSets[0].Clear();
            _sceneRowSets[1].Clear();
            _sceneRowSets[2].Clear();
            if (result != null)
            {
                _sceneRowSets[0].AddRange(result.HeaviestRoots);
                _sceneRowSets[1].AddRange(result.HeaviestGameObjects);
                _sceneRowSets[2].AddRange(result.HeaviestSubtrees);
                if (_sceneScopePopup != null && _sceneScopeChoices.Count > 1)
                    _sceneScopePopup.SetValueWithoutNotify(_sceneScopeChoices[
                        result.Scope == PerformanceSceneScope.AllOpenScenes ? 1 : 0]);
            }

            SelectSceneListTab(_sceneListTabIndex);

            if (_sceneSummaryLabel == null || _sceneAdviceContainer == null) return;

            if (result == null)
            {
                _sceneSummaryLabel.text = PerformanceText.L("label.performance.scene.summary.initial",
                    "No scene scan yet. Choose a scope and press Scan Open Scenes.");
                SetContainerHint(_sceneAdviceContainer,
                    PerformanceText.L("label.performance.scene.advice.initial", "Threshold hints appear after a scan."));
                return;
            }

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
            hint.AddToClassList("pdw-wrap");
            hint.AddToClassList("pdw-small-hint");
            container.Add(hint);
        }

        private static void AddAdviceRow(VisualElement parent, PerformanceSeverity severity, string text)
        {
            var row = new VisualElement();
            row.AddToClassList("pdw-advice-row");

            var badge = new Label(SeverityLabel(severity));
            badge.AddToClassList("pdw-advice-row__badge");
            var color = SeverityColor(severity);
            badge.style.color = color;
            badge.style.backgroundColor = new Color(color.r, color.g, color.b, 0.18f);
            row.Add(badge);

            var label = new Label(text);
            label.AddToClassList("pdw-advice-row__label");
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
            PerformanceDiagnosticsCache.ClearSceneResult();
            ApplySceneResult(PerformanceDiagnosticsCache.SceneResult);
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

    }
}
