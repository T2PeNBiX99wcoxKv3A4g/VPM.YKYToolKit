using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using io.github.ykysnk.Localization.Editor;
using io.github.ykysnk.utils;
using UnityEditor;
using UnityEditor.UIElements;
using UnityEngine;
using UnityEngine.UIElements;
using Object = UnityEngine.Object;

namespace io.github.ykysnk.ykyToolkit.Editor
{
    internal sealed partial class ScriptBrowserWindow : EditorWindow
    {
        private static VisualElement CreateFolderRow()
        {
            var row = new VisualElement();
            row.AddToClassList("script-browser-folder-row");

            var name = new Label { name = "folder-name" };
            name.AddToClassList("script-browser-folder-row__name");
            row.Add(name);

            var count = new Label { name = "folder-count" };
            count.AddToClassList("script-browser-folder-row__count");
            row.Add(count);

            var lines = new Label { name = "folder-lines" };
            lines.AddToClassList("script-browser-folder-row__lines");
            row.Add(lines);
            return row;
        }

        private void BindFolderRow(VisualElement element, int index)
        {
            var name = element.Q<Label>("folder-name");
            var count = element.Q<Label>("folder-count");
            var lines = element.Q<Label>("folder-lines");
            if (name == null || count == null || lines == null) return;

            if (index < 0 || index >= _visibleFolderRows.Count)
            {
                name.text = string.Empty;
                count.text = string.Empty;
                lines.text = string.Empty;
                element.tooltip = string.Empty;
                return;
            }

            var node = _visibleFolderRows[index];
            var isRoot = node.IsRoot;
            var isCombined = node.IsCombined;
            if (isCombined)
                name.text = ScriptBrowserText.L("label.script_browser.folder.all_sources", "All Sources");
            else if (isRoot)
                name.text = node.Source == ScriptBrowserSource.Assets
                    ? ScriptBrowserText.L("label.script_browser.folder.all_assets", "All Assets")
                    : ScriptBrowserText.L("label.script_browser.folder.all_packages", "All Packages");
            else
                name.text = node.DisplayName;

            name.style.unityFontStyleAndWeight = isRoot || isCombined ? FontStyle.Bold : FontStyle.Normal;
            name.style.paddingLeft = 6f + node.Depth * 12f;
            count.text = node.ScriptCount.ToString(CultureInfo.InvariantCulture);
            lines.text = node.TotalLines.ToString(CultureInfo.InvariantCulture);
            var pathText = isCombined
                ? ScriptBrowserText.L("label.script_browser.folder.all_sources", "All Sources")
                : node.FolderPath;
            element.tooltip = ScriptBrowserText.Lf("label.script_browser.folder.tooltip",
                "{0}\nScripts: {1} | Lines: {2}", pathText, node.ScriptCount, node.TotalLines);
        }

        private VisualElement CreateScriptRow()
        {
            var row = new VisualElement();
            row.AddToClassList("script-browser-script-row");

            var top = new VisualElement();
            top.AddToClassList("script-browser-script-row__top");

            var fileName = new Label { name = "file-name" };
            fileName.AddToClassList("script-browser-script-row__name");
            top.Add(fileName);

            var badge = new Label { name = "kind" };
            badge.AddToClassList("script-browser-script-row__badge");
            badge.AddToClassList("script-browser-script-row__badge--kind");
            top.Add(badge);

            var sourceBadge = new Label { name = "source" };
            sourceBadge.AddToClassList("script-browser-script-row__badge");
            sourceBadge.AddToClassList("script-browser-script-row__badge--source");
            top.Add(sourceBadge);

            var folder = new Label { name = "folder" };
            folder.AddToClassList("script-browser-script-row__folder");
            top.Add(folder);

            var lineCount = new Label { name = "lines" };
            lineCount.AddToClassList("script-browser-script-row__lines");
            top.Add(lineCount);
            row.Add(top);

            var summary = new Label { name = "summary" };
            summary.AddToClassList("script-browser-script-row__summary");
            row.Add(summary);

            row.RegisterCallback<MouseDownEvent>(evt =>
            {
                if (evt.button != 0 || evt.clickCount != 2) return;
                if (row.userData is ScriptBrowserEntry entry) OpenScript(entry);
            });
            return row;
        }

        private void BindScriptRow(VisualElement element, int index)
        {
            var fileName = element.Q<Label>("file-name");
            var badge = element.Q<Label>("kind");
            var sourceBadge = element.Q<Label>("source");
            var folder = element.Q<Label>("folder");
            var lineCount = element.Q<Label>("lines");
            var summary = element.Q<Label>("summary");
            if (fileName == null || badge == null || sourceBadge == null || folder == null || lineCount == null ||
                summary == null) return;

            if (index < 0 || index >= _visibleEntries.Count)
            {
                element.userData = null;
                element.tooltip = string.Empty;
                fileName.text = string.Empty;
                badge.text = string.Empty;
                sourceBadge.text = string.Empty;
                folder.text = string.Empty;
                lineCount.text = string.Empty;
                summary.text = string.Empty;
                return;
            }

            var entry = _visibleEntries[index];
            element.userData = entry;
            element.tooltip = entry.AssetPath + "\n" + entry.Summary;

            fileName.text = entry.FileName;
            badge.text = entry.KindBadge;
            var color = KindColor(entry.Kind);
            badge.style.color = color;
            badge.style.backgroundColor = new Color(color.r, color.g, color.b, 0.18f);
            sourceBadge.text = SourceLabel(entry.Source);
            var sourceColor = SourceColor(entry.Source);
            sourceBadge.style.color = sourceColor;
            sourceBadge.style.backgroundColor = new Color(sourceColor.r, sourceColor.g, sourceColor.b, 0.18f);
            folder.text = entry.FolderDisplay;
            lineCount.text = entry.LineCount.ToString(CultureInfo.InvariantCulture);
            summary.text = string.IsNullOrEmpty(entry.SearchMatchLine)
                ? entry.ShortSummary
                : ScriptBrowserText.Lf("label.script_browser.row.match_prefix", "Match: {0}",
                    entry.SearchMatchLine);
        }

        private static string SourceLabel(ScriptBrowserSource source) => source == ScriptBrowserSource.Assets
            ? ScriptBrowserText.L("label.script_browser.source.assets", "Assets")
            : ScriptBrowserText.L("label.script_browser.source.packages", "Packages");

        private static Color SourceColor(ScriptBrowserSource source) => source == ScriptBrowserSource.Assets
            ? new Color(0.45f, 0.68f, 0.95f)
            : new Color(0.76f, 0.60f, 0.94f);

        private static Color KindColor(string kind) => kind switch
        {
            "EditorWindow" => new Color(0.55f, 0.72f, 0.95f),
            "Editor" => new Color(0.68f, 0.62f, 0.96f),
            "PropertyDrawer" => new Color(0.68f, 0.62f, 0.96f),
            "Editor Utility" => new Color(0.55f, 0.78f, 0.95f),
            "AssetPostprocessor" => new Color(0.94f, 0.65f, 0.20f),
            "AssetModificationProcessor" => new Color(0.94f, 0.65f, 0.20f),
            "UdonSharpBehaviour" => new Color(0.32f, 0.82f, 0.78f),
            "StateMachineBehaviour" => new Color(0.94f, 0.78f, 0.30f),
            "MonoBehaviour" => new Color(0.45f, 0.82f, 0.55f),
            "ScriptableObject" => new Color(0.95f, 0.62f, 0.34f),
            "ScriptableSingleton" => new Color(0.95f, 0.62f, 0.34f),
            "Interface" => new Color(0.86f, 0.58f, 0.80f),
            "Enum" => new Color(0.86f, 0.58f, 0.80f),
            "Struct" => new Color(0.62f, 0.72f, 0.86f),
            "Record" => new Color(0.62f, 0.72f, 0.86f),
            "Delegate" => new Color(0.62f, 0.72f, 0.86f),
            "Static Class" => new Color(0.62f, 0.72f, 0.86f),
            "Class" => new Color(0.62f, 0.72f, 0.86f),
            _ => new Color(0.65f, 0.65f, 0.65f)
        };

    }
}
