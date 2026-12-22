using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;

namespace io.github.ykysnk.ykyToolkit.Editor
{
    /// <summary>
    ///     Enumerates <c>Assets/**/*.cs</c> and <c>Packages/**/*.cs</c> (embedded packages plus registry packages from
    ///     <c>Library/PackageCache</c>, mapped to their Unity virtual <c>Packages/&lt;name&gt;/...</c> paths). Files are
    ///     read defensively and described by <see cref="ScriptBrowserAnalyzer" />. The scan is pure managed code that can
    ///     run off the main thread; progress is exposed through volatile fields and cancellation through a token.
    /// </summary>
    internal sealed class ScriptBrowserScanner
    {
        private const int MaxSourceBytes = 2 * 1024 * 1024;
        private const int MaxLoggedFailures = 10;

        private static readonly Regex AsmdefNameRegex = new(
            @"""name""[ \t]*:[ \t]*""([^""]+)""",
            RegexOptions.CultureInvariant);

        private readonly Dictionary<string, string> _asmdefs = new(StringComparer.OrdinalIgnoreCase);
        private readonly HashSet<string> _embeddedPackages = new(StringComparer.OrdinalIgnoreCase);

        private ScriptBrowserScanResult _result = new();
        private bool _cancelled;
        private int _loggedFailures;
        private int _totalReadFailures;
        private Action<int, int, int, string>? _progressCallback;
        private readonly Stopwatch _progressClock = new();
        private long _lastProgressReportMs;

        /// <summary>0 while collecting files, 1 while analyzing them.</summary>
        internal volatile int ProgressStage;

        /// <summary>Number of analyzed files (or the 1-based index of the file currently being analyzed).</summary>
        internal volatile int ProgressCurrent;

        /// <summary>Total number of collected files.</summary>
        internal volatile int ProgressTotal;

        /// <summary>Asset path of the file currently being analyzed.</summary>
        internal volatile string ProgressPath = string.Empty;

        /// <summary>Non-fatal read failures collected on the scan thread; log them after the task completes.</summary>
        internal List<string> Warnings { get; } = new();

        /// <summary>Fatal scan errors collected on the scan thread; log them after the task completes.</summary>
        internal List<string> Errors { get; } = new();

        /// <summary>Scans every <c>.cs</c> file under Assets and Packages and returns entries and folder trees.</summary>
        internal ScriptBrowserScanResult Scan(string projectRoot, CancellationToken cancellationToken = default,
            Action<int, int, int, string>? progress = null)
        {
            var result = new ScriptBrowserScanResult();
            _result = result;
            _cancelled = cancellationToken.IsCancellationRequested;
            _loggedFailures = 0;
            _totalReadFailures = 0;
            _progressCallback = progress;
            _progressClock.Restart();
            _lastProgressReportMs = long.MinValue / 2;
            _asmdefs.Clear();
            _embeddedPackages.Clear();
            Warnings.Clear();
            Errors.Clear();
            ProgressStage = 0;
            ProgressCurrent = 0;
            ProgressTotal = 0;
            ProgressPath = string.Empty;
            ReportProgress(0, 0, 0, string.Empty, true);

            try
            {
                var assetsRoot = Path.GetFullPath(Path.Combine(projectRoot, "Assets"));
                var files = _cancelled
                    ? new List<SourceFile>()
                    : CollectSourceFiles(assetsRoot, projectRoot, cancellationToken);

                if (!_cancelled)
                {
                    var total = files.Count;
                    ProgressStage = 1;
                    ProgressTotal = total;
                    var breath = Stopwatch.StartNew();
                    for (var i = 0; i < total; i++)
                    {
                        if (cancellationToken.IsCancellationRequested)
                        {
                            _cancelled = true;
                            break;
                        }

                        var file = files[i];
                        ProgressCurrent = i + 1;
                        ProgressPath = file.AssetPath;
                        ReportProgress(1, i + 1, total, file.AssetPath);
                        result.Entries.Add(AnalyzeFile(file));
                        if (breath.ElapsedMilliseconds >= 12)
                        {
                            // Yield the CPU regularly so the editor's main thread stays responsive during large scans.
                            Thread.Sleep(0);
                            breath.Restart();
                        }
                    }

                    if (!_cancelled)
                    {
                        ProgressCurrent = total;
                        ProgressStage = 1;
                    }
                }

                result.Cancelled = _cancelled;
            }
            catch (Exception e)
            {
                Errors.Add($"Script scan failed: {e}");
                result.Cancelled = true;
                result.Failed = true;
            }

            if (_totalReadFailures > _loggedFailures)
                Warnings.Add(
                    $"{_totalReadFailures - _loggedFailures} more script file(s) could not be read; only the first {MaxLoggedFailures} failure(s) were logged.");

            result.Entries.Sort(CompareEntries);

            var assetsScripts = 0;
            var packagesScripts = 0;
            var assetsLines = 0;
            var packagesLines = 0;
            foreach (var entry in result.Entries)
            {
                if (entry.Source == ScriptBrowserSource.Assets)
                {
                    assetsScripts++;
                    assetsLines += entry.LineCount;
                }
                else
                {
                    packagesScripts++;
                    packagesLines += entry.LineCount;
                }
            }

            result.AssetsScriptCount = assetsScripts;
            result.PackagesScriptCount = packagesScripts;
            result.AssetsTotalLines = assetsLines;
            result.PackagesTotalLines = packagesLines;
            result.TotalLines = assetsLines + packagesLines;
            result.FolderRows = BuildFolderRows(result.Entries, out var assetsFolders, out var packagesFolders);
            result.AssetsFolderCount = assetsFolders;
            result.PackagesFolderCount = packagesFolders;
            result.FolderCount = assetsFolders + packagesFolders;
            return result;
        }

        private List<SourceFile> CollectSourceFiles(string assetsRoot, string projectRoot,
            CancellationToken cancellationToken)
        {
            var files = new List<SourceFile>();

            if (Directory.Exists(assetsRoot))
                CollectTree(assetsRoot, "Assets", ScriptBrowserSource.Assets, files, cancellationToken);

            var packagesRoot = string.IsNullOrEmpty(projectRoot) ? string.Empty : Path.Combine(projectRoot, "Packages");
            if (!cancellationToken.IsCancellationRequested && !string.IsNullOrEmpty(packagesRoot) &&
                Directory.Exists(packagesRoot))
            {
                try
                {
                    foreach (var directory in Directory.EnumerateDirectories(packagesRoot))
                    {
                        var name = Path.GetFileName(directory);
                        if (!string.IsNullOrEmpty(name)) _embeddedPackages.Add(name);
                    }
                }
                catch (Exception e)
                {
                    RecordFailure(packagesRoot, e);
                }

                CollectTree(packagesRoot, "Packages", ScriptBrowserSource.Packages, files, cancellationToken);
            }

            var cacheRoot = string.IsNullOrEmpty(projectRoot)
                ? string.Empty
                : Path.Combine(projectRoot, "Library", "PackageCache");
            if (!cancellationToken.IsCancellationRequested && !string.IsNullOrEmpty(cacheRoot) &&
                Directory.Exists(cacheRoot))
            {
                List<string>? packageDirectories = null;
                try
                {
                    packageDirectories = new List<string>(Directory.EnumerateDirectories(cacheRoot));
                }
                catch (Exception e)
                {
                    RecordFailure(cacheRoot, e);
                }

                if (packageDirectories != null)
                {
                    packageDirectories.Sort(StringComparer.OrdinalIgnoreCase);
                    var seenCachePackages = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                    foreach (var directory in packageDirectories)
                    {
                        if (cancellationToken.IsCancellationRequested)
                        {
                            _cancelled = true;
                            break;
                        }

                        var directoryName = Path.GetFileName(directory);
                        if (string.IsNullOrEmpty(directoryName)) continue;
                        var at = directoryName.IndexOf('@');
                        var packageName = at > 0 ? directoryName.Substring(0, at) : directoryName;
                        if (packageName.Length == 0 || _embeddedPackages.Contains(packageName)) continue;
                        if (!seenCachePackages.Add(packageName)) continue;
                        CollectTree(directory, "Packages/" + packageName, ScriptBrowserSource.Packages, files,
                            cancellationToken);
                    }
                }
            }

            return files;
        }

        private void CollectTree(string diskRoot, string virtualRoot, ScriptBrowserSource source,
            List<SourceFile> files, CancellationToken cancellationToken)
        {
            var stack = new Stack<VirtualDirectory>();
            stack.Push(new VirtualDirectory(diskRoot, virtualRoot));
            var breath = Stopwatch.StartNew();

            while (stack.Count > 0)
            {
                if (cancellationToken.IsCancellationRequested)
                {
                    _cancelled = true;
                    break;
                }

                if (breath.ElapsedMilliseconds >= 12)
                {
                    Thread.Sleep(0);
                    breath.Restart();
                }

                var current = stack.Pop();
                ReportProgress(0, files.Count, 0, current.VirtualPath);
                List<string>? childFiles = null;
                try
                {
                    childFiles = new List<string>(Directory.EnumerateFiles(current.DiskPath));
                }
                catch (Exception e)
                {
                    RecordFailure(current.DiskPath, e);
                }

                if (childFiles != null)
                {
                    foreach (var file in childFiles)
                    {
                        if (cancellationToken.IsCancellationRequested)
                        {
                            _cancelled = true;
                            break;
                        }

                        var extension = Path.GetExtension(file);
                        var fileName = Path.GetFileName(file);
                        if (extension.Equals(".cs", StringComparison.OrdinalIgnoreCase))
                        {
                            var assetPath = current.VirtualPath + "/" + fileName;
                            files.Add(new SourceFile(file, assetPath, current.VirtualPath, fileName, source));
                        }
                        else if (extension.Equals(".asmdef", StringComparison.OrdinalIgnoreCase))
                        {
                            var asmdefName = ReadAsmdefName(file) ?? Path.GetFileNameWithoutExtension(file);
                            if (!string.IsNullOrEmpty(asmdefName))
                                _asmdefs[current.VirtualPath] = asmdefName;
                        }
                    }
                }

                List<string>? subDirectories = null;
                try
                {
                    subDirectories = new List<string>(Directory.EnumerateDirectories(current.DiskPath));
                }
                catch (Exception e)
                {
                    RecordFailure(current.DiskPath, e);
                }

                if (subDirectories != null)
                {
                    subDirectories.Sort(StringComparer.OrdinalIgnoreCase);
                    for (var i = subDirectories.Count - 1; i >= 0; i--)
                    {
                        var subDirectory = subDirectories[i];
                        var subName = Path.GetFileName(subDirectory);
                        if (string.IsNullOrEmpty(subName)) continue;
                        stack.Push(new VirtualDirectory(subDirectory, current.VirtualPath + "/" + subName));
                    }
                }
            }
        }

        private ScriptBrowserEntry AnalyzeFile(SourceFile file)
        {
            var entry = new ScriptBrowserEntry
            {
                Source = file.Source,
                FileName = file.FileName,
                AssetPath = file.AssetPath,
                FolderPath = file.FolderPath,
                FullPath = file.FullPath,
                AssemblyName = FindAsmdef(file.FolderPath)
            };

            try
            {
                var fileInfo = new FileInfo(file.FullPath);
                if (fileInfo.Length > MaxSourceBytes)
                {
                    MarkSkipped(entry, "Skipped: file is larger than 2 MB.");
                    _result.SkippedCount++;
                    return entry;
                }

                var bytes = File.ReadAllBytes(file.FullPath);
                if (!TryDecodeScript(bytes, out var text))
                {
                    MarkSkipped(entry, "Skipped: file looks like binary data.");
                    _result.SkippedCount++;
                    return entry;
                }

                try
                {
                    ScriptBrowserAnalyzer.Analyze(entry, text);
                }
                catch (Exception e)
                {
                    RecordFailure(file.AssetPath, e);
                    MarkSkipped(entry, "Skipped: the script source could not be analyzed.");
                    _result.SkippedCount++;
                }
            }
            catch (Exception e)
            {
                RecordFailure(file.AssetPath, e);
                MarkSkipped(entry, "Skipped: file could not be read.");
                _result.SkippedCount++;
            }

            return entry;
        }

        private static void MarkSkipped(ScriptBrowserEntry entry, string summary)
        {
            entry.IsSkipped = true;
            entry.Kind = "Unknown";
            entry.KindBadge = "Unknown";
            entry.Summary = summary;
            entry.ShortSummary = summary;
            entry.DocSummary = string.Empty;
            entry.RawSource = null;
            entry.SearchMatchLine = null;
            entry.SearchMatchLineNumber = 0;
            entry.SearchHaystack = (entry.Source + "\n" + entry.FileName + "\n" + entry.AssetPath + "\n" +
                                    entry.FolderPath + "\n" + entry.AssemblyName + "\n" + summary).ToLowerInvariant();
        }

        private string FindAsmdef(string folderPath)
        {
            var folder = folderPath;
            while (!string.IsNullOrEmpty(folder))
            {
                if (_asmdefs.TryGetValue(folder, out var name)) return name;
                if (folder.Equals("Assets", StringComparison.OrdinalIgnoreCase) ||
                    folder.Equals("Packages", StringComparison.OrdinalIgnoreCase)) break;
                var slash = folder.LastIndexOf('/');
                if (slash <= 0) break;
                folder = folder.Substring(0, slash);
            }

            return string.Empty;
        }

        private static string? ReadAsmdefName(string fullPath)
        {
            try
            {
                var text = File.ReadAllText(fullPath);
                var match = AsmdefNameRegex.Match(text);
                return match.Success && match.Groups[1].Value.Length > 0 ? match.Groups[1].Value : null;
            }
            catch (Exception)
            {
                return null;
            }
        }

        private static bool TryDecodeScript(byte[] bytes, out string text)
        {
            text = string.Empty;
            if (bytes.Length == 0) return true;

            if (bytes.Length >= 4 && bytes[0] == 0xFF && bytes[1] == 0xFE && bytes[2] == 0x00 && bytes[3] == 0x00)
            {
                text = Encoding.UTF32.GetString(bytes, 4, bytes.Length - 4);
                return true;
            }

            if (bytes.Length >= 4 && bytes[0] == 0x00 && bytes[1] == 0x00 && bytes[2] == 0xFE && bytes[3] == 0xFF)
            {
                text = new UTF32Encoding(true, false, false).GetString(bytes, 4, bytes.Length - 4);
                return true;
            }

            if (bytes.Length >= 2 && bytes[0] == 0xFF && bytes[1] == 0xFE)
            {
                text = Encoding.Unicode.GetString(bytes, 2, bytes.Length - 2);
                return true;
            }

            if (bytes.Length >= 2 && bytes[0] == 0xFE && bytes[1] == 0xFF)
            {
                text = Encoding.BigEndianUnicode.GetString(bytes, 2, bytes.Length - 2);
                return true;
            }

            var start = bytes.Length >= 3 && bytes[0] == 0xEF && bytes[1] == 0xBB && bytes[2] == 0xBF ? 3 : 0;
            var checkLength = Math.Min(bytes.Length - start, 8192);
            for (var i = 0; i < checkLength; i++)
                if (bytes[start + i] == 0)
                    return false;

            try
            {
                text = new UTF8Encoding(false, true).GetString(bytes, start, bytes.Length - start);
            }
            catch (DecoderFallbackException)
            {
                string? decoded = null;
                try
                {
                    decoded = Encoding.GetEncoding(932).GetString(bytes, start, bytes.Length - start);
                }
                catch (Exception)
                {
                    // Shift-JIS code page can be unavailable on some runtimes; fall back to lossy UTF-8 below.
                }

                text = decoded ?? Encoding.UTF8.GetString(bytes, start, bytes.Length - start);
            }

            return true;
        }

        private static List<ScriptBrowserFolderNode> BuildFolderRows(List<ScriptBrowserEntry> entries,
            out int assetsFolderCount, out int packagesFolderCount)
        {
            var nodes = new Dictionary<string, ScriptBrowserFolderNode>(StringComparer.OrdinalIgnoreCase);
            var assetsRoot = GetOrCreateFolder(nodes, ScriptBrowserSource.Assets, "Assets");
            var packagesRoot = GetOrCreateFolder(nodes, ScriptBrowserSource.Packages, "Packages");

            foreach (var entry in entries)
            {
                var rootPath = entry.Source == ScriptBrowserSource.Assets ? "Assets" : "Packages";
                var folder = string.IsNullOrEmpty(entry.FolderPath) ? rootPath : entry.FolderPath;
                if (!folder.Equals(rootPath, StringComparison.OrdinalIgnoreCase) &&
                    !folder.StartsWith(rootPath + "/", StringComparison.OrdinalIgnoreCase)) folder = rootPath;

                while (!string.IsNullOrEmpty(folder))
                {
                    var node = GetOrCreateFolder(nodes, entry.Source, folder);
                    node.ScriptCount++;
                    node.TotalLines += entry.LineCount;
                    if (folder.Equals(rootPath, StringComparison.OrdinalIgnoreCase)) break;

                    var slash = folder.LastIndexOf('/');
                    if (slash <= 0) break;
                    var parent = folder.Substring(0, slash);
                    if (!parent.Equals(rootPath, StringComparison.OrdinalIgnoreCase) &&
                        !parent.StartsWith(rootPath + "/", StringComparison.OrdinalIgnoreCase)) parent = rootPath;
                    folder = parent;
                }
            }

            foreach (var node in nodes.Values)
            {
                if (node.IsRoot) continue;
                var rootPath = node.Source == ScriptBrowserSource.Assets ? "Assets" : "Packages";
                var root = node.Source == ScriptBrowserSource.Assets ? assetsRoot : packagesRoot;
                var slash = node.FolderPath.LastIndexOf('/');
                var parentPath = slash > 0 ? node.FolderPath.Substring(0, slash) : rootPath;
                if (nodes.TryGetValue(parentPath, out var parent) && parent.Source == node.Source &&
                    !ReferenceEquals(parent, node))
                    parent.Children.Add(node);
                else
                    root.Children.Add(node);
            }

            SortChildren(assetsRoot);
            SortChildren(packagesRoot);

            var rows = new List<ScriptBrowserFolderNode>(nodes.Count);
            FlattenFolders(assetsRoot, rows);
            FlattenFolders(packagesRoot, rows);
            var assetsFolders = 0;
            var packagesFolders = 0;
            foreach (var node in rows)
            {
                if (node.IsRoot) continue;
                if (node.Source == ScriptBrowserSource.Assets) assetsFolders++;
                else packagesFolders++;
            }

            assetsFolderCount = assetsFolders;
            packagesFolderCount = packagesFolders;
            return rows;
        }

        private static ScriptBrowserFolderNode GetOrCreateFolder(Dictionary<string, ScriptBrowserFolderNode> nodes,
            ScriptBrowserSource source, string folderPath)
        {
            if (nodes.TryGetValue(folderPath, out var existing)) return existing;

            var displayName = folderPath;
            var depth = 0;
            for (var i = 0; i < folderPath.Length; i++)
            {
                if (folderPath[i] != '/') continue;
                depth++;
            }

            var lastSlash = folderPath.LastIndexOf('/');
            if (lastSlash >= 0 && lastSlash + 1 < folderPath.Length)
                displayName = folderPath.Substring(lastSlash + 1);

            var node = new ScriptBrowserFolderNode(source, folderPath, displayName, depth);
            nodes[folderPath] = node;
            return node;
        }

        private static void SortChildren(ScriptBrowserFolderNode node)
        {
            node.Children.Sort((a, b) =>
            {
                var compare = string.Compare(a.DisplayName, b.DisplayName, StringComparison.OrdinalIgnoreCase);
                return compare != 0
                    ? compare
                    : string.Compare(a.FolderPath, b.FolderPath, StringComparison.Ordinal);
            });
            foreach (var child in node.Children) SortChildren(child);
        }

        private static void FlattenFolders(ScriptBrowserFolderNode node, List<ScriptBrowserFolderNode> rows)
        {
            rows.Add(node);
            foreach (var child in node.Children) FlattenFolders(child, rows);
        }

        private static int CompareEntries(ScriptBrowserEntry a, ScriptBrowserEntry b)
        {
            var compare = string.Compare(a.AssetPath, b.AssetPath, StringComparison.OrdinalIgnoreCase);
            return compare != 0 ? compare : string.Compare(a.AssetPath, b.AssetPath, StringComparison.Ordinal);
        }

        private void ReportProgress(int stage, int current, int total, string path, bool force = false)
        {
            var callback = _progressCallback;
            if (callback == null) return;
            var now = _progressClock.ElapsedMilliseconds;
            if (!force && now - _lastProgressReportMs < 50) return;
            _lastProgressReportMs = now;
            try
            {
                callback(stage, current, total, path ?? string.Empty);
            }
            catch (Exception)
            {
                // Progress reporting is best-effort and must never abort a scan.
            }
        }

        private void RecordFailure(string path, Exception exception)
        {
            _totalReadFailures++;
            if (_loggedFailures >= MaxLoggedFailures) return;
            _loggedFailures++;
            Warnings.Add($"Could not read '{path}': {exception.Message}");
        }

        private sealed class SourceFile
        {
            internal SourceFile(string fullPath, string assetPath, string folderPath, string fileName,
                ScriptBrowserSource source)
            {
                FullPath = fullPath;
                AssetPath = assetPath;
                FolderPath = folderPath;
                FileName = fileName;
                Source = source;
            }

            internal string FullPath { get; }
            internal string AssetPath { get; }
            internal string FolderPath { get; }
            internal string FileName { get; }
            internal ScriptBrowserSource Source { get; }
        }

        private sealed class VirtualDirectory
        {
            internal VirtualDirectory(string diskPath, string virtualPath)
            {
                DiskPath = diskPath;
                VirtualPath = virtualPath;
            }

            internal string DiskPath { get; }
            internal string VirtualPath { get; }
        }
    }
}
