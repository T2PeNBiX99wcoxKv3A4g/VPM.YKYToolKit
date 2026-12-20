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
        // ------------------------------------------------------------------ scene tab

        private VisualElement BuildSceneTab()
        {
            var tab = new VisualElement();
            tab.style.flexGrow = 1f;
            tab.style.minHeight = 0f;
            tab.style.flexDirection = FlexDirection.Column;

            var toolbar = new VisualElement();
            toolbar.AddToClassList("yky-toolbar");

            _sceneScopeChoices = new List<string>
            {
                PerformanceText.L("label.performance.scene.scope.active", "Active scene"),
                PerformanceText.L("label.performance.scene.scope.all", "All open scenes")
            };
            _sceneScopePopup = new PopupField<string>(string.Empty, _sceneScopeChoices, 0);
            _sceneScopePopup.style.marginTop = 0f;
            _sceneScopePopup.style.marginBottom = 0f;
            _sceneScopePopup.style.marginLeft = 0f;
            _sceneScopePopup.style.marginRight = 8f;
            _sceneScopePopup.style.minWidth = 170f;
            toolbar.Add(_sceneScopePopup);

            var scanButton = new Button(RunSceneScan)
            {
                text = PerformanceText.L("label.performance.scene.action.scan", "Scan Open Scenes")
            };
            scanButton.AddToClassList("yky-button--primary");
            toolbar.Add(scanButton);

            var copyButton = new Button(CopySceneReport)
            {
                text = PerformanceText.L("label.performance.action.copy_report", "Copy Report")
            };
            copyButton.AddToClassList("yky-button--icon");
            copyButton.AddToClassList("yky-button--copy");
            toolbar.Add(copyButton);

            var clearButton = new Button(ClearSceneResults)
            {
                text = PerformanceText.L("label.performance.action.clear", "Clear")
            };
            toolbar.Add(clearButton);
            tab.Add(toolbar);

            _sceneStatusLabel = new Label(string.Empty);
            _sceneStatusLabel.AddToClassList("yky-hint");
            _sceneStatusLabel.style.marginLeft = 2f;
            _sceneStatusLabel.style.marginBottom = 4f;
            tab.Add(_sceneStatusLabel);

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
            var summaryTitle = new Label(PerformanceText.L("label.performance.scene.summary.title", "Scene Summary"));
            summaryTitle.AddToClassList("yky-section");
            summaryTitle.style.marginTop = 0f;
            summaryCard.Add(summaryTitle);
            _sceneSummaryLabel = new Label(PerformanceText.L("label.performance.scene.summary.initial",
                "No scene scan yet. Choose a scope and press Scan Open Scenes."));
            _sceneSummaryLabel.style.fontSize = 11f;
            _sceneSummaryLabel.style.whiteSpace = WhiteSpace.Normal;
            _sceneSummaryLabel.style.marginBottom = 6f;
            summaryCard.Add(_sceneSummaryLabel);
            var scoreHint = new Label(PerformanceText.L("label.performance.scene.advice.score_hint",
                "Score = objects + components + renderers x5 + skinned x10 + triangles/1000 (roots add materials x2). Higher is heavier."));
            scoreHint.AddToClassList("yky-hint");
            scoreHint.style.whiteSpace = WhiteSpace.Normal;
            summaryCard.Add(scoreHint);
            leftScroll.Add(summaryCard);

            var adviceCard = new VisualElement();
            adviceCard.AddToClassList("yky-card");
            var adviceTitle = new Label(PerformanceText.L("label.performance.scene.advice.title", "Hints & Thresholds"));
            adviceTitle.AddToClassList("yky-section");
            adviceTitle.style.marginTop = 0f;
            adviceCard.Add(adviceTitle);
            _sceneAdviceContainer = new VisualElement();
            adviceCard.Add(_sceneAdviceContainer);
            SetContainerHint(_sceneAdviceContainer,
                PerformanceText.L("label.performance.scene.advice.initial", "Threshold hints appear after a scan."));
            leftScroll.Add(adviceCard);
            left.Add(leftScroll);
            columns.Add(left);

            var right = new VisualElement();
            right.AddToClassList("yky-column");
            right.style.flexGrow = 58f;
            right.style.marginRight = 0f;

            var listTabs = new VisualElement();
            listTabs.AddToClassList("yky-toolbar");
            AddSceneListTabButton(listTabs, 0, "label.performance.scene.tab.roots", "Heaviest Roots");
            AddSceneListTabButton(listTabs, 1, "label.performance.scene.tab.objects", "Heaviest GameObjects");
            AddSceneListTabButton(listTabs, 2, "label.performance.scene.tab.subtrees", "Heaviest Subtrees");
            right.Add(listTabs);

            var listContainer = new VisualElement();
            listContainer.style.flexGrow = 1f;
            listContainer.style.minHeight = 0f;
            listContainer.style.flexDirection = FlexDirection.Column;

            _sceneListView = new ListView
            {
                itemsSource = _visibleSceneRows,
                virtualizationMethod = CollectionVirtualizationMethod.DynamicHeight,
                showAlternatingRowBackgrounds = AlternatingRowBackground.None,
                makeItem = MakeSceneRow,
                bindItem = BindSceneRow
            };
            _sceneListView.AddToClassList("yky-list");
            _sceneListView.style.flexGrow = 1f;
            _sceneListView.style.minHeight = 120f;
            _sceneListView.tooltip = PerformanceText.L("label.performance.scene.list.hint",
                "Click a row to select and ping the object in the scene.");
            listContainer.Add(_sceneListView);

            _sceneListEmptyLabel = new Label(PerformanceText.L("label.performance.scene.empty.initial",
                "Run a scene scan to rank the heaviest roots, GameObjects and subtrees."));
            _sceneListEmptyLabel.AddToClassList("yky-list-empty");
            _sceneListEmptyLabel.style.whiteSpace = WhiteSpace.Normal;
            listContainer.Add(_sceneListEmptyLabel);
            right.Add(listContainer);
            columns.Add(right);

            tab.Add(columns);
            SyncSceneListTabButtons();
            UpdateSceneEmptyState();
            return tab;
        }

        private void AddSceneListTabButton(VisualElement parent, int index, string key, string fallback)
        {
            var button = new Button(() => SelectSceneListTab(index))
            {
                text = PerformanceText.L(key, fallback)
            };
            button.style.marginRight = 4f;
            _sceneListTabButtons.Add(button);
            parent.Add(button);
        }

        private void SelectSceneListTab(int index)
        {
            _sceneListTabIndex = Mathf.Clamp(index, 0, 2);
            SyncSceneListTabButtons();
            _visibleSceneRows.Clear();
            _visibleSceneRows.AddRange(_sceneRowSets[_sceneListTabIndex]);
            if (_sceneListView != null)
            {
                _sceneListView.itemsSource = _visibleSceneRows;
                _sceneListView.Rebuild();
            }

            UpdateSceneEmptyState();
        }

        private void SyncSceneListTabButtons()
        {
            for (var i = 0; i < _sceneListTabButtons.Count; i++)
            {
                if (i == _sceneListTabIndex)
                    _sceneListTabButtons[i].AddToClassList("yky-button--primary");
                else
                    _sceneListTabButtons[i].RemoveFromClassList("yky-button--primary");
            }
        }

        private void UpdateSceneEmptyState()
        {
            if (_sceneListView == null || _sceneListEmptyLabel == null) return;

            var hasRows = _visibleSceneRows.Count > 0;
            _sceneListView.style.display = hasRows ? DisplayStyle.Flex : DisplayStyle.None;
            _sceneListEmptyLabel.style.display = hasRows ? DisplayStyle.None : DisplayStyle.Flex;
            if (hasRows) return;

            if (_sceneResult == null)
                _sceneListEmptyLabel.text = PerformanceText.L("label.performance.scene.empty.initial",
                    "Run a scene scan to rank the heaviest roots, GameObjects and subtrees.");
            else if (_sceneResult.Empty)
                _sceneListEmptyLabel.text = PerformanceText.L("label.performance.scene.empty.empty_scan",
                    "No loaded scenes were found to scan.");
            else if (_sceneResult.Cancelled)
                _sceneListEmptyLabel.text = PerformanceText.L("label.performance.scene.empty.cancelled",
                    "Scan was cancelled before any entries were ranked.");
            else
                _sceneListEmptyLabel.text = PerformanceText.L("label.performance.scene.empty.none",
                    "No entries in this category.");
        }

        private VisualElement MakeSceneRow()
        {
            var row = new VisualElement();
            row.pickingMode = PickingMode.Position;
            row.style.flexDirection = FlexDirection.Row;
            row.style.alignItems = Align.FlexStart;
            row.style.paddingLeft = 8f;
            row.style.paddingRight = 8f;
            row.style.paddingTop = 6f;
            row.style.paddingBottom = 6f;
            row.style.borderBottomWidth = 1f;
            row.style.borderBottomColor = RowBorderColor;

            var badge = new Label { name = "badge" };
            badge.style.minWidth = 46f;
            badge.style.height = 18f;
            badge.style.marginRight = 8f;
            badge.style.marginTop = 1f;
            badge.style.fontSize = 9f;
            badge.style.unityFontStyleAndWeight = FontStyle.Bold;
            badge.style.unityTextAlign = TextAnchor.MiddleCenter;
            row.Add(badge);

            var content = new VisualElement { name = "content" };
            content.style.flexGrow = 1f;
            content.style.flexShrink = 1f;
            content.style.minWidth = 0f;
            row.Add(content);

            var title = new Label { name = "title" };
            title.style.fontSize = 11f;
            title.style.unityFontStyleAndWeight = FontStyle.Bold;
            title.style.whiteSpace = WhiteSpace.Normal;
            title.style.marginBottom = 2f;
            content.Add(title);

            var detail = new Label { name = "detail" };
            detail.style.fontSize = 10f;
            detail.style.color = DetailTextColor;
            detail.style.whiteSpace = WhiteSpace.Normal;
            detail.style.marginBottom = 1f;
            content.Add(detail);

            var path = new Label { name = "path" };
            path.style.fontSize = 9f;
            path.style.color = PathTextColor;
            path.style.whiteSpace = WhiteSpace.Normal;
            content.Add(path);

            row.RegisterCallback<ClickEvent>(_ =>
            {
                if (row.userData is SceneRankRow item) FocusSceneRow(item);
            });

            return row;
        }

        private void BindSceneRow(VisualElement element, int index)
        {
            var badge = element.Q<Label>("badge");
            var title = element.Q<Label>("title");
            var detail = element.Q<Label>("detail");
            var path = element.Q<Label>("path");

            if (index < 0 || index >= _visibleSceneRows.Count || badge == null || title == null ||
                detail == null || path == null)
            {
                element.userData = null;
                element.tooltip = string.Empty;
                if (badge != null) badge.text = string.Empty;
                if (title != null) title.text = string.Empty;
                if (detail != null) detail.text = string.Empty;
                if (path != null) path.text = string.Empty;
                return;
            }

            var item = _visibleSceneRows[index];
            element.userData = item;

            var color = SeverityColor(item.Severity);
            badge.text = SeverityLabel(item.Severity);
            badge.style.color = color;
            badge.style.backgroundColor = new Color(color.r, color.g, color.b, 0.18f);

            title.text = PerformanceText.Lf("label.performance.scene.row.title", "{0}  |  scene: {1}",
                item.Title, item.SceneName);
            detail.text = BuildSceneRowDetail(item, _sceneListTabIndex);
            path.text = item.HierarchyPath;
            element.tooltip = item.HierarchyPath + "\n" + detail.text;
        }

        private static string BuildSceneRowDetail(SceneRankRow row, int kind)
        {
            switch (kind)
            {
                case 0:
                    return PerformanceText.Lf("label.performance.scene.detail.root",
                        "{0} objects | {1} components | {2} renderers ({3} skinned) | {4} triangles | {5} materials | depth {6} | score {7}",
                        N(row.SubtreeObjects), N(row.SubtreeComponents), N(row.SubtreeRenderers),
                        N(row.SubtreeSkinnedRenderers), N(row.SubtreeTriangles), N(row.SubtreeMaterials),
                        N(row.MaxDepth), ScoreText(row.Score));
                case 1:
                    return PerformanceText.Lf("label.performance.scene.detail.object",
                        "{0} components | {1} renderers ({2} skinned) | {3} triangles | {4} children | subtree {5} objects | score {6}",
                        N(row.DirectComponents), N(row.DirectRenderers), N(row.DirectSkinnedRenderers),
                        N(row.DirectTriangles), N(row.DirectChildren), N(row.SubtreeObjects), ScoreText(row.Score));
                default:
                    return PerformanceText.Lf("label.performance.scene.detail.subtree",
                        "{0} objects | {1} components | {2} renderers ({3} skinned) | {4} triangles | depth {5} | score {6}",
                        N(row.SubtreeObjects), N(row.SubtreeComponents), N(row.SubtreeRenderers),
                        N(row.SubtreeSkinnedRenderers), N(row.SubtreeTriangles), N(row.MaxDepth), ScoreText(row.Score));
            }
        }

        private void FocusSceneRow(SceneRankRow row)
        {
            if (row.Target == null)
            {
                SetSceneStatus(PerformanceText.L("label.performance.scene.status.stale",
                    "The scanned object no longer exists; run the scan again."));
                return;
            }

            Selection.activeObject = row.Target;
            EditorGUIUtility.PingObject(row.Target);
        }

    }
}
