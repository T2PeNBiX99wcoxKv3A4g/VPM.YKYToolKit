using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace io.github.ykysnk.ykyToolkit.Editor
{
    internal static partial class ScriptBrowserAnalyzer
    {
        private static string ExtractLeadingComment(string[] lines)
        {
            var builder = new StringBuilder();
            var started = false;
            var inBlock = false;
            foreach (var line in lines)
            {
                var trimmed = line.Trim();
                if (!started)
                {
                    if (trimmed.Length == 0) continue;
                    if (trimmed.StartsWith("///", StringComparison.Ordinal)) continue;
                    if (trimmed.StartsWith("//", StringComparison.Ordinal))
                    {
                        started = true;
                        builder.Append(' ').Append(trimmed.Substring(2));
                        continue;
                    }

                    if (trimmed.StartsWith("/*", StringComparison.Ordinal))
                    {
                        started = true;
                        inBlock = true;
                        var rest = trimmed.Substring(2);
                        var close = rest.IndexOf("*/", StringComparison.Ordinal);
                        if (close >= 0)
                        {
                            builder.Append(' ').Append(rest.Substring(0, close));
                            break;
                        }

                        builder.Append(' ').Append(rest);
                        continue;
                    }

                    break;
                }

                if (inBlock)
                {
                    var close = trimmed.IndexOf("*/", StringComparison.Ordinal);
                    if (close >= 0)
                    {
                        builder.Append(' ').Append(trimmed.Substring(0, close));
                        break;
                    }

                    builder.Append(' ').Append(trimmed.TrimStart('*'));
                    continue;
                }

                if (!trimmed.StartsWith("//", StringComparison.Ordinal)) break;
                builder.Append(' ').Append(trimmed.Substring(2));
            }

            if (!started) return string.Empty;
            var cleaned = CollapseWhitespace(builder.ToString());
            // A leading block comment that contains commented-out source is not a description.
            if (cleaned.IndexOf("namespace ", StringComparison.Ordinal) >= 0) return string.Empty;
            if (cleaned.IndexOf("using ", StringComparison.Ordinal) >= 0 &&
                (cleaned.IndexOf('{') >= 0 || cleaned.IndexOf(';') >= 0)) return string.Empty;
            return cleaned;
        }

        private static List<string> CollectPrecedingAttributes(string code, string noComments, int declarationIndex)
        {
            var result = new List<string>();
            var index = declarationIndex - 1;
            for (var count = 0; count < 24; count++)
            {
                while (index >= 0 && char.IsWhiteSpace(code[index])) index--;
                if (index < 0 || code[index] != ']') break;

                var end = index;
                var depth = 0;
                var start = index;
                for (; start >= 0; start--)
                {
                    var ch = code[start];
                    if (ch == ']') depth++;
                    else if (ch == '[')
                    {
                        depth--;
                        if (depth == 0) break;
                    }
                }

                if (start < 0 || depth != 0) break;

                if (start > 0)
                {
                    var before = code[start - 1];
                    if (!char.IsWhiteSpace(before) && before != ']' && before != '}' && before != ';' && before != '{')
                        break;
                }

                var raw = noComments.Substring(start, end - start + 1).Trim();
                if (raw.Length > 0) result.Add(raw);
                index = start - 1;
            }

            result.Reverse();
            return result;
        }

        private static List<ScriptBrowserAttributeInfo> ParseAttributes(List<string> rawGroups)
        {
            var result = new List<ScriptBrowserAttributeInfo>();
            foreach (var group in rawGroups)
            {
                var trimmed = group.Trim();
                if (trimmed.Length < 2 || trimmed[0] != '[' || trimmed[trimmed.Length - 1] != ']') continue;
                var inner = trimmed.Substring(1, trimmed.Length - 2);
                foreach (var rawPart in SplitTopLevel(inner, ','))
                {
                    var item = rawPart.Trim();
                    if (item.Length == 0) continue;

                    var colon = FindTopLevelColon(item);
                    if (colon > 0)
                    {
                        var target = item.Substring(0, colon).Trim();
                        if (AttributeTargets.Contains(target)) item = item.Substring(colon + 1).Trim();
                        if (item.Length == 0) continue;
                    }

                    var paren = item.IndexOf('(');
                    var namePart = paren >= 0 ? item.Substring(0, paren).Trim() : item;
                    var arguments = string.Empty;
                    if (paren >= 0)
                    {
                        var close = item.LastIndexOf(')');
                        arguments = close > paren
                            ? item.Substring(paren + 1, close - paren - 1).Trim()
                            : item.Substring(paren + 1).Trim();
                    }

                    var dot = namePart.LastIndexOf('.');
                    var name = (dot >= 0 ? namePart.Substring(dot + 1) : namePart).Trim();
                    if (name.Length == 0) continue;
                    result.Add(new ScriptBrowserAttributeInfo("[" + item + "]", name, arguments));
                }
            }

            return result;
        }

    }
}
