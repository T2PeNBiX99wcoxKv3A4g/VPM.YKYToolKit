using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace io.github.ykysnk.ykyToolkit.Editor
{
    /// <summary>
    ///     Lightweight, dependency-free C# source analyzer for the Script Browser. It scans declarations, attributes,
    ///     method signatures and XML documentation with regular expressions and a comment/string sanitizer, and never
    ///     executes or compiles the source. Parse failures are contained per file.
    /// </summary>
    internal static class ScriptBrowserAnalyzer
    {
        private const int MaxUsings = 80;
        private const int MaxAttributes = 80;
        private const int MaxDefines = 40;
        private const int MaxMethods = 240;
        private const int ShortSummaryLength = 170;

        private static readonly Regex TypeRegex = new(
            @"^[ \t]*(?<mods>(?:(?:public|private|protected|internal|static|abstract|sealed|partial|readonly|ref|unsafe|new|file)[ \t]+)*)(?<kind>class|struct|interface|enum|record(?:[ \t]+(?:class|struct))?)[ \t]+(?<name>[\p{L}_][\p{L}\p{Nd}_]*)(?:[ \t]*<[^>{;\n]*>)?(?:[ \t]*\([^)\n]*\))?[ \t]*(?::[ \t]*(?<bases>[^{;\n]+?))?[ \t]*(?<end>\{|;|where\b|$)",
            RegexOptions.Compiled | RegexOptions.Multiline | RegexOptions.CultureInvariant);

        private static readonly Regex UsingRegex = new(
            @"^[ \t]*using[ \t]+(?:static[ \t]+)?(?:[\p{L}_][\p{L}\p{Nd}_]*[ \t]*=[ \t]*)?([\p{L}_][\p{L}\p{Nd}_.]*)[ \t]*;",
            RegexOptions.Compiled | RegexOptions.Multiline | RegexOptions.CultureInvariant);

        private static readonly Regex NamespaceRegex = new(
            @"^[ \t]*namespace[ \t]+([\p{L}_][\p{L}\p{Nd}_.]*)",
            RegexOptions.Compiled | RegexOptions.Multiline | RegexOptions.CultureInvariant);

        private static readonly Regex StringLiteralRegex = new(
            @"""((?:[^""\\]|\\.)*)""",
            RegexOptions.Compiled | RegexOptions.CultureInvariant);

        private static readonly Regex TypeofRegex = new(
            @"typeof[ \t]*\([ \t]*([\p{L}_][\p{L}\p{Nd}_.]*)",
            RegexOptions.Compiled | RegexOptions.CultureInvariant);

        private static readonly Regex XmlSeeRegex = new(
            @"<see(?:also)?[ \t]+cref[ \t]*=[ \t]*""([^""]+)""[ \t]*/?>",
            RegexOptions.Compiled | RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

        private static readonly Regex XmlRefRegex = new(
            @"<(?:paramref|typeparamref)[ \t]+name[ \t]*=[ \t]*""([^""]+)""[ \t]*/?>",
            RegexOptions.Compiled | RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

        private static readonly Regex XmlTagRegex = new(
            @"<[^>]+>",
            RegexOptions.Compiled | RegexOptions.CultureInvariant);

        private static readonly Regex DelegateRegex = new(
            @"\bdelegate\b",
            RegexOptions.Compiled | RegexOptions.CultureInvariant);

        private static readonly HashSet<string> MethodModifiers = new(StringComparer.Ordinal)
        {
            "public", "private", "protected", "internal", "static", "virtual", "override", "abstract", "sealed",
            "async", "extern", "unsafe", "new", "partial", "readonly", "ref"
        };

        private static readonly HashSet<string> NonMethodLeadingWords = new(StringComparer.Ordinal)
        {
            "class", "struct", "interface", "enum", "record", "delegate", "event", "operator", "implicit",
            "explicit", "namespace", "using", "return", "yield", "await", "throw", "new", "if", "for", "foreach",
            "while", "switch", "catch", "lock", "fixed", "do", "else", "try", "get", "set", "add", "remove",
            "checked", "unchecked", "sizeof", "typeof", "nameof", "stackalloc", "where", "case", "default"
        };

        private static readonly HashSet<string> ReservedNames = new(StringComparer.Ordinal)
        {
            "if", "else", "for", "foreach", "while", "do", "switch", "case", "default", "break", "continue",
            "return", "yield", "throw", "try", "catch", "finally", "using", "lock", "fixed", "unsafe", "checked",
            "unchecked", "new", "this", "base", "null", "true", "false", "void", "var", "class", "struct",
            "interface", "enum", "record", "delegate", "event", "operator", "implicit", "explicit", "namespace",
            "get", "set", "add", "remove", "where", "when", "from", "select", "async", "await", "nameof", "sizeof",
            "typeof", "stackalloc", "is", "as", "in", "out", "ref", "params", "static", "public", "private",
            "protected", "internal", "virtual", "override", "abstract", "sealed", "partial", "readonly", "const"
        };

        private static readonly HashSet<string> NonReturnTypeWords = new(StringComparer.Ordinal)
        {
            "return", "yield", "await", "throw", "new", "else", "case", "goto", "using", "lock", "fixed", "if",
            "for", "foreach", "while", "switch", "catch", "do", "try", "get", "set", "add", "remove", "operator",
            "implicit", "explicit", "delegate", "event"
        };

        private static readonly HashSet<string> AttributeTargets = new(StringComparer.Ordinal)
        {
            "assembly", "module", "type", "method", "property", "field", "event", "return", "param", "typevar",
            "generic"
        };

        /// <summary>Fills <paramref name="entry" /> with metadata, a generated summary and a search haystack.</summary>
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

        private static string BuildSummary(ScriptBrowserEntry entry, ScriptBrowserTypeInfo? primary, string kind,
            List<string> basesShown)
        {
            if (primary == null)
            {
                var usingPart = entry.Usings.Count > 0 ? "; using " + JoinLimited(entry.Usings, 3) : string.Empty;
                return $"C# script '{entry.FileName}' - {entry.LineCount.ToString(CultureInfo.InvariantCulture)} line(s); no type declarations parsed{usingPart}.";
            }

            var builder = new StringBuilder();
            builder.Append(kind);
            if (!string.IsNullOrEmpty(primary.Name)) builder.Append(" '").Append(primary.Name).Append('\'');
            if (basesShown.Count > 0) builder.Append(" : ").Append(string.Join(", ", basesShown));

            var details = new List<string>();
            if (entry.MenuItems.Count > 0) details.Add("menu: " + JoinLimited(entry.MenuItems, 3));
            if (entry.CustomEditorTargets.Count > 0)
                details.Add("custom inspector/drawer for " + JoinLimited(entry.CustomEditorTargets, 3));
            if (entry.AttributeNameSet.Contains("InitializeOnLoad")) details.Add("runs on editor load");
            if (entry.AttributeNameSet.Contains("InitializeOnLoadMethod")) details.Add("editor-load initializer");
            if (entry.AttributeNameSet.Contains("RuntimeInitializeOnLoadMethod")) details.Add("runtime initializer");
            if (entry.AttributeNameSet.Contains("ExecuteAlways") || entry.AttributeNameSet.Contains("ExecuteInEditMode"))
                details.Add("executes in edit mode");
            if (entry.AttributeNameSet.Contains("CreateAssetMenu")) details.Add("creatable asset");
            if (entry.AttributeNameSet.Contains("UdonBehaviourSyncMode") &&
                !kind.Equals("UdonSharpBehaviour", StringComparison.Ordinal))
                details.Add("Udon sync mode");

            if (details.Count > 0) builder.Append(" - ").Append(string.Join("; ", details));

            var methodNames = new List<string>();
            foreach (var method in entry.PublicMethods)
                if (!string.IsNullOrEmpty(method.Name))
                    AddUniqueString(methodNames, method.Name);
            if (methodNames.Count == 0)
                foreach (var method in entry.AllMethods)
                    AddUniqueString(methodNames, method);

            if (methodNames.Count > 0)
                builder.Append(details.Count > 0 ? "; methods: " : " - methods: ").Append(JoinLimited(methodNames, 6));

            if (entry.Types.Count > 1)
                builder.Append(" (+").Append((entry.Types.Count - 1).ToString(CultureInfo.InvariantCulture))
                    .Append(" more)");

            if (details.Count == 0 && methodNames.Count == 0)
                builder.Append(" - ").Append(entry.LineCount.ToString(CultureInfo.InvariantCulture)).Append(" line(s)");

            return builder.ToString();
        }

        private static string JoinLimited(IReadOnlyList<string> values, int max)
        {
            if (values.Count == 0) return string.Empty;
            var builder = new StringBuilder();
            var count = Math.Min(values.Count, max);
            for (var i = 0; i < count; i++)
            {
                if (i > 0) builder.Append(", ");
                builder.Append(values[i]);
            }

            if (values.Count > max)
                builder.Append(" (+").Append((values.Count - max).ToString(CultureInfo.InvariantCulture)).Append(" more)");
            return builder.ToString();
        }

        private static string Truncate(string value, int max)
        {
            if (value.Length <= max) return value;
            return max <= 3 ? value.Substring(0, max) : value.Substring(0, max - 3) + "...";
        }

        private static string BuildTypeDisplay(ScriptBrowserTypeInfo type)
        {
            var builder = new StringBuilder();
            if (!string.IsNullOrEmpty(type.Modifiers)) builder.Append(type.Modifiers).Append(' ');
            builder.Append(type.Keyword).Append(' ').Append(type.Name);
            if (type.BaseTypes.Count > 0) builder.Append(" : ").Append(string.Join(", ", type.BaseTypes));
            if (type.Attributes.Count > 0)
            {
                builder.Append("  ");
                foreach (var attribute in type.Attributes) builder.Append(attribute.Raw);
            }

            return builder.ToString();
        }

        private static string ClassifyType(ScriptBrowserTypeInfo type, ScriptBrowserEntry entry, out int score)
        {
            var bases = type.BaseTypes;
            var attributeNames = new HashSet<string>(StringComparer.Ordinal);
            foreach (var attribute in type.Attributes) attributeNames.Add(attribute.Name);

            if (HasBaseContaining(bases, "EditorWindow"))
            {
                score = 100;
                return "EditorWindow";
            }

            if (HasBaseNamed(bases, "PropertyDrawer") || attributeNames.Contains("CustomPropertyDrawer"))
            {
                score = 95;
                return "PropertyDrawer";
            }

            if (attributeNames.Contains("CustomEditor") || HasBaseNamed(bases, "Editor") ||
                HasBaseEndingWith(bases, "Editor") || HasBaseContaining(bases, "EditorWithPreview") ||
                HasBaseNamed(bases, "ShaderGUI"))
            {
                score = 94;
                return "Editor";
            }

            if (HasBaseContaining(bases, "UdonSharpBehaviour") || attributeNames.Contains("UdonSharpBehaviour") ||
                attributeNames.Contains("UdonBehaviourSyncMode"))
            {
                score = 92;
                return "UdonSharpBehaviour";
            }

            if (HasBaseContaining(bases, "AssetPostprocessor"))
            {
                score = 90;
                return "AssetPostprocessor";
            }

            if (HasBaseContaining(bases, "AssetModificationProcessor"))
            {
                score = 90;
                return "AssetModificationProcessor";
            }

            if (HasBaseContaining(bases, "ScriptableSingleton"))
            {
                score = 90;
                return "ScriptableSingleton";
            }

            if (HasBaseContaining(bases, "StateMachineBehaviour"))
            {
                score = 88;
                return "StateMachineBehaviour";
            }

            if (HasBaseContaining(bases, "MonoBehaviour"))
            {
                score = 85;
                return "MonoBehaviour";
            }

            if (HasBaseContaining(bases, "ScriptableObject") || attributeNames.Contains("CreateAssetMenu"))
            {
                score = 82;
                return "ScriptableObject";
            }

            if (type.Keyword.Equals("interface", StringComparison.Ordinal))
            {
                score = 36;
                return "Interface";
            }

            if (type.Keyword.Equals("struct", StringComparison.Ordinal))
            {
                score = 35;
                return "Struct";
            }

            if (type.Keyword.Equals("enum", StringComparison.Ordinal))
            {
                score = 20;
                return "Enum";
            }

            if (type.Keyword.Equals("record", StringComparison.Ordinal))
            {
                score = 38;
                return "Record";
            }

            if (type.Keyword.Equals("class", StringComparison.Ordinal))
            {
                if (type.IsStatic)
                {
                    if (entry.AttributeNameSet.Contains("MenuItem") ||
                        entry.AttributeNameSet.Contains("InitializeOnLoad") ||
                        entry.AttributeNameSet.Contains("InitializeOnLoadMethod"))
                    {
                        score = 70;
                        return "Editor Utility";
                    }

                    score = 45;
                    return "Static Class";
                }

                score = 40;
                return "Class";
            }

            score = 10;
            return "Class";
        }

        private static string BadgeForKind(string kind) => kind switch
        {
            "EditorWindow" => "EditorWindow",
            "Editor" => "Editor",
            "PropertyDrawer" => "PropertyDrawer",
            "AssetPostprocessor" => "Postprocessor",
            "AssetModificationProcessor" => "Postprocessor",
            "UdonSharpBehaviour" => "UdonSharp",
            "StateMachineBehaviour" => "StateMachine",
            "MonoBehaviour" => "MonoBehaviour",
            "ScriptableObject" => "ScriptableObject",
            "ScriptableSingleton" => "ScriptableSingleton",
            "Editor Utility" => "Editor Utility",
            "Static Class" => "Static Class",
            "Interface" => "Interface",
            "Struct" => "Struct",
            "Enum" => "Enum",
            "Record" => "Record",
            "Delegate" => "Delegate",
            "Class" => "Class",
            _ => "Unknown"
        };

        private static bool IsImpliedBase(string kind, string baseName) => kind switch
        {
            "EditorWindow" => baseName.Equals("EditorWindow", StringComparison.Ordinal),
            "Editor" => baseName.Equals("Editor", StringComparison.Ordinal) ||
                        baseName.EndsWith("Editor", StringComparison.Ordinal),
            "PropertyDrawer" => baseName.Equals("PropertyDrawer", StringComparison.Ordinal),
            "UdonSharpBehaviour" => baseName.Equals("UdonSharpBehaviour", StringComparison.Ordinal) ||
                                    baseName.Equals("MonoBehaviour", StringComparison.Ordinal),
            "StateMachineBehaviour" => baseName.Equals("StateMachineBehaviour", StringComparison.Ordinal),
            "MonoBehaviour" => baseName.Equals("MonoBehaviour", StringComparison.Ordinal),
            "ScriptableObject" => baseName.Equals("ScriptableObject", StringComparison.Ordinal),
            "ScriptableSingleton" => baseName.Equals("ScriptableSingleton", StringComparison.Ordinal),
            "AssetPostprocessor" => baseName.Equals("AssetPostprocessor", StringComparison.Ordinal),
            "AssetModificationProcessor" => baseName.Equals("AssetModificationProcessor", StringComparison.Ordinal),
            _ => false
        };

        private static bool HasBaseContaining(List<string> bases, string token)
        {
            foreach (var baseType in bases)
                if (baseType.IndexOf(token, StringComparison.Ordinal) >= 0)
                    return true;
            return false;
        }

        private static bool HasBaseNamed(List<string> bases, string name)
        {
            foreach (var baseType in bases)
                if (baseType.Equals(name, StringComparison.Ordinal))
                    return true;
            return false;
        }

        private static bool HasBaseEndingWith(List<string> bases, string suffix)
        {
            foreach (var baseType in bases)
                if (baseType.EndsWith(suffix, StringComparison.Ordinal))
                    return true;
            return false;
        }

        private static void ParseBaseList(string raw, string keyword, List<string> bases)
        {
            if (string.IsNullOrWhiteSpace(raw)) return;

            var trimmed = raw.Trim();
            var whereIndex = trimmed.IndexOf(" where ", StringComparison.Ordinal);
            if (whereIndex >= 0) trimmed = trimmed.Substring(0, whereIndex).Trim();
            if (trimmed.EndsWith(" where", StringComparison.Ordinal))
                trimmed = trimmed.Substring(0, trimmed.Length - " where".Length).Trim();
            if (trimmed.Length == 0) return;

            foreach (var part in SplitTopLevel(trimmed, ','))
            {
                var simplified = SimplifyTypeName(part);
                if (simplified.Length == 0) continue;
                if (keyword.Equals("enum", StringComparison.Ordinal) && simplified.Equals("byte", StringComparison.Ordinal)) continue;
                AddUniqueString(bases, simplified);
            }
        }

        private static string SimplifyTypeName(string raw)
        {
            var value = raw.Trim();
            if (value.Length == 0) return string.Empty;

            var whereIndex = value.IndexOf(" where ", StringComparison.Ordinal);
            if (whereIndex >= 0) value = value.Substring(0, whereIndex).Trim();

            // Drop record primary constructor arguments, generic arguments and array/nullable markers.
            var builder = new StringBuilder(value.Length);
            var depth = 0;
            foreach (var c in value)
            {
                if (c == '<') depth++;
                else if (c == '>')
                {
                    if (depth > 0) depth--;
                }
                else if (depth == 0)
                {
                    if (c == '(') break;
                    builder.Append(c);
                }
            }

            value = builder.ToString().Trim();
            value = value.TrimEnd('?', '*', '&', '[', ']').Trim();
            if (value.Length == 0) return string.Empty;
            var lastDot = value.LastIndexOf('.');
            if (lastDot >= 0 && lastDot + 1 < value.Length) value = value.Substring(lastDot + 1);
            var lastColon = value.LastIndexOf(':');
            if (lastColon >= 0 && lastColon + 1 < value.Length) value = value.Substring(lastColon + 1);
            return value.Trim();
        }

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

        private static int FindTopLevelColon(string text)
        {
            var paren = 0;
            var bracket = 0;
            var inString = false;
            var inChar = false;
            for (var i = 0; i < text.Length; i++)
            {
                var c = text[i];
                if (inString)
                {
                    if (c == '\\')
                    {
                        i++;
                        continue;
                    }

                    if (c == '"') inString = false;
                    continue;
                }

                if (inChar)
                {
                    if (c == '\\')
                    {
                        i++;
                        continue;
                    }

                    if (c == '\'') inChar = false;
                    continue;
                }

                switch (c)
                {
                    case '"':
                        inString = true;
                        break;
                    case '\'':
                        inChar = true;
                        break;
                    case '(':
                        paren++;
                        break;
                    case ')':
                        if (paren > 0) paren--;
                        break;
                    case '[':
                        bracket++;
                        break;
                    case ']':
                        if (bracket > 0) bracket--;
                        break;
                    case ':':
                        if (paren == 0 && bracket == 0)
                        {
                            if (i + 1 < text.Length && text[i + 1] == ':') break;
                            if (i > 0 && text[i - 1] == ':') break;
                            return i;
                        }

                        break;
                }
            }

            return -1;
        }

        private static List<string> SplitTopLevel(string text, char separator)
        {
            var parts = new List<string>();
            var start = 0;
            var paren = 0;
            var bracket = 0;
            var brace = 0;
            var inString = false;
            var inChar = false;
            for (var i = 0; i < text.Length; i++)
            {
                var c = text[i];
                if (inString)
                {
                    if (c == '\\')
                    {
                        i++;
                        continue;
                    }

                    if (c == '"') inString = false;
                    continue;
                }

                if (inChar)
                {
                    if (c == '\\')
                    {
                        i++;
                        continue;
                    }

                    if (c == '\'') inChar = false;
                    continue;
                }

                switch (c)
                {
                    case '"':
                        inString = true;
                        break;
                    case '\'':
                        inChar = true;
                        break;
                    case '(':
                        paren++;
                        break;
                    case ')':
                        if (paren > 0) paren--;
                        break;
                    case '[':
                        bracket++;
                        break;
                    case ']':
                        if (bracket > 0) bracket--;
                        break;
                    case '{':
                        brace++;
                        break;
                    case '}':
                        if (brace > 0) brace--;
                        break;
                    default:
                        if (c == separator && paren == 0 && bracket == 0 && brace == 0)
                        {
                            parts.Add(text.Substring(start, i - start));
                            start = i + 1;
                        }

                        break;
                }
            }

            if (start <= text.Length) parts.Add(text.Substring(start));
            return parts;
        }

        private static string? ExtractFirstStringArgument(string arguments)
        {
            if (string.IsNullOrEmpty(arguments)) return null;
            var match = StringLiteralRegex.Match(arguments);
            if (!match.Success) return null;
            var value = match.Groups[1].Value;
            value = value.Replace("\\\"", "\"").Replace("\\\\", "\\");
            return value.Length > 0 ? value : null;
        }

        private static string? ExtractTypeArgument(string arguments)
        {
            if (string.IsNullOrEmpty(arguments)) return null;
            var match = TypeofRegex.Match(arguments);
            if (!match.Success) return null;
            var simplified = SimplifyTypeName(match.Groups[1].Value);
            return simplified.Length > 0 ? simplified : null;
        }

        private static bool TryParseMethodLine(string line, out string name, out string modifiers,
            out string returnType, out bool isPublicOrProtected)
        {
            name = string.Empty;
            modifiers = string.Empty;
            returnType = string.Empty;
            isPublicOrProtected = false;

            var length = line.Length;
            var pos = 0;
            var restStart = 0;
            var modTokens = new List<string>();
            while (pos < length)
            {
                while (pos < length && (line[pos] == ' ' || line[pos] == '\t')) pos++;
                if (pos >= length) break;
                var wordStart = pos;
                while (pos < length && (char.IsLetterOrDigit(line[pos]) || line[pos] == '_')) pos++;
                if (pos == wordStart) break;
                var word = line.Substring(wordStart, pos - wordStart);
                if (!MethodModifiers.Contains(word)) break;
                modTokens.Add(word);
                restStart = pos;
            }

            var rest = line.Substring(restStart).TrimStart();
            if (rest.Length == 0) return false;

            var firstWordEnd = 0;
            while (firstWordEnd < rest.Length &&
                   (char.IsLetterOrDigit(rest[firstWordEnd]) || rest[firstWordEnd] == '_')) firstWordEnd++;
            var firstWord = rest.Substring(0, firstWordEnd);
            if (NonMethodLeadingWords.Contains(firstWord)) return false;

            var parenIndex = -1;
            for (var i = 0; i < rest.Length; i++)
            {
                var c = rest[i];
                if (c == '(')
                {
                    parenIndex = i;
                    break;
                }

                if (c == '=' || c == '{' || c == '}' || c == ';') return false;
            }

            if (parenIndex <= 0) return false;

            var beforeParen = rest.Substring(0, parenIndex).TrimEnd();
            if (beforeParen.Length == 0) return false;

            if (beforeParen[beforeParen.Length - 1] == '>')
            {
                var depth = 0;
                var k = beforeParen.Length - 1;
                for (; k >= 0; k--)
                {
                    if (beforeParen[k] == '>') depth++;
                    else if (beforeParen[k] == '<')
                    {
                        depth--;
                        if (depth == 0) break;
                    }
                }

                if (k <= 0) return false;
                beforeParen = beforeParen.Substring(0, k).TrimEnd();
                if (beforeParen.Length == 0) return false;
            }

            var nameStart = beforeParen.Length;
            while (nameStart > 0 && (char.IsLetterOrDigit(beforeParen[nameStart - 1]) ||
                                     beforeParen[nameStart - 1] == '_')) nameStart--;
            if (nameStart == beforeParen.Length) return false;

            var candidateName = beforeParen.Substring(nameStart);
            if (!IsValidIdentifierStart(candidateName[0])) return false;
            if (ReservedNames.Contains(candidateName)) return false;

            var beforeName = beforeParen.Substring(0, nameStart).TrimEnd();
            if (beforeName.Length == 0) return false;

            var lastReturnChar = beforeName[beforeName.Length - 1];
            if (!(char.IsLetterOrDigit(lastReturnChar) || lastReturnChar == '_' || lastReturnChar == '>' ||
                  lastReturnChar == ']' || lastReturnChar == '?' || lastReturnChar == '*' || lastReturnChar == '&'))
                return false;

            var beforeFirstEnd = 0;
            while (beforeFirstEnd < beforeName.Length &&
                   (char.IsLetterOrDigit(beforeName[beforeFirstEnd]) || beforeName[beforeFirstEnd] == '_'))
                beforeFirstEnd++;
            var beforeFirst = beforeName.Substring(0, beforeFirstEnd);
            if (beforeFirst.Length == 0 || NonReturnTypeWords.Contains(beforeFirst)) return false;

            name = candidateName;
            returnType = beforeName;
            modifiers = string.Join(" ", modTokens);
            isPublicOrProtected = modTokens.Contains("public") || modTokens.Contains("protected");
            return true;
        }

        private static bool IsValidIdentifierStart(char c) => char.IsLetter(c) || c == '_';

        private static bool HasWord(string modifiers, string word)
        {
            if (modifiers.Length == 0) return false;
            var index = 0;
            while (index < modifiers.Length)
            {
                while (index < modifiers.Length && modifiers[index] == ' ') index++;
                var start = index;
                while (index < modifiers.Length && modifiers[index] != ' ') index++;
                if (index == start) break;
                if (index - start == word.Length &&
                    string.CompareOrdinal(modifiers, start, word, 0, word.Length) == 0) return true;
            }

            return false;
        }

        private static string CollapseWhitespace(string value)
        {
            if (string.IsNullOrEmpty(value)) return string.Empty;
            var builder = new StringBuilder(value.Length);
            var pendingSpace = false;
            foreach (var c in value)
            {
                if (char.IsWhiteSpace(c))
                {
                    pendingSpace = builder.Length > 0;
                    continue;
                }

                if (pendingSpace)
                {
                    builder.Append(' ');
                    pendingSpace = false;
                }

                builder.Append(c);
            }

            return builder.ToString().Trim();
        }

        private static void AddAttribute(List<ScriptBrowserAttributeInfo> attributes,
            HashSet<string> keys, ScriptBrowserAttributeInfo attribute, HashSet<string> names)
        {
            names.Add(attribute.Name);
            if (attributes.Count >= MaxAttributes) return;
            if (!keys.Add(attribute.Raw)) return;
            attributes.Add(attribute);
        }

        private static void AddMenuCommand(List<ScriptBrowserMenuCommand> commands, string path, string methodName)
        {
            foreach (var command in commands)
                if (command.Path.Equals(path, StringComparison.Ordinal) &&
                    command.MethodName.Equals(methodName, StringComparison.Ordinal)) return;
            if (commands.Count < 24) commands.Add(new ScriptBrowserMenuCommand(path, methodName));
        }

        private static void AddUniqueString(List<string> list, string value)
        {
            if (string.IsNullOrEmpty(value)) return;
            foreach (var existing in list)
                if (existing.Equals(value, StringComparison.Ordinal)) return;
            list.Add(value);
        }

        private static int CountLines(string text)
        {
            if (text.Length == 0) return 0;
            var count = 1;
            for (var i = 0; i < text.Length; i++)
                if (text[i] == '\n') count++;
            if (text[text.Length - 1] == '\n') count--;
            return count;
        }

        private static int CountLinesUpTo(string text, int index)
        {
            var line = 1;
            var limit = Math.Min(index, text.Length);
            for (var i = 0; i < limit; i++)
                if (text[i] == '\n') line++;
            return line;
        }

        private enum SanitizeState
        {
            Normal,
            LineComment,
            BlockComment,
            String,
            VerbatimString,
            Char
        }

        /// <summary>
        ///     Produces two same-length views of the source: <paramref name="code" /> has comments, string/char literal
        ///     contents and preprocessor directive lines blanked (newlines preserved); <paramref name="noComments" /> keeps
        ///     string literals so attribute arguments can be read. Bracket positions match between both views.
        /// </summary>
        private static void Sanitize(string text, out string code, out string noComments)
        {
            var length = text.Length;
            var codeChars = new char[length];
            var noCommentChars = new char[length];
            var state = SanitizeState.Normal;
            var i = 0;
            while (i < length)
            {
                var c = text[i];
                var next = i + 1 < length ? text[i + 1] : '\0';
                switch (state)
                {
                    case SanitizeState.Normal:
                        if (c == '/' && next == '/')
                        {
                            codeChars[i] = ' ';
                            noCommentChars[i] = ' ';
                            if (i + 1 < length)
                            {
                                codeChars[i + 1] = ' ';
                                noCommentChars[i + 1] = ' ';
                            }

                            state = SanitizeState.LineComment;
                            i += 2;
                        }
                        else if (c == '/' && next == '*')
                        {
                            codeChars[i] = ' ';
                            noCommentChars[i] = ' ';
                            if (i + 1 < length)
                            {
                                codeChars[i + 1] = ' ';
                                noCommentChars[i + 1] = ' ';
                            }

                            state = SanitizeState.BlockComment;
                            i += 2;
                        }
                        else if (c == '@' && next == '"')
                        {
                            codeChars[i] = ' ';
                            noCommentChars[i] = '@';
                            if (i + 1 < length)
                            {
                                codeChars[i + 1] = ' ';
                                noCommentChars[i + 1] = '"';
                            }

                            state = SanitizeState.VerbatimString;
                            i += 2;
                        }
                        else if (c == '"')
                        {
                            codeChars[i] = ' ';
                            noCommentChars[i] = '"';
                            state = SanitizeState.String;
                            i++;
                        }
                        else if (c == '\'')
                        {
                            codeChars[i] = ' ';
                            noCommentChars[i] = '\'';
                            state = SanitizeState.Char;
                            i++;
                        }
                        else
                        {
                            codeChars[i] = c;
                            noCommentChars[i] = c;
                            i++;
                        }

                        break;

                    case SanitizeState.LineComment:
                        if (c == '\n')
                        {
                            codeChars[i] = '\n';
                            noCommentChars[i] = '\n';
                            state = SanitizeState.Normal;
                        }
                        else
                        {
                            codeChars[i] = ' ';
                            noCommentChars[i] = ' ';
                        }

                        i++;
                        break;

                    case SanitizeState.BlockComment:
                        if (c == '*' && next == '/')
                        {
                            codeChars[i] = ' ';
                            noCommentChars[i] = ' ';
                            if (i + 1 < length)
                            {
                                codeChars[i + 1] = ' ';
                                noCommentChars[i + 1] = ' ';
                            }

                            state = SanitizeState.Normal;
                            i += 2;
                        }
                        else
                        {
                            var keepNewLine = c == '\n';
                            codeChars[i] = keepNewLine ? '\n' : ' ';
                            noCommentChars[i] = keepNewLine ? '\n' : ' ';
                            i++;
                        }

                        break;

                    case SanitizeState.String:
                        if (c == '\\')
                        {
                            codeChars[i] = ' ';
                            noCommentChars[i] = c;
                            if (i + 1 < length)
                            {
                                var escaped = text[i + 1];
                                codeChars[i + 1] = escaped == '\n' ? '\n' : ' ';
                                noCommentChars[i + 1] = escaped;
                                i += 2;
                            }
                            else
                            {
                                i++;
                            }
                        }
                        else if (c == '"')
                        {
                            codeChars[i] = ' ';
                            noCommentChars[i] = '"';
                            state = SanitizeState.Normal;
                            i++;
                        }
                        else
                        {
                            codeChars[i] = c == '\n' ? '\n' : ' ';
                            noCommentChars[i] = c;
                            i++;
                        }

                        break;

                    case SanitizeState.VerbatimString:
                        if (c == '"' && next == '"')
                        {
                            codeChars[i] = ' ';
                            noCommentChars[i] = '"';
                            if (i + 1 < length)
                            {
                                codeChars[i + 1] = ' ';
                                noCommentChars[i + 1] = '"';
                            }

                            i += 2;
                        }
                        else if (c == '"')
                        {
                            codeChars[i] = ' ';
                            noCommentChars[i] = '"';
                            state = SanitizeState.Normal;
                            i++;
                        }
                        else
                        {
                            codeChars[i] = c == '\n' ? '\n' : ' ';
                            noCommentChars[i] = c;
                            i++;
                        }

                        break;

                    case SanitizeState.Char:
                        if (c == '\\')
                        {
                            codeChars[i] = ' ';
                            noCommentChars[i] = c;
                            if (i + 1 < length)
                            {
                                var escaped = text[i + 1];
                                codeChars[i + 1] = escaped == '\n' ? '\n' : ' ';
                                noCommentChars[i + 1] = escaped;
                                i += 2;
                            }
                            else
                            {
                                i++;
                            }
                        }
                        else if (c == '\'')
                        {
                            codeChars[i] = ' ';
                            noCommentChars[i] = '\'';
                            state = SanitizeState.Normal;
                            i++;
                        }
                        else
                        {
                            codeChars[i] = c == '\n' ? '\n' : ' ';
                            noCommentChars[i] = c;
                            i++;
                        }

                        break;
                }
            }

            BlankPreprocessorLines(codeChars);
            BlankPreprocessorLines(noCommentChars);
            code = new string(codeChars);
            noComments = new string(noCommentChars);
        }

        private static void BlankPreprocessorLines(char[] chars)
        {
            var length = chars.Length;
            var lineStart = 0;
            while (lineStart < length)
            {
                var lineEnd = Array.IndexOf(chars, '\n', lineStart);
                if (lineEnd < 0) lineEnd = length;
                var index = lineStart;
                while (index < lineEnd && (chars[index] == ' ' || chars[index] == '\t')) index++;
                if (index < lineEnd && chars[index] == '#')
                    for (var k = index; k < lineEnd; k++)
                        chars[k] = ' ';

                if (lineEnd >= length) break;
                lineStart = lineEnd + 1;
            }
        }
    }
}
