#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using Cysharp.Threading.Tasks;
using UnityEditor;
using UnityEngine;

namespace io.github.ykysnk.ykyToolkit.Editor
{
    internal enum PackageSecuritySeverity
    {
        Info = 0,
        Warning = 1,
        High = 2,
        Critical = 3
    }

    internal enum PackageSecurityRuleOrigin
    {
        Builtin = 0,
        Network = 1,
        Local = 2,
        Legacy = 3
    }

    internal sealed class PackageProjectRuleStatus
    {
        internal string FileName = string.Empty;
        internal string RuleId = string.Empty;
        internal string Category = string.Empty;
        internal string Title = string.Empty;
        internal string SourceUrl = string.Empty;
        internal PackageSecuritySeverity Severity;
        internal PackageSecurityRuleOrigin Origin;
        internal string Error = string.Empty;
    }

    internal sealed class PackageRuleContentCondition
    {
        internal string Type = "regex"; // regex | hex
        internal string Scope = "text"; // text | strings (hex uses bytes)
        internal string Pattern = string.Empty;
        internal Regex? Regex;
        internal string Hex = string.Empty;
        internal byte[] Bytes = Array.Empty<byte>();
        internal int Offset;
        internal bool Anywhere;
        internal bool Negate;
        internal bool StripComments;
        internal bool WholeText;

        internal bool IsHex => string.Equals(Type, "hex", StringComparison.OrdinalIgnoreCase);
    }

    internal sealed class PackageRuleMatch
    {
        internal string[] Extensions = Array.Empty<string>();
        internal string[] NotExtensions = Array.Empty<string>();
        internal Regex? PathRegex;
        internal Regex? FileNameRegex;
        internal long MinBytes;
        internal long MaxBytes;
        internal readonly List<PackageRuleContentCondition> Conditions = new();

        internal bool HasContentConditions => Conditions.Count > 0;

        internal bool MatchesMetadata(string path, string fileName, string extension, int? assetLength)
        {
            if (Extensions.Length > 0 && !ContainsExtension(Extensions, extension)) return false;
            if (NotExtensions.Length > 0 && ContainsExtension(NotExtensions, extension)) return false;
            if (PathRegex != null)
            {
                try
                {
                    if (!PathRegex.IsMatch(path)) return false;
                }
                catch (RegexMatchTimeoutException)
                {
                    return false;
                }
            }
            if (FileNameRegex != null)
            {
                try
                {
                    if (!FileNameRegex.IsMatch(fileName)) return false;
                }
                catch (RegexMatchTimeoutException)
                {
                    return false;
                }
            }
            if (assetLength.HasValue)
            {
                var length = assetLength.Value;
                if (MinBytes > 0 && length < MinBytes) return false;
                if (MaxBytes > 0 && length > MaxBytes) return false;
            }
            return true;
        }

        private static bool ContainsExtension(string[] extensions, string extension)
        {
            if (extensions.Length == 0) return true;
            if (string.IsNullOrEmpty(extension)) return extensions.Contains("*");
            foreach (var item in extensions)
                if (item == "*" || string.Equals(item, extension, StringComparison.OrdinalIgnoreCase))
                    return true;
            return false;
        }
    }

    internal sealed class PackageSecurityRule
    {
        internal string Id = string.Empty;
        internal string Category = "Custom";
        internal string Title = string.Empty;
        internal string Description = string.Empty;
        internal string SourcePath = string.Empty;
        internal string SourceUrl = string.Empty;
        internal PackageSecuritySeverity Severity = PackageSecuritySeverity.Warning;
        internal PackageSecurityRuleOrigin Origin = PackageSecurityRuleOrigin.Local;
        internal PackageRuleMatch Match = new();
        internal bool Disabled;

        internal bool AppliesTo(string extension) =>
            Match.MatchesMetadata(string.Empty, string.Empty, extension, null);
    }

    /// <summary>
    ///     JSON rule schema v1. One rule per JSON file. Built-in rules are bundled as individual JSON files under
    ///     Editor/SecurityRules/Builtin; project rules live under UserSettings/YKYToolkit/SecurityRules and may be
    ///     local or downloaded from globally remembered URLs.
    /// </summary>
    internal static class PackageSecurityRules
    {
        private const int SupportedSchemaVersion = 1;
        private const int MaxRuleFileBytes = 1024 * 1024;
        private const string ProjectRulesRelativeDirectory = "UserSettings/YKYToolkit/SecurityRules";
        private const string InstalledRulesRelativePath = "UserSettings/YKYToolkit/PackageSecurityRules.installed.json";
        private const string LegacyRulesRelativePath = "UserSettings/YKYToolkit/PackageSecurityRules.json";
        private const string RemoteUrlsPrefKey = "YKYToolkit/PackageSecurityRules/RemoteUrls";
        private static readonly TimeSpan RegexTimeout = TimeSpan.FromMilliseconds(250);
        private static readonly object BuiltinLock = new();
        private static IReadOnlyList<PackageSecurityRule>? _builtinRules;
        private static string _builtinDirectory = string.Empty;
        private static bool _builtinDirectoryResolved;

        internal static string SeverityLabel(PackageSecuritySeverity severity) => severity switch
        {
            PackageSecuritySeverity.Critical => "label.package_import_security.severity_critical",
            PackageSecuritySeverity.High => "label.package_import_security.severity_high",
            PackageSecuritySeverity.Warning => "label.package_import_security.severity_warning",
            _ => "label.package_import_security.severity_info"
        };

        // ---------- public loading API ----------

        internal static void Prepare(string? projectRoot = null)
        {
            GetBuiltinRules(projectRoot);
        }

        /// <summary>
        ///     Resolves the built-in rule directory on the main thread without reading or compiling the rule files, so
        ///     background scans can load them without calling Unity package APIs from a worker thread.
        /// </summary>
        internal static void PrepareDirectory(string? projectRoot = null)
        {
            lock (BuiltinLock)
            {
                if (_builtinDirectoryResolved) return;
                ResolveBuiltinDirectory(projectRoot);
            }
        }

        internal static IReadOnlyList<PackageSecurityRule> GetRules(string? projectRoot = null)
        {
            var rules = GetBuiltinRules(projectRoot);
            var effective = new Dictionary<string, PackageSecurityRule>(StringComparer.OrdinalIgnoreCase);
            foreach (var rule in rules)
                if (!rule.Disabled) effective[rule.Id] = rule;

            foreach (var rule in LoadProjectRules(projectRoot, null))
                if (!rule.Disabled) effective[rule.Id] = rule;
            return effective.Values.ToList();
        }

        internal static int GetBuiltinRuleCount() => GetBuiltinRules(null).Count;

        internal static IReadOnlyList<PackageProjectRuleStatus> GetProjectRuleStatuses(string? projectRoot = null) =>
            GetProjectRuleStatuses(projectRoot, GetRemoteUrls());

        internal static IReadOnlyList<PackageProjectRuleStatus> GetProjectRuleStatuses(string? projectRoot,
            IReadOnlyCollection<string> knownRemoteUrls)
        {
            var statuses = new List<PackageProjectRuleStatus>();
            LoadProjectRules(projectRoot, statuses, knownRemoteUrls);
            return statuses;
        }

        // ---------- remote URL registry (global across projects) ----------

        [Serializable]
        private sealed class RemoteUrlFile
        {
            public string[] urls = Array.Empty<string>();
        }

        internal static IReadOnlyList<string> GetRemoteUrls()
        {
            try
            {
                var raw = EditorPrefs.GetString(RemoteUrlsPrefKey, string.Empty);
                if (string.IsNullOrWhiteSpace(raw)) return Array.Empty<string>();
                var file = JsonUtility.FromJson<RemoteUrlFile>(raw);
                if (file?.urls == null) return Array.Empty<string>();
                var result = new List<string>();
                var seen = new HashSet<string>(StringComparer.Ordinal);
                foreach (var url in file.urls)
                {
                    var normalized = NormalizeUrl(url);
                    if (normalized.Length > 0 && seen.Add(normalized)) result.Add(normalized);
                }
                return result;
            }
            catch (Exception)
            {
                return Array.Empty<string>();
            }
        }

        internal static void SaveRemoteUrls(IEnumerable<string> urls)
        {
            var list = new List<string>();
            var seen = new HashSet<string>(StringComparer.Ordinal);
            foreach (var url in urls)
            {
                var normalized = NormalizeUrl(url);
                if (normalized.Length > 0 && seen.Add(normalized)) list.Add(normalized);
            }
            var file = new RemoteUrlFile { urls = list.ToArray() };
            EditorPrefs.SetString(RemoteUrlsPrefKey, JsonUtility.ToJson(file));
        }

        internal static bool TryAddRemoteUrl(string url, out string error)
        {
            error = string.Empty;
            var normalized = NormalizeUrl(url);
            if (!IsHttpUrl(normalized))
            {
                error = "label.package_security_rules.status_invalid_url";
                return false;
            }
            var urls = new List<string>(GetRemoteUrls());
            if (urls.Contains(normalized, StringComparer.Ordinal))
            {
                error = "label.package_security_rules.status_duplicate_url";
                return false;
            }
            urls.Add(normalized);
            SaveRemoteUrls(urls);
            return true;
        }

        internal static bool RemoveRemoteUrl(string url)
        {
            var normalized = NormalizeUrl(url);
            if (normalized.Length == 0) return false;
            var urls = new List<string>(GetRemoteUrls());
            if (urls.RemoveAll(item => string.Equals(item, normalized, StringComparison.Ordinal)) == 0)
                return false;
            SaveRemoteUrls(urls);
            return true;
        }

        internal static async UniTask<string> DownloadRuleTextAsync(string url, CancellationToken cancellationToken)
        {
            using var client = new HttpClient { Timeout = TimeSpan.FromSeconds(20) };
            client.DefaultRequestHeaders.TryAddWithoutValidation("User-Agent", "YKYToolkit-PackageSecurityRules");
            using var response = await client.GetAsync(url, HttpCompletionOption.ResponseHeadersRead, cancellationToken);
            response.EnsureSuccessStatusCode();
            if (response.Content.Headers.ContentLength.HasValue &&
                response.Content.Headers.ContentLength.Value > MaxRuleFileBytes)
                throw new InvalidOperationException("Rule file is too large.");
            using var stream = await response.Content.ReadAsStreamAsync();
            using var memory = new MemoryStream();
            var buffer = new byte[8192];
            var total = 0;
            while (true)
            {
                var read = await stream.ReadAsync(buffer, 0, buffer.Length, cancellationToken);
                if (read <= 0) break;
                total += read;
                if (total > MaxRuleFileBytes) throw new InvalidOperationException("Rule file is too large.");
                memory.Write(buffer, 0, read);
            }
            var text = Encoding.UTF8.GetString(memory.ToArray());
            if (text.Length > 0 && text[0] == '\uFEFF') text = text.Substring(1);
            return text;
        }

        // ---------- per-project install metadata ----------

        [Serializable]
        internal sealed class InstalledRuleRecord
        {
            public string url = string.Empty;
            public string fileName = string.Empty;
            public string ruleId = string.Empty;
            public string installedAt = string.Empty;
        }

        [Serializable]
        private sealed class InstalledRuleFile
        {
            public InstalledRuleRecord[] rules = Array.Empty<InstalledRuleRecord>();
        }

        private static List<InstalledRuleRecord> LoadInstalledRecords(string? projectRoot)
        {
            var result = new List<InstalledRuleRecord>();
            try
            {
                var path = Path.Combine(ResolveProjectRoot(projectRoot), InstalledRulesRelativePath);
                if (!File.Exists(path)) return result;
                var text = File.ReadAllText(path, Encoding.UTF8);
                if (string.IsNullOrWhiteSpace(text)) return result;
                var file = JsonUtility.FromJson<InstalledRuleFile>(text);
                if (file?.rules == null) return result;
                foreach (var record in file.rules)
                {
                    if (record == null || string.IsNullOrWhiteSpace(record.url) ||
                        string.IsNullOrWhiteSpace(record.fileName)) continue;
                    record.url = NormalizeUrl(record.url);
                    if (record.url.Length > 0) result.Add(record);
                }
            }
            catch (Exception)
            {
                // Metadata is advisory; broken metadata must not break local rule loading.
            }
            return result;
        }

        private static void SaveInstalledRecords(string? projectRoot, List<InstalledRuleRecord> records)
        {
            var root = ResolveProjectRoot(projectRoot);
            var path = Path.Combine(root, InstalledRulesRelativePath);
            var directory = Path.GetDirectoryName(path);
            if (!string.IsNullOrEmpty(directory)) Directory.CreateDirectory(directory);
            var file = new InstalledRuleFile
            {
                rules = records.Where(r => r != null && !string.IsNullOrWhiteSpace(r.url) &&
                                           !string.IsNullOrWhiteSpace(r.fileName)).ToArray()
            };
            WriteFileAtomic(path, JsonUtility.ToJson(file, true));
        }

        internal static bool IsRemoteUrlInstalled(string url, string? projectRoot, out string fileName)
        {
            fileName = string.Empty;
            var normalized = NormalizeUrl(url);
            if (normalized.Length == 0) return false;
            foreach (var record in LoadInstalledRecords(projectRoot))
            {
                if (!string.Equals(record.url, normalized, StringComparison.Ordinal)) continue;
                var path = Path.Combine(GetProjectRulesDirectory(projectRoot), record.fileName);
                if (!File.Exists(path)) return false;
                fileName = record.fileName;
                return true;
            }
            return false;
        }

        internal static string GetProjectRulesDirectory(string? projectRoot = null) =>
            Path.Combine(ResolveProjectRoot(projectRoot), ProjectRulesRelativeDirectory);

        internal static void EnsureProjectRulesDirectory(string? projectRoot = null)
        {
            var directory = GetProjectRulesDirectory(projectRoot);
            Directory.CreateDirectory(directory);
        }

        internal static bool TryInstallRuleText(string? projectRoot, string url, string jsonText, out string ruleId,
            out string fileName, out string error)
        {
            ruleId = string.Empty;
            fileName = string.Empty;
            error = string.Empty;
            var normalized = NormalizeUrl(url);
            if (!IsHttpUrl(normalized))
            {
                error = "label.package_security_rules.status_invalid_url";
                return false;
            }
            if (string.IsNullOrWhiteSpace(jsonText))
            {
                error = "Rule file is empty.";
                return false;
            }
            if (Encoding.UTF8.GetByteCount(jsonText) > MaxRuleFileBytes)
            {
                error = "Rule file is too large.";
                return false;
            }
            var parsed = ParseRuleJson(jsonText, normalized, PackageSecurityRuleOrigin.Network, out error);
            if (parsed == null) return false;
            ruleId = parsed.Id;

            var directory = GetProjectRulesDirectory(projectRoot);
            EnsureProjectRulesDirectory(projectRoot);
            var records = LoadInstalledRecords(projectRoot);
            var existing = records.FirstOrDefault(r => string.Equals(r.url, normalized, StringComparison.Ordinal));
            var candidate = existing != null && !string.IsNullOrWhiteSpace(existing.fileName)
                ? existing.fileName
                : SanitizeFileName(ruleId) + ".json";
            if (string.IsNullOrWhiteSpace(candidate)) candidate = "rule.json";

            var usedByOther = new HashSet<string>(
                records.Where(r => r != null && !string.Equals(r.url, normalized, StringComparison.Ordinal) &&
                                   !string.IsNullOrWhiteSpace(r.fileName))
                    .Select(r => r.fileName), StringComparer.OrdinalIgnoreCase);
            if (!string.IsNullOrWhiteSpace(candidate) && usedByOther.Contains(candidate) ||
                (File.Exists(Path.Combine(directory, candidate)) &&
                 (existing == null || !string.Equals(existing.fileName, candidate, StringComparison.OrdinalIgnoreCase))))
            {
                var stem = Path.GetFileNameWithoutExtension(candidate);
                var index = 2;
                do
                {
                    candidate = stem + "-" + index + ".json";
                    index++;
                } while (File.Exists(Path.Combine(directory, candidate)) || usedByOther.Contains(candidate));
            }

            try
            {
                WriteFileAtomic(Path.Combine(directory, candidate), jsonText.TrimEnd() + "\n");
            }
            catch (Exception exception)
            {
                error = exception.Message;
                return false;
            }

            if (existing == null)
            {
                existing = new InstalledRuleRecord { url = normalized };
                records.Add(existing);
            }
            existing.ruleId = ruleId;
            existing.fileName = candidate;
            existing.installedAt = DateTime.UtcNow.ToString("o", System.Globalization.CultureInfo.InvariantCulture);
            SaveInstalledRecords(projectRoot, records);
            fileName = candidate;
            return true;
        }

        internal static bool TryUninstallRemoteRule(string? projectRoot, string url, out string error)
        {
            error = string.Empty;
            var normalized = NormalizeUrl(url);
            if (normalized.Length == 0)
            {
                error = "label.package_security_rules.status_invalid_url";
                return false;
            }
            var records = LoadInstalledRecords(projectRoot);
            var record = records.FirstOrDefault(r => string.Equals(r.url, normalized, StringComparison.Ordinal));
            if (record == null) return true;
            try
            {
                var path = Path.Combine(GetProjectRulesDirectory(projectRoot), record.fileName);
                if (File.Exists(path)) File.Delete(path);
            }
            catch (Exception exception)
            {
                error = exception.Message;
                return false;
            }
            records.Remove(record);
            SaveInstalledRecords(projectRoot, records);
            return true;
        }

        internal static bool TryDeleteProjectRuleFile(string? projectRoot, string fileName, out string error)
        {
            error = string.Empty;
            if (string.IsNullOrWhiteSpace(fileName) ||
                fileName.IndexOfAny(new[] { '/', '\\' }) >= 0 ||
                fileName.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0 ||
                fileName == "." || fileName == ".." ||
                !fileName.EndsWith(".json", StringComparison.OrdinalIgnoreCase))
            {
                error = "Invalid rule file name.";
                return false;
            }
            var path = Path.Combine(GetProjectRulesDirectory(projectRoot), fileName);
            try
            {
                if (!File.Exists(path))
                {
                    error = "Rule file was not found.";
                    return false;
                }
                File.Delete(path);
            }
            catch (Exception exception)
            {
                error = exception.Message;
                return false;
            }
            // Drop installation metadata that pointed at this file so a stale record cannot affect a future file
            // with the same name.
            var records = LoadInstalledRecords(projectRoot);
            if (records.RemoveAll(r => string.Equals(r.fileName, fileName, StringComparison.OrdinalIgnoreCase)) > 0)
                SaveInstalledRecords(projectRoot, records);
            return true;
        }

        internal static bool TryDeleteLegacyRule(string? projectRoot, string ruleId, out string error)
        {
            error = string.Empty;
            var root = ResolveProjectRoot(projectRoot);
            var legacyPath = Path.Combine(root, LegacyRulesRelativePath);
            if (!File.Exists(legacyPath))
            {
                error = "Rule file was not found.";
                return false;
            }
            try
            {
                // An unreadable or oversized legacy file has no usable rule id; the Delete action removes the file.
                if (string.IsNullOrWhiteSpace(ruleId))
                {
                    File.Delete(legacyPath);
                    return true;
                }
                if (new FileInfo(legacyPath).Length > MaxRuleFileBytes)
                {
                    error = "Rule file is too large.";
                    return false;
                }
                LegacyRuleFile? file;
                try
                {
                    file = JsonUtility.FromJson<LegacyRuleFile>(File.ReadAllText(legacyPath, Encoding.UTF8));
                }
                catch (Exception exception)
                {
                    error = "Invalid JSON: " + exception.Message;
                    return false;
                }
                if (file?.rules == null)
                {
                    error = "Invalid JSON.";
                    return false;
                }
                var target = ruleId.Trim();
                var remaining = new List<LegacyRule>();
                var removed = false;
                foreach (var rule in file.rules)
                {
                    if (rule == null)
                    {
                        removed = true;
                        continue;
                    }
                    var id = string.IsNullOrWhiteSpace(rule.id)
                        ? Path.GetFileNameWithoutExtension(legacyPath)
                        : rule.id.Trim();
                    if (string.Equals(id, target, StringComparison.OrdinalIgnoreCase))
                    {
                        removed = true;
                        continue;
                    }
                    remaining.Add(rule);
                }
                if (!removed)
                {
                    error = "Rule was not found in the legacy rule file.";
                    return false;
                }
                if (remaining.Count == 0)
                {
                    File.Delete(legacyPath);
                    return true;
                }
                WriteFileAtomic(legacyPath,
                    JsonUtility.ToJson(new LegacyRuleFile { rules = remaining.ToArray() }, true));
                return true;
            }
            catch (Exception exception)
            {
                error = exception.Message;
                return false;
            }
        }

        // ---------- built-in rules ----------

        private static IReadOnlyList<PackageSecurityRule> GetBuiltinRules(string? projectRoot)
        {
            lock (BuiltinLock)
            {
                if (_builtinRules != null) return _builtinRules;
                var rules = new List<PackageSecurityRule>();
                var directory = ResolveBuiltinDirectory(projectRoot);
                _builtinDirectory = directory;
                if (!string.IsNullOrEmpty(directory) && Directory.Exists(directory))
                {
                    var files = Directory.GetFiles(directory, "*.json", SearchOption.TopDirectoryOnly)
                        .OrderBy(file => Path.GetFileName(file), StringComparer.Ordinal);
                    foreach (var file in files)
                    {
                        try
                        {
                            if (new FileInfo(file).Length > MaxRuleFileBytes) continue;
                            var json = File.ReadAllText(file, Encoding.UTF8);
                            var rule = ParseRuleJson(json, "builtin://" + Path.GetFileName(file),
                                PackageSecurityRuleOrigin.Builtin, out var error);
                            if (rule == null)
                            {
                                Debug.LogWarning($"Invalid built-in security rule '{Path.GetFileName(file)}': {error}");
                                continue;
                            }
                            rule.SourcePath = file;
                            rules.Add(rule);
                        }
                        catch (Exception exception)
                        {
                            Debug.LogWarning($"Could not load built-in security rule '{Path.GetFileName(file)}': {exception.Message}");
                        }
                    }
                }
                _builtinRules = rules;
                return _builtinRules;
            }
        }

        private static string ResolveBuiltinDirectory(string? projectRoot)
        {
            if (_builtinDirectoryResolved) return _builtinDirectory;
            var resolved = ResolveBuiltinDirectoryCore(projectRoot);
            _builtinDirectory = resolved;
            _builtinDirectoryResolved = true;
            return resolved;
        }

        private static string ResolveBuiltinDirectoryCore(string? projectRoot)
        {
            if (!string.IsNullOrEmpty(_builtinDirectory) && Directory.Exists(_builtinDirectory))
                return _builtinDirectory;
            try
            {
                var packageInfo = UnityEditor.PackageManager.PackageInfo.FindForAssembly(
                    typeof(PackageSecurityRules).Assembly);
                if (packageInfo != null && !string.IsNullOrEmpty(packageInfo.resolvedPath))
                {
                    var directory = Path.Combine(packageInfo.resolvedPath, "Editor", "SecurityRules", "Builtin");
                    if (Directory.Exists(directory)) return directory;
                }
            }
            catch (Exception)
            {
                // Fall through to known project package locations.
            }

            var root = ResolveProjectRoot(projectRoot);
            if (root.Length > 0)
            {
                var embedded = Path.Combine(root, "Packages", "io.github.ykysnk.yky-toolkit", "Editor",
                    "SecurityRules", "Builtin");
                if (Directory.Exists(embedded)) return embedded;
                var cacheRoot = Path.Combine(root, "Library", "PackageCache");
                if (Directory.Exists(cacheRoot))
                {
                    foreach (var directory in Directory.GetDirectories(cacheRoot,
                                 "io.github.ykysnk.yky-toolkit@*"))
                    {
                        var candidate = Path.Combine(directory, "Editor", "SecurityRules", "Builtin");
                        if (Directory.Exists(candidate)) return candidate;
                    }
                }
            }
            return string.Empty;
        }

        // ---------- project local/legacy rules ----------

        private static List<PackageSecurityRule> LoadProjectRules(string? projectRoot,
            List<PackageProjectRuleStatus>? statuses, IReadOnlyCollection<string>? knownRemoteUrls = null)
        {
            var result = new List<PackageSecurityRule>();
            var records = statuses != null ? LoadInstalledRecords(projectRoot) : new List<InstalledRuleRecord>();
            var knownUrls = statuses != null
                ? new HashSet<string>(knownRemoteUrls ?? GetRemoteUrls(), StringComparer.Ordinal)
                : new HashSet<string>(StringComparer.Ordinal);
            var rulesDirectory = GetProjectRulesDirectory(projectRoot);

            // Load legacy combined rules first so newer per-file rules can override them by id.
            var legacyPath = Path.Combine(ResolveProjectRoot(projectRoot), LegacyRulesRelativePath);
            if (File.Exists(legacyPath))
            {
                try
                {
                    if (new FileInfo(legacyPath).Length <= MaxRuleFileBytes)
                    {
                        var legacy = ParseLegacyRules(File.ReadAllText(legacyPath, Encoding.UTF8), legacyPath);
                        foreach (var rule in legacy)
                        {
                            result.Add(rule);
                            statuses?.Add(ToStatus(rule, Path.GetFileName(legacyPath), rule.SourceUrl, rule.Origin,
                                string.Empty));
                        }
                    }
                    else
                    {
                        statuses?.Add(new PackageProjectRuleStatus
                        {
                            FileName = Path.GetFileName(legacyPath),
                            Title = Path.GetFileName(legacyPath),
                            Origin = PackageSecurityRuleOrigin.Legacy,
                            Error = "Rule file is too large."
                        });
                    }
                }
                catch (Exception exception)
                {
                    statuses?.Add(new PackageProjectRuleStatus
                    {
                        FileName = Path.GetFileName(legacyPath),
                        Title = Path.GetFileName(legacyPath),
                        Origin = PackageSecurityRuleOrigin.Legacy,
                        Error = exception.Message
                    });
                }
            }

            if (!Directory.Exists(rulesDirectory)) return result;
            string[] files;
            try
            {
                files = Directory.GetFiles(rulesDirectory, "*.json", SearchOption.TopDirectoryOnly)
                    .OrderBy(file => Path.GetFileName(file), StringComparer.Ordinal).ToArray();
            }
            catch (Exception)
            {
                return result;
            }

            foreach (var file in files)
            {
                var fileName = Path.GetFileName(file);
                InstalledRuleRecord? record = null;
                foreach (var item in records)
                {
                    if (!string.Equals(item.fileName, fileName, StringComparison.OrdinalIgnoreCase)) continue;
                    record = item;
                    break;
                }

                var origin = record != null && knownUrls.Contains(record.url)
                    ? PackageSecurityRuleOrigin.Network
                    : PackageSecurityRuleOrigin.Local;
                var sourceUrl = record != null && origin == PackageSecurityRuleOrigin.Network
                    ? record.url
                    : string.Empty;
                try
                {
                    if (new FileInfo(file).Length > MaxRuleFileBytes)
                    {
                        statuses?.Add(new PackageProjectRuleStatus
                        {
                            FileName = fileName,
                            Title = fileName,
                            Origin = origin,
                            SourceUrl = sourceUrl,
                            Error = "Rule file is too large."
                        });
                        continue;
                    }
                    var json = File.ReadAllText(file, Encoding.UTF8);
                    var rule = ParseRuleJson(json, sourceUrl, origin, out var error);
                    if (rule == null)
                    {
                        statuses?.Add(new PackageProjectRuleStatus
                        {
                            FileName = fileName,
                            Title = fileName,
                            Origin = origin,
                            SourceUrl = sourceUrl,
                            Error = error
                        });
                        continue;
                    }
                    rule.SourcePath = file;
                    rule.SourceUrl = sourceUrl;
                    result.Add(rule);
                    statuses?.Add(ToStatus(rule, fileName, sourceUrl, origin, string.Empty));
                }
                catch (Exception exception)
                {
                    statuses?.Add(new PackageProjectRuleStatus
                    {
                        FileName = fileName,
                        Title = fileName,
                        Origin = origin,
                        SourceUrl = sourceUrl,
                        Error = exception.Message
                    });
                }
            }
            return result;
        }

        private static PackageProjectRuleStatus ToStatus(PackageSecurityRule rule, string fileName, string sourceUrl,
            PackageSecurityRuleOrigin origin, string error) => new()
        {
            FileName = fileName,
            RuleId = rule.Id,
            Category = rule.Category,
            Title = rule.Title,
            SourceUrl = sourceUrl,
            Severity = rule.Severity,
            Origin = origin,
            Error = error
        };

        private static List<PackageSecurityRule> ParseLegacyRules(string json, string sourcePath)
        {
            var result = new List<PackageSecurityRule>();
            LegacyRuleFile? file;
            try
            {
                file = JsonUtility.FromJson<LegacyRuleFile>(json);
            }
            catch (Exception)
            {
                return result;
            }
            if (file?.rules == null) return result;
            foreach (var legacy in file.rules)
            {
                if (legacy == null || string.IsNullOrWhiteSpace(legacy.pattern)) continue;
                var id = string.IsNullOrWhiteSpace(legacy.id)
                    ? Path.GetFileNameWithoutExtension(sourcePath)
                    : legacy.id.Trim();
                var severity = Enum.TryParse<PackageSecuritySeverity>(legacy.severity ?? string.Empty, true, out var parsed)
                    ? parsed
                    : PackageSecuritySeverity.Warning;
                var extensions = NormalizeExtensions(legacy.extensions);
                var isBinary = extensions.Any(e => e == ".dll" || e == ".exe" || e == ".scr" || e == ".com" ||
                                                   e == ".msi" || e == ".pyd" || e == ".so" || e == ".dylib");
                if (extensions.Length == 0)
                    extensions = isBinary ? DefaultLegacyBinaryExtensions : DefaultLegacyScriptExtensions;
                Regex regex;
                try
                {
                    var options = RegexOptions.CultureInvariant;
                    if (legacy.ignoreCase) options |= RegexOptions.IgnoreCase;
                    regex = new Regex(legacy.pattern, options, RegexTimeout);
                }
                catch (ArgumentException)
                {
                    continue;
                }
                var rule = new PackageSecurityRule
                {
                    Id = id,
                    Category = string.IsNullOrWhiteSpace(legacy.category) ? "Custom" : legacy.category,
                    Title = string.IsNullOrWhiteSpace(legacy.title) ? id : legacy.title,
                    Description = legacy.description ?? string.Empty,
                    Severity = severity,
                    Origin = PackageSecurityRuleOrigin.Legacy,
                    SourcePath = sourcePath,
                    SourceUrl = string.Empty,
                    Match = new PackageRuleMatch { Extensions = extensions }
                };
                rule.Match.Conditions.Add(new PackageRuleContentCondition
                {
                    Type = "regex",
                    Scope = isBinary ? "strings" : "text",
                    Pattern = legacy.pattern,
                    Regex = regex,
                    StripComments = !isBinary
                });
                result.Add(rule);
            }
            return result;
        }

        private static readonly string[] DefaultLegacyScriptExtensions =
        {
            ".cs", ".csx", ".ps1", ".psm1", ".psd1", ".bat", ".cmd", ".vbs", ".vbe", ".wsf", ".wsh", ".hta",
            ".js", ".jse", ".sh", ".bash", ".zsh", ".command", ".applescript", ".py", ".boo"
        };

        private static readonly string[] DefaultLegacyBinaryExtensions =
        {
            ".dll", ".exe", ".scr", ".com", ".msi", ".pyd", ".so", ".dylib"
        };

        [Serializable]
        private sealed class LegacyRuleFile
        {
            public LegacyRule[] rules = Array.Empty<LegacyRule>();
        }

        [Serializable]
        private sealed class LegacyRule
        {
            public string id = string.Empty;
            public string category = "Custom";
            public string title = string.Empty;
            public string description = string.Empty;
            public string severity = "Warning";
            public string pattern = string.Empty;
            public string[] extensions = Array.Empty<string>();
            public bool ignoreCase = true;
        }

        // ---------- JSON schema v1 parsing ----------

        [Serializable]
        private sealed class RuleJson
        {
            public int schema = SupportedSchemaVersion;
            public string id = string.Empty;
            public string category = string.Empty;
            public string severity = "Warning";
            public string title = string.Empty;
            public string description = string.Empty;
            public string titleKey = string.Empty;
            public string descriptionKey = string.Empty;
            public bool disabled;
            public RuleMatchJson? match = new();
        }

        [Serializable]
        private sealed class RuleMatchJson
        {
            public string[]? extensions;
            public string[]? notExtensions;
            public string pathRegex = string.Empty;
            public string fileNameRegex = string.Empty;
            public long minBytes;
            public long maxBytes;
            public RuleConditionJson[]? conditions;
        }

        [Serializable]
        private sealed class RuleConditionJson
        {
            public string type = "regex";
            public string scope = "text";
            public string pattern = string.Empty;
            public string hex = string.Empty;
            public int offset;
            public bool anywhere;
            public bool negate;
            public bool ignoreCase;
            public bool multiline;
            public bool dotAll;
            public bool stripComments;
            public bool wholeText;
        }

        private static PackageSecurityRule? ParseRuleJson(string json, string sourceUrl,
            PackageSecurityRuleOrigin origin, out string error)
        {
            error = string.Empty;
            RuleJson? parsed;
            try
            {
                parsed = JsonUtility.FromJson<RuleJson>(json);
            }
            catch (Exception exception)
            {
                error = "Invalid JSON: " + exception.Message;
                return null;
            }
            if (parsed == null)
            {
                error = "Invalid JSON.";
                return null;
            }
            if (parsed.schema != 0 && parsed.schema != SupportedSchemaVersion)
            {
                error = $"Unsupported rule schema {parsed.schema}.";
                return null;
            }
            var id = (parsed.id ?? string.Empty).Trim();
            if (id.Length == 0) id = "custom.rule";
            var matchJson = parsed.match;
            if (matchJson == null)
            {
                error = "Missing match section.";
                return null;
            }

            var match = new PackageRuleMatch
            {
                Extensions = NormalizeExtensions(matchJson.extensions),
                NotExtensions = NormalizeExtensions(matchJson.notExtensions),
                MinBytes = matchJson.minBytes,
                MaxBytes = matchJson.maxBytes
            };
            if (!string.IsNullOrWhiteSpace(matchJson.pathRegex))
            {
                if (!TryCompileRegex(matchJson.pathRegex, RegexOptions.CultureInvariant, out match.PathRegex,
                        out error))
                    return null;
            }
            if (!string.IsNullOrWhiteSpace(matchJson.fileNameRegex))
            {
                if (!TryCompileRegex(matchJson.fileNameRegex, RegexOptions.CultureInvariant, out match.FileNameRegex,
                        out error))
                    return null;
            }

            if (matchJson.conditions != null)
            {
                foreach (var conditionJson in matchJson.conditions)
                {
                    if (conditionJson == null) continue;
                    var type = string.IsNullOrWhiteSpace(conditionJson.type)
                        ? "regex"
                        : conditionJson.type.Trim().ToLowerInvariant();
                    if (type == "regex")
                    {
                        var scope = string.IsNullOrWhiteSpace(conditionJson.scope)
                            ? "text"
                            : conditionJson.scope.Trim().ToLowerInvariant();
                        if (scope != "text" && scope != "strings")
                        {
                            error = $"Unsupported regex scope '{scope}'.";
                            return null;
                        }
                        if (string.IsNullOrWhiteSpace(conditionJson.pattern))
                        {
                            error = "Regex condition is missing pattern.";
                            return null;
                        }
                        var options = RegexOptions.CultureInvariant;
                        if (conditionJson.ignoreCase) options |= RegexOptions.IgnoreCase;
                        if (conditionJson.multiline) options |= RegexOptions.Multiline;
                        if (conditionJson.dotAll) options |= RegexOptions.Singleline;
                        if (!TryCompileRegex(conditionJson.pattern, options, out var regex, out error)) return null;
                        match.Conditions.Add(new PackageRuleContentCondition
                        {
                            Type = "regex",
                            Scope = scope,
                            Pattern = conditionJson.pattern,
                            Regex = regex,
                            StripComments = conditionJson.stripComments,
                            WholeText = conditionJson.wholeText
                        });
                    }
                    else if (type == "hex")
                    {
                        if (!TryParseHex(conditionJson.hex, out var bytes))
                        {
                            error = "Hex condition has an invalid hex pattern.";
                            return null;
                        }
                        if (conditionJson.offset < 0)
                        {
                            error = "Hex offset cannot be negative.";
                            return null;
                        }
                        match.Conditions.Add(new PackageRuleContentCondition
                        {
                            Type = "hex",
                            Scope = "bytes",
                            Hex = conditionJson.hex,
                            Bytes = bytes,
                            Offset = conditionJson.offset,
                            Anywhere = conditionJson.anywhere,
                            Negate = conditionJson.negate
                        });
                    }
                    else
                    {
                        error = $"Unsupported condition type '{type}'.";
                        return null;
                    }
                }
            }

            var title = !string.IsNullOrWhiteSpace(parsed.titleKey)
                ? parsed.titleKey.Trim()
                : !string.IsNullOrWhiteSpace(parsed.title) ? parsed.title.Trim() : id;
            var description = !string.IsNullOrWhiteSpace(parsed.descriptionKey)
                ? parsed.descriptionKey.Trim()
                : parsed.description ?? string.Empty;
            var severity = Enum.TryParse<PackageSecuritySeverity>(parsed.severity ?? string.Empty, true, out var parsedSeverity)
                ? parsedSeverity
                : PackageSecuritySeverity.Warning;
            return new PackageSecurityRule
            {
                Id = id,
                Category = string.IsNullOrWhiteSpace(parsed.category) ? "Custom" : parsed.category.Trim(),
                Title = title,
                Description = description,
                Severity = severity,
                Origin = origin,
                SourceUrl = sourceUrl ?? string.Empty,
                Disabled = parsed.disabled,
                Match = match
            };
        }

        private static bool TryCompileRegex(string pattern, RegexOptions options, out Regex? regex, out string error)
        {
            error = string.Empty;
            try
            {
                regex = new Regex(pattern, options, RegexTimeout);
                return true;
            }
            catch (ArgumentException exception)
            {
                regex = null;
                error = "Invalid regex: " + exception.Message;
                return false;
            }
        }

        private static string[] NormalizeExtensions(string[]? extensions)
        {
            if (extensions == null || extensions.Length == 0) return Array.Empty<string>();
            var result = new List<string>();
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var raw in extensions)
            {
                if (string.IsNullOrWhiteSpace(raw)) continue;
                var value = raw.Trim().ToLowerInvariant();
                if (value != "*" && !value.StartsWith(".", StringComparison.Ordinal)) value = "." + value;
                if (seen.Add(value)) result.Add(value);
            }
            return result.ToArray();
        }

        private static bool TryParseHex(string? text, out byte[] bytes)
        {
            bytes = Array.Empty<byte>();
            if (string.IsNullOrWhiteSpace(text)) return false;
            var builder = new StringBuilder();
            foreach (var ch in text!)
            {
                if (char.IsWhiteSpace(ch) || ch == ':' || ch == '-' || ch == '_') continue;
                builder.Append(ch);
            }
            var hex = builder.ToString();
            if (hex.StartsWith("0x", StringComparison.OrdinalIgnoreCase)) hex = hex.Substring(2);
            if (hex.Length == 0 || hex.Length % 2 != 0 || hex.Length > 2048) return false;
            var result = new byte[hex.Length / 2];
            for (var i = 0; i < result.Length; i++)
            {
                var hi = HexValue(hex[i * 2]);
                var lo = HexValue(hex[i * 2 + 1]);
                if (hi < 0 || lo < 0) return false;
                result[i] = (byte)((hi << 4) | lo);
            }
            bytes = result;
            return true;
        }

        private static int HexValue(char c)
        {
            if (c >= '0' && c <= '9') return c - '0';
            if (c >= 'a' && c <= 'f') return c - 'a' + 10;
            if (c >= 'A' && c <= 'F') return c - 'A' + 10;
            return -1;
        }

        // ---------- paths and helpers ----------

        private static string ResolveProjectRoot(string? projectRoot)
        {
            if (!string.IsNullOrEmpty(projectRoot)) return projectRoot!;
            try
            {
                return Path.GetDirectoryName(Application.dataPath) ?? string.Empty;
            }
            catch (Exception)
            {
                return string.Empty;
            }
        }

        private static string NormalizeUrl(string? url)
        {
            if (string.IsNullOrWhiteSpace(url)) return string.Empty;
            return url!.Trim();
        }

        private static bool IsHttpUrl(string url)
        {
            if (string.IsNullOrEmpty(url)) return false;
            if (!Uri.TryCreate(url, UriKind.Absolute, out var uri)) return false;
            return uri.Scheme == Uri.UriSchemeHttp || uri.Scheme == Uri.UriSchemeHttps;
        }

        private static string SanitizeFileName(string value)
        {
            if (string.IsNullOrWhiteSpace(value)) return "rule";
            var builder = new StringBuilder();
            foreach (var ch in value.Trim())
            {
                if (char.IsLetterOrDigit(ch) || ch == '.' || ch == '_' || ch == '-') builder.Append(ch);
                else builder.Append('_');
            }
            var result = builder.ToString().Trim('.', ' ');
            if (result.Length == 0) result = "rule";
            if (result.Length > 100) result = result.Substring(0, 100);
            return result;
        }

        private static void WriteFileAtomic(string path, string contents)
        {
            var directory = Path.GetDirectoryName(path);
            if (!string.IsNullOrEmpty(directory)) Directory.CreateDirectory(directory);
            var temp = path + ".tmp";
            File.WriteAllText(temp, contents, new UTF8Encoding(false));
            if (File.Exists(path)) File.Delete(path);
            File.Move(temp, path);
        }
    }
}
#endif
