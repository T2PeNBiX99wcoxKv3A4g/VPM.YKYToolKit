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
        private const float MinPopupHeight = 180f;
        private const float MaxPopupHeight = 620f;
        private const string ThemeStylePath = "Packages/io.github.ykysnk.yky-toolkit/Editor/YkyToolkitTheme.uss";
        private const string StylePath =
            "Packages/io.github.ykysnk.yky-toolkit/Editor/PackageSecurityFindingPopup.uss";

        private readonly PackageSecurityFinding _finding;
        private readonly Vector2 _windowSize;
        private VisualElement? _root;

        internal PackageSecurityFindingPopup(PackageSecurityFinding finding)
        {
            _finding = finding;
            _windowSize = CalculateWindowSize(finding);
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

        public override Vector2 GetWindowSize() => _windowSize;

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
            var snippet = GetNormalizedSnippet(_finding);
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
                var snippetRow = new VisualElement();
                snippetRow.AddToClassList("yky-security-finding__snippet-row");
                var extension = PackagePreviewFileTypes.GetExtension(_finding.FilePath);
                var highlighted = PackagePreviewSyntaxHighlighter.Highlight(snippet, extension);
                var code = new Label
                {
                    enableRichText = highlighted != null,
                    parseEscapeSequences = false,
                    text = PackagePreviewText.SanitizeForLabel(highlighted ?? snippet)
                };
                code.selection.isSelectable = true;
                code.AddToClassList("yky-security-finding__snippet-code");
                var measure = new PackagePreviewMeasuredLabel
                {
                    enableRichText = false,
                    parseEscapeSequences = false,
                    pickingMode = PickingMode.Ignore
                };
                measure.AddToClassList("yky-security-finding__snippet-code");
                measure.AddToClassList("yky-security-finding__snippet-measure");

                if (_finding.SnippetStartLine > 0 && _finding.LineNumber > 0)
                {
                    var gutter = new Label
                    {
                        enableRichText = false,
                        pickingMode = PickingMode.Ignore
                    };
                    gutter.AddToClassList("yky-security-finding__snippet-gutter");
                    var maxLine = _finding.SnippetStartLine + snippet.Split('\n').Length - 1;
                    gutter.style.width = PackagePreviewText.EstimateGutterWidth(maxLine, true);
                    snippetRow.Add(gutter);

                    void UpdateGutter()
                    {
                        var horizontalPadding = code.resolvedStyle.paddingLeft + code.resolvedStyle.paddingRight;
                        var codeWidth = code.layout.width - horizontalPadding;
                        if (float.IsNaN(codeWidth) || codeWidth <= 0f) return;
                        var gutterText = PackagePreviewText.BuildLineNumberGutter(snippet,
                            _finding.SnippetStartLine, false, _finding.LineNumber,
                            line => measure.CountVisualLines(line, codeWidth));
                        if (!string.Equals(gutter.text, gutterText, StringComparison.Ordinal))
                            gutter.text = gutterText;
                    }

                    code.RegisterCallback<GeometryChangedEvent>(_ => UpdateGutter());
                    code.schedule.Execute(UpdateGutter);
                }

                snippetRow.Add(code);
                snippetRow.Add(measure);
                snippetBox.Add(snippetRow);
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

        private static Label CreateSelectableLabel(string text, string className, bool richText = false)
        {
            var label = new Label(PackagePreviewText.SanitizeForLabel(text))
            {
                enableRichText = richText,
                parseEscapeSequences = false
            };
            label.selection.isSelectable = true;
            label.AddToClassList(className);
            return label;
        }

        private static string GetNormalizedSnippet(PackageSecurityFinding finding)
        {
            var snippet = finding.Snippet;
            if (string.IsNullOrEmpty(snippet)) snippet = finding.Evidence;
            if (string.IsNullOrEmpty(snippet)) return string.Empty;
            return snippet.Replace("\r\n", "\n").Replace('\r', '\n').Replace("\t", "    ");
        }

        private static Vector2 CalculateWindowSize(PackageSecurityFinding finding)
        {
            const float metaValueWidth = 494f;
            const float descriptionWidth = 593f;
            const float snippetInnerWidth = 594f;
            const float snippetCodePadding = 14f;
            const float sectionTitleHeight = 33f;
            const float headerContentWidth = 516f;

            var height = 20f;
            var titleLines = EstimateWrappedLines(finding.Title.S(), headerContentWidth, 14f);
            height += Mathf.Max(22f, titleLines * 18f) + 8f;

            height += 14f;
            height += EstimateMetaRowHeight(finding.SeverityLabel.S(), metaValueWidth);
            height += EstimateMetaRowHeight(finding.RuleId, metaValueWidth);
            height += EstimateMetaRowHeight(finding.Category, metaValueWidth);
            height += EstimateMetaRowHeight(finding.FilePath, metaValueWidth);
            if (finding.LineNumber > 0)
                height += EstimateMetaRowHeight(finding.LineNumber.ToString(CultureInfo.InvariantCulture),
                    metaValueWidth);
            height += 4f;

            height += sectionTitleHeight;
            var description = finding.Description.S();
            if (string.IsNullOrEmpty(description)) description = "-";
            height += EstimateWrappedLines(description, descriptionWidth, 11f) * 14f;

            height += sectionTitleHeight;
            var snippet = GetNormalizedSnippet(finding);
            if (string.IsNullOrEmpty(snippet))
            {
                height += 14f;
            }
            else
            {
                var hasLineNumbers = finding.SnippetStartLine > 0 && finding.LineNumber > 0;
                var gutterWidth = hasLineNumbers
                    ? PackagePreviewText.EstimateGutterWidth(
                        finding.SnippetStartLine + snippet.Split('\n').Length - 1, true)
                    : 0f;
                var codeWidth = Mathf.Max(120f, snippetInnerWidth - snippetCodePadding - gutterWidth);
                height += 14f;
                height += EstimateSnippetVisualLines(snippet, codeWidth) * 13f;
            }

            height += 10f;
            return new Vector2(PopupWidth, Mathf.Clamp(Mathf.Ceil(height), MinPopupHeight, MaxPopupHeight));
        }

        private static float EstimateMetaRowHeight(string value, float maxWidth)
        {
            var lines = EstimateWrappedLines(value, maxWidth, 10f);
            return Mathf.Max(13f, lines * 13f) + 2f;
        }

        private static int EstimateSnippetVisualLines(string snippet, float maxWidth)
        {
            var lines = snippet.Split('\n');
            var visualLines = 0;
            for (var i = 0; i < lines.Length; i++)
                visualLines += EstimateWrappedLineCount(lines[i], maxWidth, 10f);
            return Mathf.Max(1, visualLines);
        }

        private static int EstimateWrappedLines(string text, float maxWidth, float fontSize)
        {
            if (string.IsNullOrEmpty(text)) return 1;
            var lines = 0;
            var start = 0;
            while (true)
            {
                var end = text.IndexOf('\n', start);
                var line = end >= 0 ? text.Substring(start, end - start) : text.Substring(start);
                lines += EstimateWrappedLineCount(line, maxWidth, fontSize);
                if (end < 0) break;
                start = end + 1;
            }

            return Mathf.Max(1, lines);
        }

        private static int EstimateWrappedLineCount(string line, float maxWidth, float fontSize)
        {
            if (string.IsNullOrEmpty(line)) return 1;
            var lines = 1;
            var width = 0f;
            foreach (var c in line)
            {
                var charWidth = c <= 0x7F ? fontSize * 0.55f : fontSize;
                if (width > 0f && width + charWidth > maxWidth)
                {
                    lines++;
                    width = charWidth;
                }
                else
                {
                    width += charWidth;
                }
            }

            return lines;
        }
    }
}
#endif
