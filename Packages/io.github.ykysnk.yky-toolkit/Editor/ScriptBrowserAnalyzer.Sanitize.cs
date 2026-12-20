using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace io.github.ykysnk.ykyToolkit.Editor
{
    internal static partial class ScriptBrowserAnalyzer
    {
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
