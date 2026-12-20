using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace io.github.ykysnk.ykyToolkit.Editor
{
    internal static partial class ScriptBrowserAnalyzer
    {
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

    }
}
