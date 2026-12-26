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
        private void CreateGUI()
        {
            rootVisualElement.Clear();
            titleContent = ToolkitIcons.Content(PerformanceText.L(TitleKey, TitleFallback), "resource-monitor");

            var tree = uxml!.CloneTree();
            tree.UILocalize(false);
            YkyTheme.Apply(tree);
            rootVisualElement.Add(tree);
            // The template wrapper is not a flex child of the window root by default, so the page would only be as
            // tall as its content instead of filling the window.
            tree.style.flexGrow = 1f;

            DisposeProcess();
            try
            {
                _process = Process.GetCurrentProcess();
            }
            catch (Exception)
            {
                _process = null;
            }

            _tabButtons.Clear();
            _tabPages.Clear();
            _sceneListTabButtons.Clear();
            _projectListTabButtons.Clear();
            _sceneResult = null;
            _projectResult = null;
            _visibleSceneRows.Clear();
            foreach (var set in _sceneRowSets) set.Clear();
            _visibleProjectRows.Clear();
            _sceneListTabIndex = 0;
            _projectListTabIndex = 0;
            _stallLastVersion = -1;
            _scanning = false;

            BindTabButton(tree.Q<Button>("overviewTab"), 0);
            BindTabButton(tree.Q<Button>("scenesTab"), 1);
            BindTabButton(tree.Q<Button>("projectsTab"), 2);

            _tabPages.Add(tree.Q<VisualElement>("overviewPage")!);
            _tabPages.Add(tree.Q<VisualElement>("scenePage")!);
            _tabPages.Add(tree.Q<VisualElement>("projectPage")!);

            BindOverviewTab(tree);
            BindSceneTab(tree);
            BindProjectTab(tree);
            SelectTab(0);

            PerformanceDiagnosticsCache.Changed -= OnDiagnosticsCacheChanged;
            PerformanceDiagnosticsCache.Changed += OnDiagnosticsCacheChanged;
            RestoreCachedResults();

            ResetLiveSamples();
            UpdateLive();
            UpdateStallState(true);

            rootVisualElement.schedule.Execute(UpdateLive).Every(RefreshIntervalMs);
        }

        private void OnDestroy()
        {
            PerformanceDiagnosticsCache.Changed -= OnDiagnosticsCacheChanged;
            DisposeProcess();
        }

        private void OnDiagnosticsCacheChanged()
        {
            if (this == null) return;

            var scene = PerformanceDiagnosticsCache.SceneResult;
            if (!ReferenceEquals(_sceneResult, scene))
            {
                ApplySceneResult(scene);
                if (scene == null && _sceneStatusLabel != null)
                    _sceneStatusLabel.text = PerformanceText.L("label.performance.scene.status.cleared",
                        "Scene scan results cleared.");
            }

            var project = PerformanceDiagnosticsCache.ProjectResult;
            if (!ReferenceEquals(_projectResult, project))
            {
                ApplyProjectResult(project);
                if (project == null && _projectStatusLabel != null)
                    _projectStatusLabel.text = PerformanceText.L("label.performance.project.status.cleared",
                        "Project asset scan results cleared.");
            }
        }

        private void RestoreCachedResults()
        {
            var scene = PerformanceDiagnosticsCache.SceneResult;
            if (scene != null)
            {
                ApplySceneResult(scene);
                SetSceneStatus(SceneResultStatusText(scene));
            }

            var project = PerformanceDiagnosticsCache.ProjectResult;
            if (project != null)
            {
                ApplyProjectResult(project);
                SetProjectStatus(ProjectResultStatusText(project));
            }
        }

        private void DisposeProcess()
        {
            if (_process == null) return;
            try
            {
                _process.Dispose();
            }
            catch (Exception)
            {
                // Ignore a process handle that is already gone.
            }

            _process = null;
        }

        private void BindTabButton(Button? button, int index)
        {
            if (button == null) return;
            button.clicked += () => SelectTab(index);
            _tabButtons.Add(button);
        }

        private void SelectTab(int index)
        {
            for (var i = 0; i < _tabPages.Count; i++)
                _tabPages[i].style.display = i == index ? DisplayStyle.Flex : DisplayStyle.None;

            for (var i = 0; i < _tabButtons.Count; i++)
            {
                if (i == index)
                    _tabButtons[i].AddToClassList("yky-button--primary");
                else
                    _tabButtons[i].RemoveFromClassList("yky-button--primary");
            }
        }

    }
}
