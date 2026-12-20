using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace io.github.ykysnk.ykyToolkit.Editor
{
    internal static partial class ScriptBrowserAnalyzer
    {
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

    }
}
