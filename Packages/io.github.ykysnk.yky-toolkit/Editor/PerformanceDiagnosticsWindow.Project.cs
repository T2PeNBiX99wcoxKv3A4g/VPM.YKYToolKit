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
        // ------------------------------------------------------------------ project tab

        private void BindProjectTab(VisualElement tree)
        {
            var scanButton = tree.Q<Button>("projectScanButton");
            if (scanButton != null) scanButton.clicked += RunProjectScan;

            var copyButton = tree.Q<Button>("projectCopyButton");
            if (copyButton != null) copyButton.clicked += CopyProjectReport;

            var clearButton = tree.Q<Button>("projectClearButton");
            if (clearButton != null) clearButton.clicked += ClearProjectResults;

            _projectStatusLabel = tree.Q<Label>("projectStatusLabel");
            _projectSummaryLabel = tree.Q<Label>("projectSummaryLabel");
            if (_projectSummaryLabel != null)
                _projectSummaryLabel.text = PerformanceText.L("label.performance.project.summary.initial",
                    "No project asset scan yet. Press Scan Project Assets.");

            BindProjectListTabButton(tree.Q<Button>("projectAssetFilesTab"), 0);
            BindProjectListTabButton(tree.Q<Button>("projectAssetFoldersTab"), 1);
            BindProjectListTabButton(tree.Q<Button>("projectPackageFilesTab"), 2);
            BindProjectListTabButton(tree.Q<Button>("projectPackageFoldersTab"), 3);

            _projectListView = tree.Q<ListView>("projectListView");
            if (_projectListView != null)
            {
                _projectListView.makeItem = MakeProjectRow;
                _projectListView.bindItem = BindProjectRow;
                _projectListView.itemsSource = _visibleProjectRows;
            }

            _projectListEmptyLabel = tree.Q<Label>("projectListEmptyLabel");

            SyncProjectListTabButtons();
            UpdateProjectEmptyState();
        }

        private void BindProjectListTabButton(Button? button, int index)
        {
            if (button == null) return;
            button.clicked += () => SelectProjectListTab(index);
            _projectListTabButtons.Add(button);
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
            row.AddToClassList("pdw-project-row");
            row.pickingMode = PickingMode.Position;

            var sizeBadge = new Label { name = "size" };
            sizeBadge.AddToClassList("pdw-project-row__size");
            row.Add(sizeBadge);

            var content = new VisualElement { name = "content" };
            content.AddToClassList("pdw-row-content");
            row.Add(content);

            var title = new Label { name = "title" };
            title.AddToClassList("pdw-row-title");
            content.Add(title);

            var detail = new Label { name = "detail" };
            detail.AddToClassList("pdw-row-detail");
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

    }
}
