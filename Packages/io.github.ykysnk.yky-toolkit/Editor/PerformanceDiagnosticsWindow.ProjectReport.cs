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
        private static string GetProjectFullPath(string assetPath)
        {
            var root = Path.GetDirectoryName(Application.dataPath);
            if (string.IsNullOrEmpty(root)) root = Application.dataPath;
            return Path.Combine(root!, assetPath.Replace('/', Path.DirectorySeparatorChar));
        }

        private void RunProjectScan() => RunProjectScanAsync().Forget();

        private async UniTask RunProjectScanAsync()
        {
            if (_scanning) return;
            _scanning = true;
            try
            {
                var scanner = new ProjectAssetScanner();
                var result = await scanner.ScanAsync();
                PerformanceDiagnosticsCache.SetProjectResult(result);
                if (this == null) return;
                SetProjectStatus(ProjectResultStatusText(result));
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

        private static string ProjectResultStatusText(ProjectAssetScanResult result) =>
            result.Cancelled
                ? PerformanceText.L("label.performance.project.status.cancelled",
                    "Project asset scan cancelled; partial totals are shown.")
                : PerformanceText.Lf("label.performance.project.status.done",
                    "Project asset scan complete in {0:0.00} s.", result.ElapsedSeconds);

        private void ApplyProjectResult(ProjectAssetScanResult? result)
        {
            _projectResult = result;
            SelectProjectListTab(_projectListTabIndex);
            if (_projectSummaryLabel == null) return;
            _projectSummaryLabel.text = result == null
                ? PerformanceText.L("label.performance.project.summary.initial",
                    "No project asset scan yet. Press Scan Project Assets.")
                : string.Join("\n", BuildProjectSummaryLines(result));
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
            PerformanceDiagnosticsCache.ClearProjectResult();
            ApplyProjectResult(PerformanceDiagnosticsCache.ProjectResult);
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

    }
}
