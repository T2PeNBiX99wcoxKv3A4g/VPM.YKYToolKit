using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace io.github.ykysnk.ykyToolkit.Editor
{
    internal static partial class ScriptBrowserAnalyzer
    {
        internal static void Analyze(ScriptBrowserEntry entry, string text)
        {
            var normalized = text.Replace("\r\n", "\n").Replace('\r', '\n');
            if (normalized.Length > 0 && normalized[0] == '\uFEFF')
                normalized = normalized.Substring(1);

            entry.RawSource = normalized;
            entry.LineCount = CountLines(normalized);
            var lines = normalized.Split('\n');
            entry.DocSummary = Truncate(ExtractDocSummary(lines), 1000);
            ExtractDefines(lines, entry.Defines);

            if (normalized.Trim().Length == 0)
            {
                entry.Kind = "Unknown";
                entry.KindBadge = "Unknown";
                entry.Summary = $"Empty C# script file ({entry.LineCount.ToString(CultureInfo.InvariantCulture)} line(s)).";
                FinalizeEntry(entry);
                return;
            }

            Sanitize(normalized, out var code, out var noComments);
            ExtractUsingsAndNamespaces(code, entry);

            var allAttributes = new List<ScriptBrowserAttributeInfo>();
            var attributeKeys = new HashSet<string>(StringComparer.Ordinal);

            foreach (Match match in TypeRegex.Matches(code))
            {
                var keywordRaw = match.Groups["kind"].Value.Trim();
                var keyword = keywordRaw.StartsWith("record", StringComparison.Ordinal) ? "record" : keywordRaw;
                var mods = CollapseWhitespace(match.Groups["mods"].Value);
                var typeInfo = new ScriptBrowserTypeInfo
                {
                    Name = match.Groups["name"].Value,
                    Keyword = keyword,
                    Modifiers = mods,
                    IsStatic = HasWord(mods, "static"),
                    IsAbstract = HasWord(mods, "abstract"),
                    IsSealed = HasWord(mods, "sealed"),
                    IsPartial = HasWord(mods, "partial"),
                    LineNumber = CountLinesUpTo(code, match.Index)
                };
                ParseBaseList(match.Groups["bases"].Value, keyword, typeInfo.BaseTypes);
                var typeAttributes = ParseAttributes(CollectPrecedingAttributes(code, noComments, match.Index));
                foreach (var attribute in typeAttributes)
                {
                    typeInfo.Attributes.Add(attribute);
                    AddAttribute(allAttributes, attributeKeys, attribute, entry.AttributeNameSet);
                }

                typeInfo.Display = BuildTypeDisplay(typeInfo);
                entry.Types.Add(typeInfo);
            }

            var lineStart = 0;
            var lineNumber = 1;
            while (lineStart <= code.Length)
            {
                var lineEnd = code.IndexOf('\n', lineStart);
                if (lineEnd < 0) lineEnd = code.Length;
                if (code.IndexOf('(', lineStart, lineEnd - lineStart) >= 0)
                {
                    var line = code.Substring(lineStart, lineEnd - lineStart);
                    if (TryParseMethodLine(line, out var methodName, out var modifiers, out var returnType,
                            out var isPublicOrProtected))
                    {
                        var methodAttributes =
                            ParseAttributes(CollectPrecedingAttributes(code, noComments, lineStart));
                        var methodInfo = new ScriptBrowserMethodInfo
                        {
                            Name = methodName,
                            Modifiers = modifiers,
                            ReturnType = returnType,
                            IsPublicOrProtected = isPublicOrProtected,
                            LineNumber = lineNumber
                        };

                        foreach (var attribute in methodAttributes)
                        {
                            methodInfo.Attributes.Add(attribute);
                            AddAttribute(allAttributes, attributeKeys, attribute, entry.AttributeNameSet);
                            if (attribute.Name.Equals("MenuItem", StringComparison.Ordinal))
                            {
                                var menuPath = ExtractFirstStringArgument(attribute.Arguments);
                                if (!string.IsNullOrEmpty(menuPath))
                                {
                                    AddUniqueString(entry.MenuItems, menuPath!);
                                    AddMenuCommand(entry.MenuCommands, menuPath!, methodName);
                                }
                            }
                        }

                        if (isPublicOrProtected && entry.PublicMethods.Count < MaxMethods)
                            entry.PublicMethods.Add(methodInfo);
                        if (entry.AllMethods.Count < MaxMethods)
                            AddUniqueString(entry.AllMethods, methodName);
                    }
                }

                if (lineEnd >= code.Length) break;
                lineStart = lineEnd + 1;
                lineNumber++;
            }

            foreach (var attribute in allAttributes) entry.Attributes.Add(attribute);

            // Also catch menu items declared on unusual declarations (for example properties or fields).
            foreach (var attribute in entry.Attributes)
            {
                if (!attribute.Name.Equals("MenuItem", StringComparison.Ordinal)) continue;
                var menuPath = ExtractFirstStringArgument(attribute.Arguments);
                if (!string.IsNullOrEmpty(menuPath)) AddUniqueString(entry.MenuItems, menuPath!);
            }

            foreach (var attribute in entry.Attributes)
            {
                if (attribute.Name.Equals("CustomEditor", StringComparison.Ordinal) ||
                    attribute.Name.Equals("CustomPropertyDrawer", StringComparison.Ordinal))
                {
                    var target = ExtractTypeArgument(attribute.Arguments);
                    if (!string.IsNullOrEmpty(target)) AddUniqueString(entry.CustomEditorTargets, target!);
                }
            }

            ScriptBrowserTypeInfo? primary = null;
            var primaryKind = "Unknown";
            var bestScore = -1;
            foreach (var type in entry.Types)
            {
                var candidateKind = ClassifyType(type, entry, out var score);
                if (score <= bestScore) continue;
                bestScore = score;
                primary = type;
                primaryKind = candidateKind;
            }

            if (primary == null && DelegateRegex.IsMatch(code))
                primaryKind = "Delegate";

            entry.Kind = primaryKind;
            entry.KindBadge = BadgeForKind(primaryKind);

            var basesShown = new List<string>();
            if (primary != null)
                foreach (var baseType in primary.BaseTypes)
                    if (!IsImpliedBase(primaryKind, baseType))
                        AddUniqueString(basesShown, baseType);

            if (entry.DocSummary.Length >= 4)
            {
                entry.Summary = entry.DocSummary;
            }
            else
            {
                entry.Summary = BuildSummary(entry, primary, primaryKind, basesShown);
            }

            FinalizeEntry(entry);
        }

        private static void FinalizeEntry(ScriptBrowserEntry entry)
        {
            entry.ShortSummary = Truncate(entry.Summary, ShortSummaryLength);
            var builder = new StringBuilder();
            AppendSearchPart(builder, entry.Source.ToString());
            AppendSearchPart(builder, entry.FileName);
            AppendSearchPart(builder, entry.AssetPath);
            AppendSearchPart(builder, entry.FolderPath);
            AppendSearchPart(builder, entry.AssemblyName);
            AppendSearchPart(builder, entry.Kind);
            AppendSearchPart(builder, entry.KindBadge);
            AppendSearchPart(builder, entry.NamespaceDisplay);
            AppendSearchPart(builder, entry.DocSummary);
            AppendSearchPart(builder, entry.Summary);

            foreach (var type in entry.Types)
            {
                AppendSearchPart(builder, type.Name);
                AppendSearchPart(builder, type.Keyword);
                AppendSearchPart(builder, type.Modifiers);
                foreach (var baseType in type.BaseTypes) AppendSearchPart(builder, baseType);
            }

            foreach (var attribute in entry.Attributes) AppendSearchPart(builder, attribute.Raw);
            foreach (var menuItem in entry.MenuItems) AppendSearchPart(builder, menuItem);
            foreach (var command in entry.MenuCommands)
            {
                AppendSearchPart(builder, command.Path);
                AppendSearchPart(builder, command.MethodName);
            }

            foreach (var target in entry.CustomEditorTargets) AppendSearchPart(builder, target);
            foreach (var method in entry.PublicMethods) AppendSearchPart(builder, method.Name);
            foreach (var method in entry.AllMethods) AppendSearchPart(builder, method);
            foreach (var value in entry.Usings) AppendSearchPart(builder, value);
            foreach (var value in entry.Defines) AppendSearchPart(builder, value);

            entry.SearchHaystack = builder.ToString().ToLowerInvariant();
        }

        private static void AppendSearchPart(StringBuilder builder, string? value)
        {
            if (string.IsNullOrEmpty(value)) return;
            builder.Append(value).Append('\n');
        }

    }
}
