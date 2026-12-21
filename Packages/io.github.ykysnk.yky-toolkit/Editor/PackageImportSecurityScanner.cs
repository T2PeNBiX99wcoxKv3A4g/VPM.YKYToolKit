#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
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

        private sealed class ArchiveEntry
        {
            internal string Guid = string.Empty;
            internal string Path = string.Empty;
            internal byte[]? Asset;
            internal bool TooLarge;
        }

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
                var entries = ReadArchive(packagePath, result, cancellationToken);
                if (entries != null)
                {
                    result.ContentRead = true;
                    foreach (var entry in entries)
                    {
                        if (cancellationToken.IsCancellationRequested)
                        {
                            result.Cancelled = true;
                            return result;
                        }

                        ScanEntry(entry.Path, entry.Asset, entry.TooLarge, textRules, binaryRules, result,
                            cancellationToken);
                    }

                    // Include any item paths Unity extracted but whose archive entry was not matched, so file-type rules
                    // still run for them.
                    var seen = new HashSet<string>(entries.Select(x => NormalizePath(x.Path)),
                        StringComparer.OrdinalIgnoreCase);
                    foreach (var itemPath in itemPaths)
                    {
                        var normalized = NormalizePath(itemPath);
                        if (normalized.Length == 0 || seen.Contains(normalized)) continue;
                        ScanEntry(normalized, null, false, textRules, binaryRules, result, cancellationToken);
                    }
                }
                else
                {
                    result.Error = string.IsNullOrEmpty(packagePath)
                        ? "No package archive path was provided."
                        : "The package archive could not be read for content scanning.";
                    result.Findings.Add(new PackageSecurityFinding(
                        PackageSecuritySeverity.Warning,
                        "scan.archive-unavailable",
                        "Scanner",
                        "Package contents could not be read",
                        result.Error,
                        packagePath ?? string.Empty));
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
                result.Error = $"Security scan failed: {exception.Message}";
                result.Findings.Add(new PackageSecurityFinding(
                    PackageSecuritySeverity.Warning,
                    "scan.failed",
                    "Scanner",
                    "Security scan failed",
                    exception.Message,
                    packagePath ?? string.Empty));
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
                    "Unsafe path inside package",
                    "The package entry points outside the project or contains a traversal segment.",
                    path));
                return;
            }

            var extension = Path.GetExtension(path).ToLowerInvariant();
            ApplyFileTypeRules(path, extension, result);

            if (PackageSecurityRules.IsTextScript(extension))
            {
                result.ScannedTextCount++;
                if (tooLarge)
                {
                    AddFinding(result, PackageSecuritySeverity.High, "scan.file-too-large", "Scanner",
                        "Script is too large to scan", "The script exceeds the scanner size limit and was not inspected.",
                        path);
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
                        "Binary is too large to scan", "The binary exceeds the scanner size limit and was not inspected.",
                        path);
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
                    "DLL file included",
                    "DLL files run native or managed code and cannot be verified as safe without inspection. Inspect the file before importing.",
                    path);
                return;
            }

            if (PackageSecurityRules.IsCriticalExtension(extension))
            {
                AddFinding(result, PackageSecuritySeverity.Critical, "file.executable-import", "File type",
                    "Executable file included",
                    "The package contains an executable or installer file.",
                    path);
                return;
            }

            if (PackageSecurityRules.IsHighRiskExtension(extension))
            {
                var isNestedPackage = string.Equals(extension, ".unitypackage", StringComparison.OrdinalIgnoreCase);
                AddFinding(result, PackageSecuritySeverity.High, "file.high-risk-type", "File type",
                    isNestedPackage ? "Nested package included" : "Script or link file included",
                    isNestedPackage
                        ? "Nested packages can hide additional files from this scan."
                        : "The package contains a script, shortcut or archive type commonly used to run code or deliver files.",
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
                        "Invalid executable header",
                        "The file is labelled as a Windows DLL/executable but does not start with a valid MZ header.",
                        path);
                }
                return;
            }

            if (extension == ".so")
            {
                var elf = asset.Length >= 4 && asset[0] == 0x7F && asset[1] == (byte)'E' &&
                          asset[2] == (byte)'L' && asset[3] == (byte)'F';
                if (!elf)
                    AddFinding(result, PackageSecuritySeverity.Warning, "file.invalid-elf", "Binary",
                        "Unexpected shared library header",
                        "The .so file does not start with an ELF header.", path);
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
                        "Unexpected dynamic library header",
                        "The .dylib file does not start with a Mach-O header.", path);
                return;
            }

            if (extension == ".msi" && !startsWithMz)
            {
                var ole = asset.Length >= 8 && asset[0] == 0xD0 && asset[1] == 0xCF &&
                          asset[2] == 0x11 && asset[3] == 0xE0;
                if (!ole)
                    AddFinding(result, PackageSecuritySeverity.Warning, "file.invalid-msi", "Binary",
                        "Unexpected installer header",
                        "The .msi file does not start with an OLE or PE header.", path);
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

        // ---------- .unitypackage archive reader ----------

        private static List<ArchiveEntry>? ReadArchive(string? packagePath, PackageSecurityScanResult result,
            CancellationToken cancellationToken)
        {
            if (string.IsNullOrEmpty(packagePath) || !File.Exists(packagePath)) return null;
            try
            {
                using var file = File.OpenRead(packagePath);
                using var gzip = new GZipStream(file, CompressionMode.Decompress);
                var entries = new List<ArchiveEntry>();
                var header = new byte[512];
                var current = new ArchiveEntry();

                void Flush()
                {
                    if (current.Path.Length == 0)
                    {
                        current = new ArchiveEntry();
                        return;
                    }

                    entries.Add(current);
                    current = new ArchiveEntry();
                }

                while (true)
                {
                    if (cancellationToken.IsCancellationRequested) throw new OperationCanceledException();
                    if (!ReadExactly(gzip, header, 0, 512)) break;
                    if (IsZeroBlock(header)) break;

                    var name = ReadTarString(header, 0, 100);
                    var prefix = ReadTarString(header, 345, 155);
                    if (prefix.Length > 0) name = prefix + "/" + name;
                    var size = ParseTarSize(header, 124, 12);
                    var type = (char)header[156];
                    var normalizedName = name.Replace('\\', '/');
                    while (normalizedName.StartsWith("./", StringComparison.Ordinal))
                        normalizedName = normalizedName.Substring(2);

                    var slash = normalizedName.IndexOf('/');
                    var guid = slash > 0 ? normalizedName.Substring(0, slash) : string.Empty;
                    var member = slash > 0 ? normalizedName.Substring(slash + 1) : normalizedName;

                    if (!string.Equals(guid, current.Guid, StringComparison.Ordinal) && current.Guid.Length > 0)
                    {
                        Flush();
                    }
                    if (guid.Length > 0 && current.Guid.Length == 0) current.Guid = guid;

                    if (type == '5' || size <= 0)
                        continue;

                    if (member == "pathname")
                    {
                        var pathBytes = new byte[size];
                        if (!ReadExactly(gzip, pathBytes, 0, pathBytes.Length))
                            throw new EndOfStreamException();
                        SkipPadding(gzip, size);
                        current.Path = NormalizePath(Encoding.UTF8.GetString(pathBytes));
                        continue;
                    }

                    if (member == "asset")
                    {
                        if (size > MaxBinaryBytes)
                        {
                            current.TooLarge = true;
                            SkipBytes(gzip, size);
                        }
                        else
                        {
                            var data = new byte[size];
                            if (!ReadExactly(gzip, data, 0, data.Length)) throw new EndOfStreamException();
                            current.Asset = data;
                        }
                        SkipPadding(gzip, size);
                        continue;
                    }

                    SkipBytes(gzip, size);
                    SkipPadding(gzip, size);
                }

                Flush();
                if (entries.Count == 0)
                    result.Error = "No package entries were found in the archive.";
                return entries;
            }
            catch (Exception exception)
            {
                result.Error = exception.Message;
                return null;
            }
        }

        private static bool ReadExactly(Stream stream, byte[] buffer, int offset, int count)
        {
            var read = 0;
            while (read < count)
            {
                var n = stream.Read(buffer, offset + read, count - read);
                if (n <= 0)
                {
                    if (read == 0) return false;
                    throw new EndOfStreamException();
                }
                read += n;
            }

            return true;
        }

        private static void SkipBytes(Stream stream, long count)
        {
            var buffer = new byte[8192];
            var remaining = count;
            while (remaining > 0)
            {
                var want = (int)Math.Min(buffer.Length, remaining);
                var n = stream.Read(buffer, 0, want);
                if (n <= 0) throw new EndOfStreamException();
                remaining -= n;
            }
        }

        private static void SkipPadding(Stream stream, long size)
        {
            var padding = (int)((512 - size % 512) % 512);
            if (padding > 0) SkipBytes(stream, padding);
        }

        private static bool IsZeroBlock(byte[] header)
        {
            for (var i = 0; i < header.Length; i++)
                if (header[i] != 0) return false;
            return true;
        }

        private static string ReadTarString(byte[] block, int offset, int length)
        {
            var end = offset;
            var max = offset + length;
            while (end < max && block[end] != 0) end++;
            return Encoding.UTF8.GetString(block, offset, end - offset).Trim();
        }

        private static long ParseTarSize(byte[] block, int offset, int length)
        {
            var value = 0L;
            var started = false;
            for (var i = offset; i < offset + length; i++)
            {
                var b = block[i];
                if (b == 0 || b == (byte)' ') continue;
                if (b < (byte)'0' || b > (byte)'7') break;
                started = true;
                value = (value << 3) + (b - (byte)'0');
            }

            return started ? value : 0;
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
