#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.Text;

namespace io.github.ykysnk.ykyToolkit.Editor
{
    /// <summary>
    ///     Lightweight syntax highlighter for the text preview in the package import window. It only handles the small
    ///     set of source types worth colouring in a package preview (C# and JSON-family files) and returns UI Toolkit
    ///     rich-text markup that is safe for arbitrary package text because all content characters are escaped.
    /// </summary>
    internal static class PackagePreviewSyntaxHighlighter
    {
        private const string KeywordColor = "#569CD6";
        private const string StringColor = "#CE9178";
        private const string CommentColor = "#6A9955";
        private const string NumberColor = "#B5CEA8";
        private const string PreprocessorColor = "#C586C0";
        private const string PropertyColor = "#9CDCFE";

        private static readonly HashSet<string> CSharpKeywords = new(StringComparer.Ordinal)
        {
            "abstract", "as", "async", "await", "base", "bool", "break", "byte", "case", "catch", "char", "checked",
            "class", "const", "continue", "decimal", "default", "delegate", "do", "double", "else", "enum", "event",
            "explicit", "extern", "false", "finally", "fixed", "float", "for", "foreach", "goto", "if", "implicit",
            "in", "int", "interface", "internal", "is", "lock", "long", "namespace", "new", "null", "object",
            "operator", "out", "override", "params", "partial", "private", "protected", "public", "readonly", "record",
            "ref", "return", "sbyte", "sealed", "short", "sizeof", "static", "string", "struct", "switch", "this",
            "throw", "true", "try", "typeof", "uint", "ulong", "unchecked", "unsafe", "ushort", "using", "var",
            "virtual", "void", "volatile", "when", "where", "while", "yield"
        };

        internal static string? Highlight(string text, string extension)
        {
            if (string.IsNullOrEmpty(text)) return null;
            return extension switch
            {
                ".cs" or ".csx" => HighlightCSharp(text),
                ".json" or ".asmdef" or ".asmref" or ".inputactions" => HighlightJson(text),
                _ => null
            };
        }

        private static string HighlightCSharp(string text)
        {
            var builder = new RichTextBuilder(text.Length * 2);
            var length = text.Length;
            var index = 0;
            var lineOnlyWhitespace = true;

            while (index < length)
            {
                var c = text[index];
                var next = index + 1 < length ? text[index + 1] : '\0';

                if (c == '\n')
                {
                    builder.Append("\n", null);
                    index++;
                    lineOnlyWhitespace = true;
                    continue;
                }

                if (c == ' ' || c == '\t')
                {
                    builder.Append(c.ToString(), null);
                    index++;
                    continue;
                }

                if (c == '/' && next == '/')
                {
                    var start = index;
                    index += 2;
                    while (index < length && text[index] != '\n') index++;
                    builder.Append(text.Substring(start, index - start), CommentColor);
                    lineOnlyWhitespace = false;
                    continue;
                }

                if (c == '/' && next == '*')
                {
                    var start = index;
                    index += 2;
                    while (index < length)
                    {
                        if (text[index] == '*' && index + 1 < length && text[index + 1] == '/')
                        {
                            index += 2;
                            break;
                        }
                        index++;
                    }
                    builder.Append(text.Substring(start, index - start), CommentColor);
                    lineOnlyWhitespace = false;
                    continue;
                }

                if (c == '#' && lineOnlyWhitespace)
                {
                    var start = index;
                    while (index < length && text[index] != '\n') index++;
                    builder.Append(text.Substring(start, index - start), PreprocessorColor);
                    lineOnlyWhitespace = false;
                    continue;
                }

                var stringPrefix = 0;
                var verbatim = false;
                if (c == '@' && next == '"')
                {
                    stringPrefix = 1;
                    verbatim = true;
                }
                else if (c == '$' && next == '"')
                {
                    stringPrefix = 1;
                }
                else if ((c == '$' && next == '@' || c == '@' && next == '$') &&
                         index + 2 < length && text[index + 2] == '"')
                {
                    stringPrefix = 2;
                    verbatim = true;
                }

                if (c == '"' || stringPrefix > 0)
                {
                    var start = index;
                    index += stringPrefix + 1;
                    if (verbatim)
                    {
                        while (index < length)
                        {
                            if (text[index] != '"')
                            {
                                index++;
                                continue;
                            }
                            if (index + 1 < length && text[index + 1] == '"')
                            {
                                index += 2;
                                continue;
                            }
                            index++;
                            break;
                        }
                    }
                    else
                    {
                        while (index < length)
                        {
                            var ch = text[index];
                            if (ch == '\\')
                            {
                                index += Math.Min(2, length - index);
                                continue;
                            }
                            if (ch == '"')
                            {
                                index++;
                                break;
                            }
                            if (ch == '\n') break;
                            index++;
                        }
                    }
                    builder.Append(text.Substring(start, index - start), StringColor);
                    lineOnlyWhitespace = false;
                    continue;
                }

                if (c == '\'')
                {
                    var start = index;
                    index++;
                    while (index < length)
                    {
                        var ch = text[index];
                        if (ch == '\\')
                        {
                            index += Math.Min(2, length - index);
                            continue;
                        }
                        if (ch == '\'')
                        {
                            index++;
                            break;
                        }
                        if (ch == '\n') break;
                        index++;
                    }
                    builder.Append(text.Substring(start, index - start), StringColor);
                    lineOnlyWhitespace = false;
                    continue;
                }

                if (char.IsLetter(c) || c == '_' || c == '@')
                {
                    var start = index;
                    if (c == '@') index++;
                    while (index < length && (char.IsLetterOrDigit(text[index]) || text[index] == '_')) index++;
                    var word = text.Substring(start, index - start);
                    var keyword = word.StartsWith("@", StringComparison.Ordinal) ? word.Substring(1) : word;
                    builder.Append(word, CSharpKeywords.Contains(keyword) ? KeywordColor : null);
                    lineOnlyWhitespace = false;
                    continue;
                }

                if (char.IsDigit(c) || c == '.' && next >= '0' && next <= '9')
                {
                    var start = index;
                    index++;
                    while (index < length)
                    {
                        var ch = text[index];
                        if (char.IsLetterOrDigit(ch) || ch == '_' || ch == '.')
                        {
                            index++;
                            continue;
                        }
                        if ((ch == '+' || ch == '-') && index > start &&
                            (text[index - 1] == 'e' || text[index - 1] == 'E'))
                        {
                            index++;
                            continue;
                        }
                        break;
                    }
                    builder.Append(text.Substring(start, index - start), NumberColor);
                    lineOnlyWhitespace = false;
                    continue;
                }

                builder.Append(c.ToString(), null);
                index++;
                lineOnlyWhitespace = false;
            }

            return builder.ToString();
        }

        private static string HighlightJson(string text)
        {
            var builder = new RichTextBuilder(text.Length * 2);
            var length = text.Length;
            var index = 0;

            while (index < length)
            {
                var c = text[index];

                if (c == '"')
                {
                    var start = index;
                    index++;
                    while (index < length)
                    {
                        if (text[index] == '\\')
                        {
                            index += Math.Min(2, length - index);
                            continue;
                        }
                        if (text[index] == '"')
                        {
                            index++;
                            break;
                        }
                        index++;
                    }
                    var after = index;
                    while (after < length && char.IsWhiteSpace(text[after])) after++;
                    var isProperty = after < length && text[after] == ':';
                    builder.Append(text.Substring(start, index - start), isProperty ? PropertyColor : StringColor);
                    continue;
                }

                if (c == '-' || char.IsDigit(c))
                {
                    var start = index;
                    if (c == '-') index++;
                    while (index < length && char.IsDigit(text[index])) index++;
                    if (index < length && text[index] == '.')
                    {
                        index++;
                        while (index < length && char.IsDigit(text[index])) index++;
                    }
                    if (index < length && (text[index] == 'e' || text[index] == 'E'))
                    {
                        index++;
                        if (index < length && (text[index] == '+' || text[index] == '-')) index++;
                        while (index < length && char.IsDigit(text[index])) index++;
                    }
                    builder.Append(text.Substring(start, index - start), NumberColor);
                    continue;
                }

                if (char.IsLetter(c))
                {
                    var start = index;
                    while (index < length && char.IsLetter(text[index])) index++;
                    var word = text.Substring(start, index - start);
                    var color = word == "true" || word == "false" || word == "null" ? KeywordColor : null;
                    builder.Append(word, color);
                    continue;
                }

                builder.Append(c.ToString(), null);
                index++;
            }

            return builder.ToString();
        }

        private sealed class RichTextBuilder
        {
            private readonly StringBuilder _builder;
            private string? _color;

            internal RichTextBuilder(int capacity)
            {
                _builder = new StringBuilder(capacity);
            }

            internal void Append(string text, string? color)
            {
                if (string.IsNullOrEmpty(text)) return;
                if (!string.Equals(_color, color, StringComparison.Ordinal))
                {
                    if (_color != null) _builder.Append("</color>");
                    if (color != null)
                    {
                        _builder.Append("<color=");
                        _builder.Append(color);
                        _builder.Append('>');
                    }
                    _color = color;
                }

                foreach (var c in text)
                {
                    switch (c)
                    {
                        case '&':
                            _builder.Append("&amp;");
                            break;
                        case '<':
                            _builder.Append("&lt;");
                            break;
                        case '>':
                            _builder.Append("&gt;");
                            break;
                        default:
                            _builder.Append(c);
                            break;
                    }
                }
            }

            public override string ToString()
            {
                if (_color != null)
                {
                    _builder.Append("</color>");
                    _color = null;
                }
                return _builder.ToString();
            }
        }
    }
}
#endif
