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

    }
}
