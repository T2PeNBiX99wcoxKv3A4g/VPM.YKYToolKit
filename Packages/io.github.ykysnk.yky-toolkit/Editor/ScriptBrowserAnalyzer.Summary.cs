using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace io.github.ykysnk.ykyToolkit.Editor
{
    internal static partial class ScriptBrowserAnalyzer
    {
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

    }
}
