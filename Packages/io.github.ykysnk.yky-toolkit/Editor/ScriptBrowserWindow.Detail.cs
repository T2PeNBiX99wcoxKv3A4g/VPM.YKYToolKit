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
        private void UpdateDetail(ScriptBrowserEntry? entry)
        {
            var hasEntry = entry != null;
            if (_detailScroll != null)
                _detailScroll.style.display = hasEntry ? DisplayStyle.Flex : DisplayStyle.None;
            if (_detailEmptyLabel != null)
                _detailEmptyLabel.style.display = hasEntry ? DisplayStyle.None : DisplayStyle.Flex;
            SetDetailButtonsEnabled(hasEntry);
            if (_detailContent == null) return;
            _detailContent.Clear();
            if (entry == null) return;

            var titleRow = new VisualElement();
            titleRow.style.flexDirection = FlexDirection.Row;
            titleRow.style.alignItems = Align.Center;
            titleRow.style.marginBottom = 4f;

            var nameLabel = new Label(entry.FileName);
            nameLabel.style.fontSize = 12f;
            nameLabel.style.unityFontStyleAndWeight = FontStyle.Bold;
            nameLabel.style.flexShrink = 1f;
            nameLabel.style.minWidth = 0f;
            nameLabel.style.overflow = Overflow.Hidden;
            nameLabel.style.whiteSpace = WhiteSpace.NoWrap;
            titleRow.Add(nameLabel);

            var badge = new Label(entry.KindBadge);
            badge.style.marginLeft = 8f;
            badge.style.height = 18f;
            badge.style.paddingLeft = 4f;
            badge.style.paddingRight = 4f;
            badge.style.fontSize = 9f;
            badge.style.unityFontStyleAndWeight = FontStyle.Bold;
            badge.style.unityTextAlign = TextAnchor.MiddleCenter;
            badge.style.flexShrink = 0f;
            var badgeColor = KindColor(entry.Kind);
            badge.style.color = badgeColor;
            badge.style.backgroundColor = new Color(badgeColor.r, badgeColor.g, badgeColor.b, 0.18f);
            titleRow.Add(badge);

            var sourceBadge = new Label(SourceLabel(entry.Source));
            sourceBadge.style.marginLeft = 6f;
            sourceBadge.style.height = 18f;
            sourceBadge.style.paddingLeft = 4f;
            sourceBadge.style.paddingRight = 4f;
            sourceBadge.style.fontSize = 9f;
            sourceBadge.style.unityFontStyleAndWeight = FontStyle.Bold;
            sourceBadge.style.unityTextAlign = TextAnchor.MiddleCenter;
            sourceBadge.style.flexShrink = 0f;
            var sourceColor = SourceColor(entry.Source);
            sourceBadge.style.color = sourceColor;
            sourceBadge.style.backgroundColor = new Color(sourceColor.r, sourceColor.g, sourceColor.b, 0.18f);
            titleRow.Add(sourceBadge);
            _detailContent.Add(titleRow);

            AddDetailRow(_detailContent, ScriptBrowserText.L("label.script_browser.detail.source", "Source"),
                SourceLabel(entry.Source));
            AddDetailRow(_detailContent, ScriptBrowserText.L("label.script_browser.detail.path", "Path"),
                entry.AssetPath);
            AddDetailRow(_detailContent, ScriptBrowserText.L("label.script_browser.detail.kind", "Kind"), entry.Kind);
            AddDetailRow(_detailContent, ScriptBrowserText.L("label.script_browser.detail.lines", "Lines"),
                entry.LineCount.ToString(CultureInfo.InvariantCulture));
            AddDetailRow(_detailContent, ScriptBrowserText.L("label.script_browser.detail.namespace", "Namespace"),
                string.IsNullOrEmpty(entry.NamespaceDisplay)
                    ? ScriptBrowserText.L("label.script_browser.detail.namespace_global", "(global)")
                    : entry.NamespaceDisplay);
            AddDetailRow(_detailContent, ScriptBrowserText.L("label.script_browser.detail.assembly", "Assembly"),
                string.IsNullOrEmpty(entry.AssemblyName)
                    ? ScriptBrowserText.L("label.script_browser.detail.none", "(none)")
                    : entry.AssemblyName);

            if (entry.Types.Count == 0)
            {
                AddDetailRow(_detailContent, ScriptBrowserText.L("label.script_browser.detail.types", "Types"),
                    ScriptBrowserText.L("label.script_browser.detail.no_types",
                        "No type declarations were parsed."));
            }
            else
            {
                var typeValues = new List<string>();
                foreach (var type in entry.Types) typeValues.Add(type.Display);
                AddDetailRow(_detailContent, ScriptBrowserText.L("label.script_browser.detail.types", "Types"),
                    BuildLimitedText(typeValues, 16, "\n"));
            }

            AddDetailRow(_detailContent, ScriptBrowserText.L("label.script_browser.detail.summary", "What it does"),
                entry.Summary);

            if (entry.Attributes.Count > 0)
            {
                var attributeValues = new List<string>();
                foreach (var attribute in entry.Attributes) attributeValues.Add(attribute.Raw);
                AddDetailRow(_detailContent, ScriptBrowserText.L("label.script_browser.detail.attributes", "Attributes"),
                    BuildLimitedText(attributeValues, 24, "\n"));
            }

            if (entry.MenuItems.Count > 0 || entry.MenuCommands.Count > 0)
            {
                var menuValues = new List<string>();
                if (entry.MenuCommands.Count > 0)
                {
                    foreach (var command in entry.MenuCommands)
                        menuValues.Add(string.IsNullOrEmpty(command.MethodName)
                            ? command.Path
                            : command.Path + " -> " + command.MethodName);
                }
                else
                {
                    menuValues.AddRange(entry.MenuItems);
                }

                AddDetailRow(_detailContent, ScriptBrowserText.L("label.script_browser.detail.menu_items", "Menu Items"),
                    BuildLimitedText(menuValues, 16, "\n"));
            }

            var methodValues = new List<string>();
            foreach (var method in entry.PublicMethods) methodValues.Add(method.Name);
            AddDetailRow(_detailContent,
                ScriptBrowserText.Lf("label.script_browser.detail.methods_count", "Public methods ({0})",
                    entry.PublicMethods.Count),
                BuildLimitedText(methodValues, 40, ", "));

            if (entry.Usings.Count > 0)
                AddDetailRow(_detailContent, ScriptBrowserText.L("label.script_browser.detail.usings", "Usings"),
                    BuildLimitedText(entry.Usings, 30, ", "));

            if (entry.Defines.Count > 0)
                AddDetailRow(_detailContent, ScriptBrowserText.L("label.script_browser.detail.defines", "Preprocessor"),
                    BuildLimitedText(entry.Defines, 20, ", "));

            if (!string.IsNullOrEmpty(entry.SearchMatchLine))
                AddDetailRow(_detailContent, ScriptBrowserText.L("label.script_browser.detail.match", "Source match"),
                    ScriptBrowserText.Lf("label.script_browser.detail.match_format", "Line {0}: {1}",
                        entry.SearchMatchLineNumber, entry.SearchMatchLine));
        }

        private static void AddDetailRow(VisualElement parent, string caption, string value)
        {
            var row = new VisualElement();
            row.style.flexDirection = FlexDirection.Row;
            row.style.alignItems = Align.FlexStart;
            row.style.marginBottom = 3f;

            var captionLabel = new Label(caption);
            captionLabel.style.minWidth = 96f;
            captionLabel.style.marginRight = 8f;
            captionLabel.style.fontSize = 10f;
            captionLabel.style.unityFontStyleAndWeight = FontStyle.Bold;
            captionLabel.style.color = new Color(0.62f, 0.68f, 0.78f, 1f);
            captionLabel.style.flexShrink = 0f;
            row.Add(captionLabel);

            var valueLabel = new Label(value);
            valueLabel.style.flexGrow = 1f;
            valueLabel.style.flexShrink = 1f;
            valueLabel.style.minWidth = 0f;
            valueLabel.style.fontSize = 11f;
            valueLabel.style.whiteSpace = WhiteSpace.Normal;
            row.Add(valueLabel);
            parent.Add(row);
        }

        private static string BuildLimitedText(List<string> values, int max, string separator)
        {
            if (values.Count == 0)
                return ScriptBrowserText.L("label.script_browser.detail.none", "(none)");
            var builder = new StringBuilder();
            var count = Math.Min(values.Count, max);
            for (var i = 0; i < count; i++)
            {
                if (i > 0) builder.Append(separator);
                builder.Append(values[i]);
            }

            if (values.Count > max)
            {
                if (builder.Length > 0) builder.Append(separator);
                builder.Append(ScriptBrowserText.Lf("label.script_browser.detail.more_format", "+{0} more",
                    values.Count - max));
            }

            return builder.ToString();
        }

        private void SetDetailButtonsEnabled(bool enabled)
        {
            _pingButton?.SetEnabled(enabled);
            _openButton?.SetEnabled(enabled);
            _copyPathButton?.SetEnabled(enabled);
            _copySummaryButton?.SetEnabled(enabled);
        }

        private void PingSelected()
        {
            var entry = _selectedEntry;
            if (entry == null) return;
            var asset = LoadScriptAsset(entry);
            if (asset == null)
            {
                SetStatus(ScriptBrowserText.L("label.script_browser.status.asset_missing",
                    "The script asset could not be loaded from the AssetDatabase."));
                return;
            }

            Selection.activeObject = asset;
            EditorGUIUtility.PingObject(asset);
        }

        private void OpenSelected()
        {
            if (_selectedEntry != null) OpenScript(_selectedEntry);
        }

        private void OpenScript(ScriptBrowserEntry entry)
        {
            var asset = LoadScriptAsset(entry);
            if (asset == null)
            {
                SetStatus(ScriptBrowserText.L("label.script_browser.status.asset_missing",
                    "The script asset could not be loaded from the AssetDatabase."));
                return;
            }

            Selection.activeObject = asset;
            AssetDatabase.OpenAsset(asset);
        }

        private static Object? LoadScriptAsset(ScriptBrowserEntry entry)
        {
            var asset = AssetDatabase.LoadAssetAtPath<Object>(entry.AssetPath);
            if (asset == null) asset = AssetDatabase.LoadMainAssetAtPath(entry.AssetPath);
            return asset;
        }

        private void CopyPath()
        {
            var entry = _selectedEntry;
            if (entry == null) return;
            EditorGUIUtility.systemCopyBuffer = entry.AssetPath;
            SetStatus(ScriptBrowserText.L("label.script_browser.status.copied_path",
                "Asset path copied to clipboard."));
        }

        private void CopySummary()
        {
            var entry = _selectedEntry;
            if (entry == null) return;
            EditorGUIUtility.systemCopyBuffer = entry.Summary + "\n" + entry.AssetPath;
            SetStatus(ScriptBrowserText.L("label.script_browser.status.copied_summary",
                "Summary copied to clipboard."));
        }

        private void SetStatus(string text)
        {
            if (_statusLabel != null) _statusLabel.text = text;
        }

        [MenuItem("Tools/YKYToolkit/Script Browser", false, Util.Three)]
        private static void ShowWindow()
        {
            var window = GetWindow<ScriptBrowserWindow>();
            window.titleContent = ToolkitIcons.Content(ScriptBrowserText.L(TitleKey, TitleFallback), "script-browser");
            window.minSize = new Vector2(960f, 600f);
        }
    }
}
