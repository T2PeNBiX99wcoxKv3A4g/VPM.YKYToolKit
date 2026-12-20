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
            // Make sure the localization assets are loaded before the C#-built labels ask for their strings.
            rootVisualElement.UILocalize(false);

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

            var root = new VisualElement();
            root.AddToClassList("root");
            var theme = AssetDatabase.LoadAssetAtPath<StyleSheet>(ThemePath);
            if (theme != null) root.styleSheets.Add(theme);
            YkyTheme.Apply(root);
            rootVisualElement.Add(root);

            var tabBar = new VisualElement();
            tabBar.AddToClassList("yky-toolbar");
            tabBar.style.marginBottom = 4f;
            AddTabButton(tabBar, 0, "label.performance.tab.overview", "Overview");
            AddTabButton(tabBar, 1, "label.performance.tab.scenes", "Scene Complexity");
            AddTabButton(tabBar, 2, "label.performance.tab.projects", "Project Assets");
            root.Add(tabBar);

            var tabContent = new VisualElement();
            tabContent.style.flexGrow = 1f;
            tabContent.style.minHeight = 0f;
            root.Add(tabContent);

            var overview = BuildOverviewTab();
            var scenes = BuildSceneTab();
            var projects = BuildProjectTab();
            _tabPages.Add(overview);
            _tabPages.Add(scenes);
            _tabPages.Add(projects);
            foreach (var page in _tabPages) tabContent.Add(page);
            SelectTab(0);

            ResetLiveSamples();
            UpdateLive();
            UpdateStallState(true);

            rootVisualElement.schedule.Execute(UpdateLive).Every(RefreshIntervalMs);
        }

        private void OnDestroy() => DisposeProcess();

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

        private void AddTabButton(VisualElement parent, int index, string key, string fallback)
        {
            var button = new Button(() => SelectTab(index))
            {
                text = PerformanceText.L(key, fallback)
            };
            button.style.minWidth = 110f;
            button.style.marginRight = 4f;
            _tabButtons.Add(button);
            parent.Add(button);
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
