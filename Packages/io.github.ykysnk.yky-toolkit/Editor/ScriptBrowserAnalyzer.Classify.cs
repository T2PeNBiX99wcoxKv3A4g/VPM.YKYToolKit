using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace io.github.ykysnk.ykyToolkit.Editor
{
    internal static partial class ScriptBrowserAnalyzer
    {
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

    }
}
