using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace io.github.ykysnk.ykyToolkit.Editor
{
    internal static partial class ScriptBrowserAnalyzer
    {
        private static void ExtractUsingsAndNamespaces(string code, ScriptBrowserEntry entry)
        {
            var usingSeen = new HashSet<string>(StringComparer.Ordinal);
            foreach (Match match in UsingRegex.Matches(code))
            {
                var usingValue = match.Groups[1].Value.Trim();
                if (usingValue.Length == 0 || !usingSeen.Add(usingValue)) continue;
                entry.Usings.Add(usingValue);
                if (entry.Usings.Count >= MaxUsings) break;
            }

            var namespaceSeen = new HashSet<string>(StringComparer.Ordinal);
            var namespaces = new List<string>();
            foreach (Match match in NamespaceRegex.Matches(code))
            {
                var ns = match.Groups[1].Value.Trim();
                if (ns.Length == 0 || !namespaceSeen.Add(ns)) continue;
                namespaces.Add(ns);
                if (namespaces.Count >= 8) break;
            }

            entry.NamespaceDisplay = string.Join(", ", namespaces);
        }

        private static void ExtractDefines(string[] lines, List<string> defines)
        {
            foreach (var line in lines)
            {
                var trimmed = line.Trim();
                if (!trimmed.StartsWith("#if ", StringComparison.Ordinal) &&
                    !trimmed.StartsWith("#if(", StringComparison.Ordinal) &&
                    !trimmed.StartsWith("#elif ", StringComparison.Ordinal) &&
                    !trimmed.StartsWith("#elif(", StringComparison.Ordinal) &&
                    !trimmed.StartsWith("#define ", StringComparison.Ordinal)) continue;
                AddUniqueString(defines, trimmed);
                if (defines.Count >= MaxDefines) break;
            }
        }

        private static string ExtractDocSummary(string[] lines)
        {
            // 1) XML doc blocks that contain a <summary> element.
            for (var i = 0; i < lines.Length; i++)
            {
                if (!IsDocCommentLine(lines[i])) continue;
                var block = new StringBuilder();
                var j = i;
                for (; j < lines.Length && IsDocCommentLine(lines[j]); j++)
                    block.AppendLine(StripDocComment(lines[j]));
                var summary = ExtractXmlSummary(block.ToString());
                var cleaned = CleanSummary(summary);
                if (cleaned.Length > 0) return cleaned;
                i = j - 1;
            }

            // 2) A plain /// doc block without <summary>, unless it only documents parameters.
            for (var i = 0; i < lines.Length; i++)
            {
                if (!IsDocCommentLine(lines[i])) continue;
                var block = new StringBuilder();
                var j = i;
                for (; j < lines.Length && IsDocCommentLine(lines[j]); j++)
                    block.AppendLine(StripDocComment(lines[j]));
                var raw = block.ToString();
                var lower = raw.ToLowerInvariant();
                if (lower.IndexOf("<param", StringComparison.Ordinal) >= 0 ||
                    lower.IndexOf("<returns", StringComparison.Ordinal) >= 0 ||
                    lower.IndexOf("<typeparam", StringComparison.Ordinal) >= 0)
                {
                    i = j - 1;
                    continue;
                }

                var cleaned = CleanSummary(raw);
                if (cleaned.Length > 0) return cleaned;
                i = j - 1;
            }

            return ExtractLeadingComment(lines);
        }

        private static bool IsDocCommentLine(string line) => line.TrimStart().StartsWith("///", StringComparison.Ordinal);

        private static string StripDocComment(string line)
        {
            var index = line.IndexOf("///", StringComparison.Ordinal);
            return index >= 0 ? line.Substring(index + 3) : line;
        }

        private static string ExtractXmlSummary(string block)
        {
            var open = block.IndexOf("<summary>", StringComparison.OrdinalIgnoreCase);
            var contentStart = -1;
            if (open >= 0)
            {
                contentStart = open + "<summary>".Length;
            }
            else
            {
                open = block.IndexOf("<summary ", StringComparison.OrdinalIgnoreCase);
                if (open < 0) return string.Empty;
                var tagEnd = block.IndexOf('>', open);
                if (tagEnd < 0) return string.Empty;
                contentStart = tagEnd + 1;
            }

            var close = block.IndexOf("</summary>", contentStart, StringComparison.OrdinalIgnoreCase);
            if (close < 0) return string.Empty;
            return block.Substring(contentStart, close - contentStart);
        }

        private static string CleanSummary(string raw)
        {
            if (string.IsNullOrWhiteSpace(raw)) return string.Empty;
            var value = raw;

            value = XmlSeeRegex.Replace(value, match =>
            {
                var cref = match.Groups[1].Value.Trim();
                var dot = Math.Max(cref.LastIndexOf('.'), cref.LastIndexOf(':'));
                return dot >= 0 && dot + 1 < cref.Length ? cref.Substring(dot + 1) : cref;
            });
            value = XmlRefRegex.Replace(value, match => match.Groups[1].Value);
            value = XmlTagRegex.Replace(value, " ");
            value = value.Replace("&lt;", "<").Replace("&gt;", ">").Replace("&quot;", "\"")
                .Replace("&apos;", "'").Replace("&amp;", "&");
            return CollapseWhitespace(value);
        }

    }
}
