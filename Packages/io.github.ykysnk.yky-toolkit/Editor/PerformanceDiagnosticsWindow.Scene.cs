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

        private void BindSceneTab(VisualElement tree)
        {
            _sceneScopeChoices = new List<string>
            {
                PerformanceText.L("label.performance.scene.scope.active", "Active scene"),
                PerformanceText.L("label.performance.scene.scope.all", "All open scenes")
            };
            _sceneScopePopup = new PopupField<string>(string.Empty, _sceneScopeChoices, 0);
            _sceneScopePopup.AddToClassList("pdw-scope-popup");
            tree.Q<VisualElement>("sceneScopeHost")?.Add(_sceneScopePopup);

            var scanButton = tree.Q<Button>("sceneScanButton");
            if (scanButton != null) scanButton.clicked += RunSceneScan;

            var copyButton = tree.Q<Button>("sceneCopyButton");
            if (copyButton != null) copyButton.clicked += CopySceneReport;

            var clearButton = tree.Q<Button>("sceneClearButton");
            if (clearButton != null) clearButton.clicked += ClearSceneResults;

            _sceneStatusLabel = tree.Q<Label>("sceneStatusLabel");

            _sceneSummaryLabel = tree.Q<Label>("sceneSummaryLabel");
            if (_sceneSummaryLabel != null)
                _sceneSummaryLabel.text = PerformanceText.L("label.performance.scene.summary.initial",
                    "No scene scan yet. Choose a scope and press Scan Open Scenes.");
            _sceneAdviceContainer = tree.Q<VisualElement>("sceneAdviceContainer");
            if (_sceneAdviceContainer != null)
                SetContainerHint(_sceneAdviceContainer,
                    PerformanceText.L("label.performance.scene.advice.initial", "Threshold hints appear after a scan."));

            BindSceneListTabButton(tree.Q<Button>("sceneRootsTab"), 0);
            BindSceneListTabButton(tree.Q<Button>("sceneObjectsTab"), 1);
            BindSceneListTabButton(tree.Q<Button>("sceneSubtreesTab"), 2);

            _sceneListView = tree.Q<ListView>("sceneListView");
            if (_sceneListView != null)
            {
                _sceneListView.makeItem = MakeSceneRow;
                _sceneListView.bindItem = BindSceneRow;
                _sceneListView.itemsSource = _visibleSceneRows;
            }

            _sceneListEmptyLabel = tree.Q<Label>("sceneListEmptyLabel");

            SyncSceneListTabButtons();
            UpdateSceneEmptyState();
        }

        private void BindSceneListTabButton(Button? button, int index)
        {
            if (button == null) return;
            button.clicked += () => SelectSceneListTab(index);
            _sceneListTabButtons.Add(button);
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
            row.AddToClassList("pdw-scene-row");
            row.pickingMode = PickingMode.Position;

            var badge = new Label { name = "badge" };
            badge.AddToClassList("pdw-scene-row__badge");
            row.Add(badge);

            var content = new VisualElement { name = "content" };
            content.AddToClassList("pdw-row-content");
            row.Add(content);

            var title = new Label { name = "title" };
            title.AddToClassList("pdw-scene-row__title");
            content.Add(title);

            var detail = new Label { name = "detail" };
            detail.AddToClassList("pdw-scene-row__detail");
            content.Add(detail);

            var path = new Label { name = "path" };
            path.AddToClassList("pdw-scene-row__path");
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
