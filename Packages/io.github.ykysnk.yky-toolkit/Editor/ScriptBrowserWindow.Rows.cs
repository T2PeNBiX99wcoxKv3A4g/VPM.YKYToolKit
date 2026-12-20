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
            row.style.flexDirection = FlexDirection.Row;
            row.style.alignItems = Align.Center;
            row.style.height = 24f;
            row.style.paddingRight = 6f;

            var name = new Label { name = "folder-name" };
            name.style.flexGrow = 1f;
            name.style.flexShrink = 1f;
            name.style.minWidth = 0f;
            name.style.fontSize = 11f;
            name.style.overflow = Overflow.Hidden;
            name.style.whiteSpace = WhiteSpace.NoWrap;
            row.Add(name);

            var count = new Label { name = "folder-count" };
            count.style.minWidth = 32f;
            count.style.fontSize = 10f;
            count.style.unityTextAlign = TextAnchor.MiddleRight;
            count.style.color = new Color(0.62f, 0.68f, 0.78f, 1f);
            count.style.flexShrink = 0f;
            row.Add(count);

            var lines = new Label { name = "folder-lines" };
            lines.style.minWidth = 54f;
            lines.style.fontSize = 10f;
            lines.style.unityTextAlign = TextAnchor.MiddleRight;
            lines.style.color = new Color(0.58f, 0.62f, 0.70f, 1f);
            lines.style.flexShrink = 0f;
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
            row.style.flexDirection = FlexDirection.Column;
            row.style.justifyContent = Justify.Center;
            row.style.height = 48f;
            row.style.paddingLeft = 8f;
            row.style.paddingRight = 8f;
            row.style.paddingTop = 3f;
            row.style.paddingBottom = 3f;
            row.style.borderBottomWidth = 1f;
            row.style.borderBottomColor = new Color(128f / 255f, 128f / 255f, 128f / 255f, 0.22f);

            var top = new VisualElement();
            top.style.flexDirection = FlexDirection.Row;
            top.style.alignItems = Align.Center;

            var fileName = new Label { name = "file-name" };
            fileName.style.fontSize = 11f;
            fileName.style.unityFontStyleAndWeight = FontStyle.Bold;
            fileName.style.flexShrink = 1f;
            fileName.style.minWidth = 0f;
            fileName.style.overflow = Overflow.Hidden;
            fileName.style.whiteSpace = WhiteSpace.NoWrap;
            fileName.style.marginRight = 6f;
            top.Add(fileName);

            var badge = new Label { name = "kind" };
            badge.style.height = 18f;
            badge.style.minWidth = 84f;
            badge.style.paddingLeft = 4f;
            badge.style.paddingRight = 4f;
            badge.style.marginRight = 6f;
            badge.style.fontSize = 9f;
            badge.style.unityFontStyleAndWeight = FontStyle.Bold;
            badge.style.unityTextAlign = TextAnchor.MiddleCenter;
            badge.style.flexShrink = 0f;
            top.Add(badge);

            var sourceBadge = new Label { name = "source" };
            sourceBadge.style.height = 18f;
            sourceBadge.style.minWidth = 52f;
            sourceBadge.style.paddingLeft = 4f;
            sourceBadge.style.paddingRight = 4f;
            sourceBadge.style.marginRight = 6f;
            sourceBadge.style.fontSize = 9f;
            sourceBadge.style.unityFontStyleAndWeight = FontStyle.Bold;
            sourceBadge.style.unityTextAlign = TextAnchor.MiddleCenter;
            sourceBadge.style.flexShrink = 0f;
            top.Add(sourceBadge);

            var folder = new Label { name = "folder" };
            folder.style.fontSize = 10f;
            folder.style.color = new Color(0.62f, 0.68f, 0.78f, 1f);
            folder.style.flexGrow = 1f;
            folder.style.flexShrink = 1f;
            folder.style.minWidth = 0f;
            folder.style.overflow = Overflow.Hidden;
            folder.style.whiteSpace = WhiteSpace.NoWrap;
            top.Add(folder);

            var lineCount = new Label { name = "lines" };
            lineCount.style.fontSize = 10f;
            lineCount.style.color = new Color(0.58f, 0.62f, 0.70f, 1f);
            lineCount.style.minWidth = 52f;
            lineCount.style.unityTextAlign = TextAnchor.MiddleRight;
            lineCount.style.flexShrink = 0f;
            top.Add(lineCount);
            row.Add(top);

            var summary = new Label { name = "summary" };
            summary.style.fontSize = 10f;
            summary.style.color = new Color(0.68f, 0.68f, 0.68f, 1f);
            summary.style.whiteSpace = WhiteSpace.NoWrap;
            summary.style.overflow = Overflow.Hidden;
            summary.style.marginTop = 2f;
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
