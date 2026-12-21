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
            string title, string description, string filePath, int lineNumber = 0, string evidence = "")
        {
            Severity = severity;
            RuleId = ruleId;
            Category = category;
            Title = title;
            Description = description;
            FilePath = filePath;
            LineNumber = lineNumber;
            Evidence = evidence;
        }

        internal PackageSecuritySeverity Severity { get; }
        internal string RuleId { get; }
        internal string Category { get; }
        internal string Title { get; }
        internal string Description { get; }
        internal string FilePath { get; }
        internal int LineNumber { get; }
        internal string Evidence { get; }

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
    ///     Static, non-executing security check for a .unitypackage before import. It reads the package archive as a
    ///     tar.gz stream, inspects file types, C#/script text and binary strings against the rule set, and never loads or
    ///     executes any file from the package.
    /// </summary>
    internal static class PackageImportSecurityScanner
    {
        private const int MaxTextBytes = 4 * 1024 * 1024;
        private const int MaxBinaryBytes = 16 * 1024 * 1024;
        private const int MaxFindingsPerRulePerFile = 12;
        private const int MaxEvidenceLength = 180;

        internal static PackageSecurityScanResult Scan(string? packagePath, IReadOnlyList<string> itemPaths,
            CancellationToken cancellationToken = default, string? projectRoot = null)
        {
            var result = new PackageSecurityScanResult();
            if (string.IsNullOrEmpty(projectRoot))
                projectRoot = Path.GetDirectoryName(UnityEngine.Application.dataPath);
            var textRules = PackageSecurityRules.GetTextRules(projectRoot);
            var binaryRules = PackageSecurityRules.GetBinaryRules(projectRoot);

            try
            {
                var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                var read = PackageArchiveReader.ForEachEntry(packagePath, MaxBinaryBytes, 2 * 1024 * 1024,
                    entry =>
                    {
                        if (cancellationToken.IsCancellationRequested) throw new OperationCanceledException();
                        var normalized = NormalizePath(entry.Path);
                        if (normalized.Length > 0) seen.Add(normalized);
                        ScanEntry(entry.Path, entry.Asset, entry.AssetTooLarge, textRules, binaryRules, result,
                            cancellationToken);
                        return true;
                    }, cancellationToken, out var readError);

                if (read && seen.Count > 0)
                {
                    result.ContentRead = true;
                    // Include any item paths Unity extracted but whose archive entry was not matched, so file-type rules
                    // still run for them.
                    foreach (var itemPath in itemPaths)
                    {
                        var normalized = NormalizePath(itemPath);
                        if (normalized.Length == 0 || seen.Contains(normalized)) continue;
                        ScanEntry(normalized, null, false, textRules, binaryRules, result, cancellationToken);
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

                        ScanEntry(itemPath, null, false, textRules, binaryRules, result, cancellationToken);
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

        private static void ScanEntry(string rawPath, byte[]? asset, bool tooLarge,
            IReadOnlyList<PackageSecurityRule> textRules, IReadOnlyList<PackageSecurityRule> binaryRules,
            PackageSecurityScanResult result, CancellationToken cancellationToken)
        {
            if (cancellationToken.IsCancellationRequested) throw new OperationCanceledException();
            var path = NormalizePath(rawPath);
            if (path.Length == 0) return;
            result.ScannedFileCount++;

            if (IsUnsafePath(path))
            {
                result.Findings.Add(new PackageSecurityFinding(
                    PackageSecuritySeverity.Critical,
                    "path.traversal",
                    "File path",
                    "label.package_import_security.path_traversal_title",
                    "label.package_import_security.path_traversal_desc",
                    path));
                return;
            }

            var extension = PackagePreviewFileTypes.GetExtension(path);
            ApplyFileTypeRules(path, extension, result);

            if (PackageSecurityRules.IsTextScript(extension))
            {
                result.ScannedTextCount++;
                if (tooLarge)
                {
                    AddFinding(result, PackageSecuritySeverity.High, "scan.file-too-large", "Scanner",
                        "label.package_import_security.script_too_large_title",
                        "label.package_import_security.script_too_large_desc", path);
                    return;
                }

                if (asset == null) return;
                ScanText(path, extension, asset, textRules, result, cancellationToken);
                return;
            }

            if (PackageSecurityRules.IsBinaryToInspect(extension))
            {
                result.ScannedBinaryCount++;
                if (tooLarge)
                {
                    AddFinding(result, PackageSecuritySeverity.High, "scan.file-too-large", "Scanner",
                        "label.package_import_security.binary_too_large_title",
                        "label.package_import_security.binary_too_large_desc", path);
                    return;
                }

                if (asset == null) return;
                InspectBinaryHeader(path, extension, asset, result);
                ScanBinaryStrings(path, extension, asset, binaryRules, result, cancellationToken);
            }
        }

        private static void ApplyFileTypeRules(string path, string extension, PackageSecurityScanResult result)
        {
            if (string.Equals(extension, ".dll", StringComparison.OrdinalIgnoreCase))
            {
                AddFinding(result, PackageSecuritySeverity.High, "file.dll-import", "File type",
                    "label.package_import_security.file_dll_title",
                    "label.package_import_security.file_dll_desc", path);
                return;
            }

            if (PackageSecurityRules.IsCriticalExtension(extension))
            {
                AddFinding(result, PackageSecuritySeverity.Critical, "file.executable-import", "File type",
                    "label.package_import_security.file_executable_title",
                    "label.package_import_security.file_executable_desc", path);
                return;
            }

            if (PackageSecurityRules.IsHighRiskExtension(extension))
            {
                var isNestedPackage = string.Equals(extension, ".unitypackage", StringComparison.OrdinalIgnoreCase);
                AddFinding(result, PackageSecuritySeverity.High, "file.high-risk-type", "File type",
                    isNestedPackage
                        ? "label.package_import_security.file_nested_package_title"
                        : "label.package_import_security.file_high_risk_title",
                    isNestedPackage
                        ? "label.package_import_security.file_nested_package_desc"
                        : "label.package_import_security.file_high_risk_desc",
                    path);
            }
        }

        private static bool IsUnsafePath(string path)
        {
            if (path.StartsWith("/", StringComparison.Ordinal) || path.StartsWith("\\", StringComparison.Ordinal))
                return true;
            if (path.Length >= 2 && char.IsLetter(path[0]) && path[1] == ':') return true;
            var parts = path.Split('/');
            foreach (var part in parts)
                if (part == "..") return true;
            return false;
        }

        private static void ScanText(string path, string extension, byte[] asset,
            IReadOnlyList<PackageSecurityRule> rules, PackageSecurityScanResult result,
            CancellationToken cancellationToken)
        {
            var text = DecodeText(asset);
            if (extension == ".cs" || extension == ".csx")
                text = StripCSharpComments(text);

            var lines = text.Split('\n');
            var hitsByRule = new Dictionary<string, int>(StringComparer.Ordinal);
            for (var i = 0; i < lines.Length; i++)
            {
                if ((i & 63) == 0 && cancellationToken.IsCancellationRequested)
                    throw new OperationCanceledException();
                var line = lines[i].TrimEnd('\r');
                if (line.Length == 0) continue;

                foreach (var rule in rules)
                {
                    if (!rule.AppliesTo(extension)) continue;
                    hitsByRule.TryGetValue(rule.Id, out var count);
                    if (count >= MaxFindingsPerRulePerFile) continue;

                    Match match;
                    try { match = rule.Regex.Match(line); }
                    catch (RegexMatchTimeoutException) { continue; }
                    if (!match.Success) continue;

                    hitsByRule[rule.Id] = count + 1;
                    var evidence = RedactEvidence(line.Trim());
                    result.Findings.Add(new PackageSecurityFinding(
                        rule.Severity, rule.Id, rule.Category, rule.Title, rule.Description,
                        path, i + 1, evidence));
                }
            }
        }

        private static void InspectBinaryHeader(string path, string extension, byte[] asset,
            PackageSecurityScanResult result)
        {
            var startsWithMz = asset.Length >= 2 && asset[0] == 0x4D && asset[1] == 0x5A;
            if (extension == ".dll" || extension == ".exe" || extension == ".scr" || extension == ".com")
            {
                if (!startsWithMz)
                {
                    AddFinding(result, PackageSecuritySeverity.High, "file.invalid-pe", "Binary",
                        "label.package_import_security.file_invalid_pe_title",
                        "label.package_import_security.file_invalid_pe_desc", path);
                }
                return;
            }

            if (extension == ".so")
            {
                var elf = asset.Length >= 4 && asset[0] == 0x7F && asset[1] == (byte)'E' &&
                          asset[2] == (byte)'L' && asset[3] == (byte)'F';
                if (!elf)
                    AddFinding(result, PackageSecuritySeverity.Warning, "file.invalid-elf", "Binary",
                        "label.package_import_security.file_invalid_elf_title",
                        "label.package_import_security.file_invalid_elf_desc", path);
                return;
            }

            if (extension == ".dylib")
            {
                var machO = asset.Length >= 4 &&
                            ((asset[0] == 0xFE && asset[1] == 0xED && asset[2] == 0xFA && asset[3] == 0xCE) ||
                             (asset[0] == 0xCF && asset[1] == 0xFA && asset[2] == 0xED && asset[3] == 0xFE) ||
                             (asset[0] == 0xCA && asset[1] == 0xFE && asset[2] == 0xBA && asset[3] == 0xBE));
                if (!machO)
                    AddFinding(result, PackageSecuritySeverity.Warning, "file.invalid-macho", "Binary",
                        "label.package_import_security.file_invalid_macho_title",
                        "label.package_import_security.file_invalid_macho_desc", path);
                return;
            }

            if (extension == ".msi" && !startsWithMz)
            {
                var ole = asset.Length >= 8 && asset[0] == 0xD0 && asset[1] == 0xCF &&
                          asset[2] == 0x11 && asset[3] == 0xE0;
                if (!ole)
                    AddFinding(result, PackageSecuritySeverity.Warning, "file.invalid-msi", "Binary",
                        "label.package_import_security.file_invalid_msi_title",
                        "label.package_import_security.file_invalid_msi_desc", path);
            }
        }

        private static void ScanBinaryStrings(string path, string extension, byte[] asset,
            IReadOnlyList<PackageSecurityRule> rules, PackageSecurityScanResult result,
            CancellationToken cancellationToken)
        {
            var strings = ExtractStrings(asset);
            foreach (var rule in rules)
            {
                if (cancellationToken.IsCancellationRequested) throw new OperationCanceledException();
                if (!rule.AppliesTo(extension)) continue;
                Match match;
                try { match = rule.Regex.Match(strings); }
                catch (RegexMatchTimeoutException) { continue; }
                if (!match.Success) continue;
                result.Findings.Add(new PackageSecurityFinding(
                    rule.Severity, rule.Id, rule.Category, rule.Title, rule.Description,
                    path, 0, RedactEvidence(match.Value)));
            }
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
