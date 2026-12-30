#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;

namespace io.github.ykysnk.ykyToolkit.Editor
{
    internal sealed class PackageSecurityFinding
    {
        internal PackageSecurityFinding(PackageSecuritySeverity severity, string ruleId, string category,
            string title, string description, string filePath, int lineNumber = 0, string evidence = "",
            string snippet = "", int snippetStartLine = 0)
        {
            Severity = severity;
            RuleId = ruleId;
            Category = category;
            Title = title;
            Description = description;
            FilePath = filePath;
            LineNumber = lineNumber;
            Evidence = evidence;
            Snippet = snippet;
            SnippetStartLine = snippetStartLine;
        }

        internal PackageSecuritySeverity Severity { get; }
        internal string RuleId { get; }
        internal string Category { get; }
        internal string Title { get; }
        internal string Description { get; }
        internal string FilePath { get; }
        internal int LineNumber { get; }
        internal string Evidence { get; }
        internal string Snippet { get; }
        internal int SnippetStartLine { get; }

        internal string SeverityLabel => PackageSecurityRules.SeverityLabel(Severity);

        internal string Location => LineNumber > 0
            ? $"{FilePath}:{LineNumber}"
            : FilePath;

        internal static int Compare(PackageSecurityFinding a, PackageSecurityFinding b)
        {
            var bySeverity = ((int)b.Severity).CompareTo((int)a.Severity);
            if (bySeverity != 0) return bySeverity;
            var byPath = string.Compare(a.FilePath, b.FilePath, StringComparison.OrdinalIgnoreCase);
            if (byPath != 0) return byPath;
            var byLine = a.LineNumber.CompareTo(b.LineNumber);
            if (byLine != 0) return byLine;
            return string.Compare(a.RuleId, b.RuleId, StringComparison.Ordinal);
        }
    }

    internal sealed class PackageSecurityScanResult
    {
        internal List<PackageSecurityFinding> Findings { get; } = new();
        internal bool Cancelled { get; set; }
        internal bool ContentRead { get; set; }
        internal string Error { get; set; } = string.Empty;
        internal int ScannedFileCount { get; set; }
        internal int ScannedTextCount { get; set; }
        internal int ScannedBinaryCount { get; set; }

        internal PackageSecuritySeverity HighestSeverity
        {
            get
            {
                var highest = PackageSecuritySeverity.Info;
                foreach (var finding in Findings)
                    if (finding.Severity > highest)
                        highest = finding.Severity;
                return highest;
            }
        }

        internal bool HasFindings => Findings.Count > 0;

        internal bool IsBlocking => HighestSeverity >= PackageSecuritySeverity.High;

        internal int CountOf(PackageSecuritySeverity severity)
        {
            var count = 0;
            foreach (var finding in Findings)
                if (finding.Severity == severity)
                    count++;
            return count;
        }
    }

    /// <summary>
    ///     Static, non-executing security check for a .unitypackage before import. Rules come from the shared JSON
    ///     rule store; the scanner only provides bounded decoding, file metadata and rule evaluation primitives.
    /// </summary>
    internal static class PackageImportSecurityScanner
    {
        private const int MaxTextBytes = 4 * 1024 * 1024;
        private const int MaxBinaryBytes = 16 * 1024 * 1024;
        private const int MaxFindingsPerRulePerFile = 12;
        private const int MaxEvidenceLength = 180;
        private const int MaxSnippetLength = 4_000;
        private const int SnippetContextLines = 2;

        private sealed class LineMatch
        {
            internal int Line;
            internal string Evidence = string.Empty;
            internal string Snippet = string.Empty;
            internal int SnippetStartLine;
        }

        internal static PackageSecurityScanResult Scan(string? packagePath, IReadOnlyList<string> itemPaths,
            CancellationToken cancellationToken = default, string? projectRoot = null)
        {
            var result = new PackageSecurityScanResult();
            if (string.IsNullOrEmpty(projectRoot))
                projectRoot = Path.GetDirectoryName(UnityEngine.Application.dataPath);
            var rules = PackageSecurityRules.GetRules(projectRoot);

            try
            {
                var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                var read = PackageArchiveReader.ForEachEntry(packagePath, MaxBinaryBytes, 2 * 1024 * 1024,
                    entry =>
                    {
                        if (cancellationToken.IsCancellationRequested) throw new OperationCanceledException();
                        var normalized = NormalizePath(entry.Path);
                        if (normalized.Length > 0) seen.Add(normalized);
                        ScanEntry(entry.Path, entry.Asset, entry.AssetTooLarge, rules, result, cancellationToken);
                        return true;
                    }, cancellationToken, out var readError);

                if (read && seen.Count > 0)
                {
                    result.ContentRead = true;
                    foreach (var itemPath in itemPaths)
                    {
                        var normalized = NormalizePath(itemPath);
                        if (normalized.Length == 0 || seen.Contains(normalized)) continue;
                        ScanEntry(normalized, null, false, rules, result, cancellationToken);
                    }
                }
                else
                {
                    var missingPath = string.IsNullOrEmpty(packagePath);
                    result.Error = !string.IsNullOrEmpty(readError)
                        ? readError
                        : missingPath
                            ? "label.package_import_security.scan_no_archive_path_desc"
                            : "label.package_import_security.scan_archive_unavailable_desc";
                    result.Findings.Add(new PackageSecurityFinding(
                        PackageSecuritySeverity.Warning,
                        "scan.archive-unavailable",
                        "Scanner",
                        "label.package_import_security.scan_archive_unavailable_title",
                        missingPath
                            ? "label.package_import_security.scan_no_archive_path_desc"
                            : "label.package_import_security.scan_archive_unavailable_desc",
                        packagePath ?? string.Empty,
                        0,
                        string.IsNullOrEmpty(readError) ? string.Empty : readError));
                    foreach (var itemPath in itemPaths)
                    {
                        if (cancellationToken.IsCancellationRequested)
                        {
                            result.Cancelled = true;
                            return result;
                        }

                        ScanEntry(itemPath, null, false, rules, result, cancellationToken);
                    }
                }
            }
            catch (OperationCanceledException)
            {
                result.Cancelled = true;
            }
            catch (Exception exception)
            {
                result.Error = exception.Message;
                result.Findings.Add(new PackageSecurityFinding(
                    PackageSecuritySeverity.Warning,
                    "scan.failed",
                    "Scanner",
                    "label.package_import_security.scan_failed_title",
                    "label.package_import_security.scan_failed_desc",
                    packagePath ?? string.Empty,
                    0,
                    exception.Message));
            }

            result.Findings.Sort(PackageSecurityFinding.Compare);
            return result;
        }

        private static void ScanEntry(string rawPath, byte[]? asset, bool assetTooLarge,
            IReadOnlyList<PackageSecurityRule> rules, PackageSecurityScanResult result,
            CancellationToken cancellationToken)
        {
            if (cancellationToken.IsCancellationRequested) throw new OperationCanceledException();
            var path = NormalizePath(rawPath);
            if (path.Length == 0) return;
            result.ScannedFileCount++;

            var extension = PackagePreviewFileTypes.GetExtension(path);
            var fileName = GetFileName(path);
            string? plainText = null;
            string? strippedText = null;
            string? binaryStrings = null;
            string[]? sourceLines = null;
            bool countedText = false;
            bool countedBinary = false;
            bool reportedTextLimit = false;
            bool reportedBinaryLimit = false;

            foreach (var rule in rules)
            {
                if (cancellationToken.IsCancellationRequested) throw new OperationCanceledException();
                if (rule.Disabled) continue;
                if (!rule.Match.MatchesMetadata(path, fileName, extension, asset?.Length)) continue;

                if (!rule.Match.HasContentConditions)
                {
                    AddRuleFinding(result, rule, path, 0, string.Empty);
                    continue;
                }

                var needsText = false;
                var needsBinary = false;
                foreach (var condition in rule.Match.Conditions)
                {
                    if (condition.IsHex || condition.Scope == "strings") needsBinary = true;
                    else needsText = true;
                }

                if (needsText && !countedText)
                {
                    result.ScannedTextCount++;
                    countedText = true;
                }
                if (needsBinary && !countedBinary)
                {
                    result.ScannedBinaryCount++;
                    countedBinary = true;
                }

                if (asset == null)
                {
                    if (assetTooLarge)
                    {
                        if (needsText && !reportedTextLimit)
                        {
                            AddFinding(result, PackageSecuritySeverity.High, "scan.file-too-large", "Scanner",
                                "label.package_import_security.script_too_large_title",
                                "label.package_import_security.script_too_large_desc", path);
                            reportedTextLimit = true;
                        }
                        if (needsBinary && !reportedBinaryLimit)
                        {
                            AddFinding(result, PackageSecuritySeverity.High, "scan.file-too-large", "Scanner",
                                "label.package_import_security.binary_too_large_title",
                                "label.package_import_security.binary_too_large_desc", path);
                            reportedBinaryLimit = true;
                        }
                    }
                    continue;
                }

                if (needsText && asset.Length > MaxTextBytes)
                {
                    if (!reportedTextLimit)
                    {
                        AddFinding(result, PackageSecuritySeverity.High, "scan.file-too-large", "Scanner",
                            "label.package_import_security.script_too_large_title",
                            "label.package_import_security.script_too_large_desc", path);
                        reportedTextLimit = true;
                    }
                    continue;
                }
                if (needsBinary && asset.Length > MaxBinaryBytes)
                {
                    if (!reportedBinaryLimit)
                    {
                        AddFinding(result, PackageSecuritySeverity.High, "scan.file-too-large", "Scanner",
                            "label.package_import_security.binary_too_large_title",
                            "label.package_import_security.binary_too_large_desc", path);
                        reportedBinaryLimit = true;
                    }
                    continue;
                }

                var allPassed = true;
                List<LineMatch>? primaryLines = null;
                string? stringEvidence = null;
                byte[]? hexEvidence = null;
                foreach (var condition in rule.Match.Conditions)
                {
                    if (condition.IsHex)
                    {
                        var found = condition.Anywhere
                            ? ContainsBytes(asset, condition.Bytes)
                            : MatchesAt(asset, condition.Bytes, condition.Offset);
                        var passed = condition.Negate ? !found : found;
                        if (!passed)
                        {
                            allPassed = false;
                            break;
                        }
                        if (found && hexEvidence == null) hexEvidence = condition.Bytes;
                        continue;
                    }

                    var regex = condition.Regex;
                    if (regex == null)
                    {
                        allPassed = false;
                        break;
                    }

                    if (condition.Scope == "strings")
                    {
                        binaryStrings ??= ExtractStrings(asset);
                        Match match;
                        try
                        {
                            match = regex.Match(binaryStrings);
                        }
                        catch (RegexMatchTimeoutException)
                        {
                            allPassed = false;
                            break;
                        }
                        var found = match.Success;
                        var passed = condition.Negate ? !found : found;
                        if (!passed)
                        {
                            allPassed = false;
                            break;
                        }
                        if (found && stringEvidence == null) stringEvidence = match.Value;
                        continue;
                    }

                    plainText ??= DecodeText(asset);
                    var strip = condition.StripComments &&
                                (string.Equals(extension, ".cs", StringComparison.OrdinalIgnoreCase) ||
                                 string.Equals(extension, ".csx", StringComparison.OrdinalIgnoreCase));
                    var text = plainText;
                    if (strip)
                    {
                        strippedText ??= StripCSharpComments(plainText!);
                        text = strippedText;
                    }

                    var wholeText = condition.WholeText ||
                                    (regex.Options & (RegexOptions.Multiline | RegexOptions.Singleline)) != 0 ||
                                    condition.Pattern.IndexOf('\n') >= 0 || condition.Pattern.IndexOf('\r') >= 0;
                    if (!wholeText)
                    {
                        var matches = new List<LineMatch>();
                        var lines = text.Split('\n');
                        for (var i = 0; i < lines.Length; i++)
                        {
                            if ((i & 63) == 0 && cancellationToken.IsCancellationRequested)
                                throw new OperationCanceledException();
                            var line = lines[i].TrimEnd('\r');
                            if (line.Length == 0) continue;
                            Match lineMatch;
                            try
                            {
                                lineMatch = regex.Match(line);
                            }
                            catch (RegexMatchTimeoutException)
                            {
                                continue;
                            }
                            if (!lineMatch.Success) continue;
                            var snippet = BuildLineSnippet(sourceLines ??= plainText!.Split('\n'), i,
                                out var snippetStartLine);
                            matches.Add(new LineMatch
                            {
                                Line = i + 1,
                                Evidence = RedactEvidence(line.Trim()),
                                Snippet = snippet,
                                SnippetStartLine = snippetStartLine
                            });
                            if (condition.Negate) break;
                            if (matches.Count >= MaxFindingsPerRulePerFile) break;
                        }
                        var found = matches.Count > 0;
                        var passed = condition.Negate ? !found : found;
                        if (!passed)
                        {
                            allPassed = false;
                            break;
                        }
                        if (!condition.Negate && primaryLines == null && matches.Count > 0)
                            primaryLines = matches;
                    }
                    else
                    {
                        Match match;
                        try
                        {
                            match = regex.Match(text);
                        }
                        catch (RegexMatchTimeoutException)
                        {
                            allPassed = false;
                            break;
                        }
                        var found = match.Success;
                        var passed = condition.Negate ? !found : found;
                        if (!passed)
                        {
                            allPassed = false;
                            break;
                        }
                        if (found && !condition.Negate && primaryLines == null)
                        {
                            var lineNumber = 1;
                            for (var i = 0; i < match.Index && i < text.Length; i++)
                                if (text[i] == '\n') lineNumber++;
                            var lineStart = text.LastIndexOf('\n', Math.Max(0, match.Index - 1)) + 1;
                            var lineEnd = text.IndexOf('\n', Math.Min(match.Index, text.Length - 1));
                            if (lineEnd < lineStart) lineEnd = text.Length;
                            var line = text.Substring(lineStart, Math.Max(0, lineEnd - lineStart)).Trim();
                            var snippet = BuildLineSnippet(sourceLines ??= plainText!.Split('\n'), lineNumber - 1,
                                out var snippetStartLine);
                            primaryLines = new List<LineMatch>
                            {
                                new()
                                {
                                    Line = lineNumber,
                                    Evidence = RedactEvidence(line.Length > 0 ? line : match.Value),
                                    Snippet = snippet,
                                    SnippetStartLine = snippetStartLine
                                }
                            };
                        }
                    }
                }

                if (!allPassed) continue;
                if (primaryLines != null && primaryLines.Count > 0)
                {
                    var added = 0;
                    foreach (var match in primaryLines)
                    {
                        if (added++ >= MaxFindingsPerRulePerFile) break;
                        AddRuleFinding(result, rule, path, match.Line, match.Evidence, match.Snippet,
                            match.SnippetStartLine);
                    }
                }
                else
                {
                    var evidence = stringEvidence != null
                        ? RedactEvidence(stringEvidence)
                        : hexEvidence != null ? FormatHex(hexEvidence) : string.Empty;
                    var snippet = stringEvidence != null
                        ? CapSnippet(stringEvidence)
                        : hexEvidence != null ? CapSnippet(FormatHex(hexEvidence)) : string.Empty;
                    AddRuleFinding(result, rule, path, 0, evidence, snippet);
                }
            }
        }

        private static void AddRuleFinding(PackageSecurityScanResult result, PackageSecurityRule rule, string path,
            int lineNumber, string evidence, string snippet = "", int snippetStartLine = 0)
        {
            result.Findings.Add(new PackageSecurityFinding(
                rule.Severity, rule.Id, rule.Category, rule.Title, rule.Description,
                path, lineNumber, evidence, snippet, snippetStartLine));
        }

        private static string BuildLineSnippet(string[] lines, int lineIndex, out int startLine)
        {
            startLine = 0;
            if (lines == null || lineIndex < 0 || lineIndex >= lines.Length) return string.Empty;
            var first = Math.Max(0, lineIndex - SnippetContextLines);
            var last = Math.Min(lines.Length - 1, lineIndex + SnippetContextLines);
            startLine = first + 1;
            var builder = new StringBuilder();
            for (var i = first; i <= last; i++)
            {
                if (builder.Length > 0) builder.Append('\n');
                var remaining = MaxSnippetLength - builder.Length;
                if (remaining <= 0) break;
                var line = lines[i].TrimEnd('\r').Replace("\t", "    ");
                if (line.Length > remaining)
                {
                    builder.Append(line, 0, Math.Max(0, remaining - 3)).Append("...");
                    break;
                }

                builder.Append(line);
            }

            return builder.ToString();
        }

        private static string CapSnippet(string text)
        {
            if (string.IsNullOrEmpty(text)) return string.Empty;
            text = text.Replace("\r\n", "\n").Replace('\r', '\n').Replace("\t", "    ");
            return text.Length <= MaxSnippetLength
                ? text
                : text.Substring(0, MaxSnippetLength - 3) + "...";
        }

        private static bool MatchesAt(byte[] data, byte[] pattern, int offset)
        {
            if (pattern.Length == 0 || offset < 0 || offset + pattern.Length > data.Length) return false;
            for (var i = 0; i < pattern.Length; i++)
                if (data[offset + i] != pattern[i]) return false;
            return true;
        }

        private static bool ContainsBytes(byte[] data, byte[] pattern)
        {
            if (pattern.Length == 0 || pattern.Length > data.Length) return false;
            var last = data.Length - pattern.Length;
            for (var i = 0; i <= last; i++)
            {
                if (data[i] != pattern[0]) continue;
                var match = true;
                for (var j = 1; j < pattern.Length; j++)
                {
                    if (data[i + j] == pattern[j]) continue;
                    match = false;
                    break;
                }
                if (match) return true;
            }
            return false;
        }

        private static string FormatHex(byte[] bytes)
        {
            if (bytes.Length == 0) return string.Empty;
            var builder = new StringBuilder(bytes.Length * 2 + 2);
            builder.Append("0x");
            foreach (var b in bytes) builder.Append(b.ToString("X2"));
            return builder.ToString();
        }

        private static string ExtractStrings(byte[] data)
        {
            var builder = new StringBuilder(Math.Min(data.Length / 2, 1_000_000));
            var ascii = new StringBuilder();
            var unicode = new StringBuilder();

            void Flush(StringBuilder target)
            {
                if (target.Length >= 4)
                {
                    if (builder.Length > 0) builder.Append('\n');
                    builder.Append(target);
                }
                target.Clear();
            }

            for (var i = 0; i < data.Length; i++)
            {
                var b = data[i];
                if (b >= 0x20 && b <= 0x7E) ascii.Append((char)b);
                else Flush(ascii);
                if (builder.Length > 2_000_000) break;
            }
            Flush(ascii);

            for (var i = 0; i + 1 < data.Length; i += 2)
            {
                var b = data[i];
                var high = data[i + 1];
                if (high == 0 && b >= 0x20 && b <= 0x7E) unicode.Append((char)b);
                else Flush(unicode);
                if (builder.Length > 4_000_000) break;
            }
            Flush(unicode);
            return builder.ToString();
        }

        private static string DecodeText(byte[] data)
        {
            try
            {
                var text = new UTF8Encoding(false, false).GetString(data);
                if (text.Length > 0 && text[0] == '\uFEFF') text = text.Substring(1);
                return text;
            }
            catch (Exception)
            {
                return Encoding.UTF8.GetString(data);
            }
        }

        private static string RedactEvidence(string text)
        {
            if (string.IsNullOrEmpty(text)) return string.Empty;
            text = text.Replace('\t', ' ').Trim();
            if (text.Length <= MaxEvidenceLength) return text;
            return text.Substring(0, MaxEvidenceLength) + "...";
        }

        private static string NormalizePath(string path)
        {
            if (string.IsNullOrEmpty(path)) return string.Empty;
            var normalized = path.Replace('\\', '/').Trim();
            while (normalized.StartsWith("./", StringComparison.Ordinal))
                normalized = normalized.Substring(2);
            if (normalized.Length > 0 && normalized[0] == '\uFEFF') normalized = normalized.Substring(1);
            return normalized.TrimEnd('\r', '\n');
        }

        private static string GetFileName(string path)
        {
            var slash = path.LastIndexOf('/');
            return slash >= 0 ? path.Substring(slash + 1) : path;
        }

        private static void AddFinding(PackageSecurityScanResult result, PackageSecuritySeverity severity,
            string ruleId, string category, string title, string description, string path)
        {
            result.Findings.Add(new PackageSecurityFinding(severity, ruleId, category, title, description, path));
        }

        // -------- C# comment stripping --------

        private static string StripCSharpComments(string text)
        {
            var chars = text.ToCharArray();
            var state = 0; // 0 normal, 1 line comment, 2 block comment, 3 string, 4 verbatim, 5 char
            for (var i = 0; i < chars.Length; i++)
            {
                var c = chars[i];
                var next = i + 1 < chars.Length ? chars[i + 1] : '\0';
                switch (state)
                {
                    case 0:
                        if (c == '/' && next == '/')
                        {
                            chars[i] = chars[i + 1] = ' ';
                            i++;
                            state = 1;
                        }
                        else if (c == '/' && next == '*')
                        {
                            chars[i] = chars[i + 1] = ' ';
                            i++;
                            state = 2;
                        }
                        else if (c == '"' && i > 0 && chars[i - 1] == '@')
                        {
                            state = 4;
                        }
                        else if (c == '"')
                        {
                            state = 3;
                        }
                        else if (c == '\'')
                        {
                            state = 5;
                        }
                        break;
                    case 1:
                        if (c == '\n') state = 0;
                        else if (c != '\r') chars[i] = ' ';
                        break;
                    case 2:
                        if (c == '*' && next == '/')
                        {
                            chars[i] = chars[i + 1] = ' ';
                            i++;
                            state = 0;
                        }
                        else if (c != '\n' && c != '\r')
                        {
                            chars[i] = ' ';
                        }
                        break;
                    case 3:
                        if (c == '\\') i++;
                        else if (c == '"' || c == '\n') state = 0;
                        break;
                    case 4:
                        if (c == '"' && next == '"') i++;
                        else if (c == '"') state = 0;
                        break;
                    case 5:
                        if (c == '\\') i++;
                        else if (c == '\'' || c == '\n') state = 0;
                        break;
                }
            }

            return new string(chars);
        }
    }
}
#endif
