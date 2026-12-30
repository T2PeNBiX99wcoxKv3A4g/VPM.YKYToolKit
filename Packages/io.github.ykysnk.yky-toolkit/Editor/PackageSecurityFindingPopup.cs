#if UNITY_EDITOR
using System;
using System.Globalization;
using System.Text;
using io.github.ykysnk.Localization.Editor;
using UnityEditor;
using UnityEngine;
using UnityEngine.UIElements;

namespace io.github.ykysnk.ykyToolkit.Editor
{
    /// <summary>
    ///     Popup anchored to a security finding row that shows the complete finding data and the matched source snippet.
    /// </summary>
    internal sealed class PackageSecurityFindingPopup : PopupWindowContent
    {
        private const float PopupWidth = 620f;
        private const float PopupHeight = 440f;
        private const string ThemeStylePath = "Packages/io.github.ykysnk.yky-toolkit/Editor/YkyToolkitTheme.uss";
        private const string StylePath =
            "Packages/io.github.ykysnk.yky-toolkit/Editor/PackageSecurityFindingPopup.uss";

        private readonly PackageSecurityFinding _finding;
        private VisualElement? _root;

        internal PackageSecurityFindingPopup(PackageSecurityFinding finding)
        {
            _finding = finding;
        }

        internal static void Show(EditorWindow? owner, PackageSecurityFinding? finding, Rect anchorWindowLocalRect)
        {
            if (owner == null || finding == null) return;

            var activatorRect = anchorWindowLocalRect;
            var ownerPosition = owner.position;
            activatorRect.x += ownerPosition.x;
            activatorRect.y += ownerPosition.y;
            try
            {
                var guiOffset = GUIUtility.GUIToScreenPoint(Vector2.zero);
                activatorRect.x -= guiOffset.x;
                activatorRect.y -= guiOffset.y;
            }
            catch (Exception)
            {
                // Outside IMGUI there is no view offset to compensate for.
            }

            UnityEditor.PopupWindow.Show(activatorRect, new PackageSecurityFindingPopup(finding));
        }

        public override Vector2 GetWindowSize() => new(PopupWidth, PopupHeight);

        public override void OnOpen()
        {
            Build();
        }

        public override void OnGUI(Rect rect)
        {
            if (Event.current != null && Event.current.type == EventType.KeyDown &&
                Event.current.keyCode == KeyCode.Escape)
            {
                if (editorWindow != null) editorWindow.Close();
                Event.current.Use();
                return;
            }

            Build();
        }

        public override void OnClose()
        {
            _root = null;
        }

        private void Build()
        {
            if (_root != null) return;
            var window = editorWindow;
            if (window == null) return;

            var windowRoot = window.rootVisualElement;
            windowRoot.Clear();
            var theme = AssetDatabase.LoadAssetAtPath<StyleSheet>(ThemeStylePath);
            if (theme != null && !windowRoot.styleSheets.Contains(theme)) windowRoot.styleSheets.Add(theme);
            var style = AssetDatabase.LoadAssetAtPath<StyleSheet>(StylePath);
            if (style != null && !windowRoot.styleSheets.Contains(style)) windowRoot.styleSheets.Add(style);

            var root = new VisualElement { focusable = true };
            root.AddToClassList("yky-security-finding");
            if (!EditorGUIUtility.isProSkin) root.AddToClassList("yky-security-finding--light");
            windowRoot.Add(root);
            _root = root;

            var header = new VisualElement();
            header.AddToClassList("yky-security-finding__header");
            var severity = new Label(_finding.SeverityLabel.S())
            {
                enableRichText = false
            };
            severity.AddToClassList("yky-security-finding__severity");
            severity.AddToClassList("yky-security-finding__severity--" + SeverityClass(_finding.Severity));
            header.Add(severity);
            var title = new Label(_finding.Title.S())
            {
                enableRichText = false
            };
            title.AddToClassList("yky-security-finding__title");
            header.Add(title);
            var close = new Button(() =>
            {
                if (editorWindow != null) editorWindow.Close();
            })
            {
                text = "×",
                tooltip = "label.package_security_finding.close".S()
            };
            close.AddToClassList("yky-security-finding__close");
            header.Add(close);
            root.Add(header);

            var scroll = new ScrollView(ScrollViewMode.Vertical);
            scroll.AddToClassList("yky-security-finding__scroll");
            root.Add(scroll);

            var body = new VisualElement();
            body.AddToClassList("yky-security-finding__body");
            scroll.Add(body);

            var meta = new VisualElement();
            meta.AddToClassList("yky-security-finding__meta");
            AddMetaRow(meta, "label.package_security_finding.severity".S(), _finding.SeverityLabel.S());
            AddMetaRow(meta, "label.package_security_finding.rule_id".S(), _finding.RuleId);
            AddMetaRow(meta, "label.package_security_finding.category".S(), _finding.Category);
            AddMetaRow(meta, "label.package_security_finding.file".S(), _finding.FilePath);
            if (_finding.LineNumber > 0)
                AddMetaRow(meta, "label.package_security_finding.line".S(),
                    _finding.LineNumber.ToString(CultureInfo.InvariantCulture));
            body.Add(meta);

            body.Add(CreateSectionTitle("label.package_security_finding.description".S()));
            var description = _finding.Description.S();
            if (string.IsNullOrEmpty(description)) description = "-";
            body.Add(CreateSelectableLabel(description, "yky-security-finding__description"));

            body.Add(CreateSectionTitle("label.package_security_finding.snippet".S()));
            var snippet = BuildSnippetText();
            if (string.IsNullOrEmpty(snippet))
            {
                var empty = new Label("label.package_security_finding.no_snippet".S())
                {
                    enableRichText = false
                };
                empty.AddToClassList("yky-security-finding__no-snippet");
                body.Add(empty);
            }
            else
            {
                var snippetBox = new VisualElement();
                snippetBox.AddToClassList("yky-security-finding__snippet");
                snippetBox.Add(CreateSelectableLabel(snippet, "yky-security-finding__snippet-label"));
                body.Add(snippetBox);
            }

            root.RegisterCallback<KeyDownEvent>(evt =>
            {
                if (evt.keyCode != KeyCode.Escape) return;
                if (editorWindow != null) editorWindow.Close();
                evt.StopPropagation();
            });
            root.schedule.Execute(() =>
            {
                if (_root == root) root.Focus();
            });
            YkyTheme.Apply(windowRoot);
        }

        private static string SeverityClass(PackageSecuritySeverity severity) => severity switch
        {
            PackageSecuritySeverity.Critical => "critical",
            PackageSecuritySeverity.High => "high",
            PackageSecuritySeverity.Warning => "warning",
            _ => "info"
        };

        private static void AddMetaRow(VisualElement parent, string labelText, string value)
        {
            var row = new VisualElement();
            row.AddToClassList("yky-security-finding__meta-row");
            var label = new Label(labelText)
            {
                enableRichText = false
            };
            label.AddToClassList("yky-security-finding__meta-label");
            row.Add(label);
            var valueLabel = CreateSelectableLabel(value, "yky-security-finding__meta-value");
            row.Add(valueLabel);
            parent.Add(row);
        }

        private static Label CreateSectionTitle(string text)
        {
            var label = new Label(text)
            {
                enableRichText = false
            };
            label.AddToClassList("yky-security-finding__section-title");
            return label;
        }

        private static Label CreateSelectableLabel(string text, string className)
        {
            var label = new Label(text)
            {
                enableRichText = false
            };
            label.selection.isSelectable = true;
            label.AddToClassList(className);
            return label;
        }

        private string BuildSnippetText()
        {
            var snippet = _finding.Snippet;
            if (string.IsNullOrEmpty(snippet)) snippet = _finding.Evidence;
            if (string.IsNullOrEmpty(snippet)) return string.Empty;
            snippet = snippet.Replace("\r\n", "\n").Replace('\r', '\n');
            if (_finding.SnippetStartLine <= 0 || _finding.LineNumber <= 0)
                return snippet.Replace("\t", "    ");

            var lines = snippet.Split('\n');
            var builder = new StringBuilder(snippet.Length + lines.Length * 10);
            for (var i = 0; i < lines.Length; i++)
            {
                if (i > 0) builder.Append('\n');
                var lineNumber = _finding.SnippetStartLine + i;
                builder.Append(lineNumber == _finding.LineNumber ? "> " : "  ");
                builder.Append(lineNumber.ToString(CultureInfo.InvariantCulture).PadLeft(4));
                builder.Append(" | ");
                builder.Append(lines[i].Replace("\t", "    "));
            }

            return builder.ToString();
        }
    }
}
#endif
