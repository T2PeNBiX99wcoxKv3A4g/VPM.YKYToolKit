#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.IO;
using System.Text.RegularExpressions;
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

    internal sealed class PackageSecurityRule
    {
        internal PackageSecurityRule(string id, string category, string title, string description,
            PackageSecuritySeverity severity, Regex regex, params string[] extensions)
        {
            Id = id;
            Category = category;
            Title = title;
            Description = description;
            Severity = severity;
            Regex = regex;
            Extensions = extensions ?? Array.Empty<string>();
        }

        internal string Id { get; }
        internal string Category { get; }
        internal string Title { get; }
        internal string Description { get; }
        internal PackageSecuritySeverity Severity { get; }
        internal Regex Regex { get; }
        internal string[] Extensions { get; }

        internal bool AppliesTo(string extension)
        {
            if (Extensions.Length == 0) return true;
            foreach (var item in Extensions)
                if (string.Equals(item, extension, StringComparison.OrdinalIgnoreCase))
                    return true;
            return false;
        }
    }

    /// <summary>
    ///     Built-in detection rules for imported packages, plus optional user rules from
    ///     <c>UserSettings/YKYToolkit/PackageSecurityRules.json</c>. Rules are plain regular expressions so new indicators
    ///     can be added without recompiling the toolkit.
    /// </summary>
    internal static class PackageSecurityRules
    {
        private const string CustomRulesRelativePath = "UserSettings/YKYToolkit/PackageSecurityRules.json";
        private static readonly TimeSpan MatchTimeout = TimeSpan.FromMilliseconds(250);

        private static readonly string[] CSharp = { ".cs", ".csx" };
        private static readonly string[] Scripts =
        {
            ".cs", ".csx", ".ps1", ".psm1", ".psd1", ".bat", ".cmd", ".vbs", ".vbe", ".wsf", ".wsh",
            ".hta", ".js", ".jse", ".sh", ".bash", ".zsh", ".command", ".applescript", ".py", ".boo"
        };

        private static readonly string[] Binary =
        {
            ".dll", ".exe", ".scr", ".com", ".msi", ".pyd", ".so", ".dylib"
        };

        private static readonly string[] HighRiskExtensions =
        {
            ".dll", ".pyd", ".so", ".dylib", ".ps1", ".psm1", ".psd1", ".bat", ".cmd", ".vbs", ".vbe",
            ".wsf", ".wsh", ".hta", ".js", ".jse", ".sh", ".bash", ".zsh", ".command", ".applescript",
            ".py", ".lnk", ".url", ".reg", ".scf", ".inf", ".jar", ".unitypackage"
        };

        private static readonly string[] CriticalExtensions = { ".exe", ".scr", ".com", ".msi" };

        private static readonly Lazy<List<PackageSecurityRule>> DefaultTextRules = new(BuildTextRules);
        private static readonly Lazy<List<PackageSecurityRule>> DefaultBinaryRules = new(BuildBinaryRules);

        internal static IReadOnlyList<PackageSecurityRule> GetTextRules(string? projectRoot = null)
        {
            var rules = new List<PackageSecurityRule>(DefaultTextRules.Value);
            rules.AddRange(LoadCustomRules(projectRoot, false));
            return rules;
        }

        internal static IReadOnlyList<PackageSecurityRule> GetBinaryRules(string? projectRoot = null)
        {
            var rules = new List<PackageSecurityRule>(DefaultBinaryRules.Value);
            rules.AddRange(LoadCustomRules(projectRoot, true));
            return rules;
        }

        internal static bool IsTextScript(string extension) =>
            ContainsIgnoreCase(Scripts, extension);

        internal static bool IsBinaryToInspect(string extension) =>
            ContainsIgnoreCase(Binary, extension);

        internal static bool IsHighRiskExtension(string extension) =>
            ContainsIgnoreCase(HighRiskExtensions, extension);

        internal static bool IsCriticalExtension(string extension) =>
            ContainsIgnoreCase(CriticalExtensions, extension);

        internal static string SeverityLabel(PackageSecuritySeverity severity) => severity switch
        {
            PackageSecuritySeverity.Critical => "label.package_import_security.severity_critical",
            PackageSecuritySeverity.High => "label.package_import_security.severity_high",
            PackageSecuritySeverity.Warning => "label.package_import_security.severity_warning",
            _ => "label.package_import_security.severity_info"
        };

        private const string CustomRulesTemplate =
            "{\n" +
            "  \"rules\": [\n" +
            "    {\n" +
            "      \"id\": \"custom.example\",\n" +
            "      \"category\": \"Custom\",\n" +
            "      \"title\": \"Example rule\",\n" +
            "      \"description\": \"Example custom regex rule; replace or add your own.\",\n" +
            "      \"severity\": \"Warning\",\n" +
            "      \"pattern\": \"ExampleDangerousApi\",\n" +
            "      \"extensions\": [\".cs\"],\n" +
            "      \"ignoreCase\": true\n" +
            "    }\n" +
            "  ]\n" +
            "}\n";

        [MenuItem("Tools/YKYToolkit/Package Security Rules")]
        private static void OpenCustomRulesFile()
        {
            try
            {
                var root = Path.GetDirectoryName(Application.dataPath) ?? string.Empty;
                var path = Path.Combine(root, CustomRulesRelativePath);
                var directory = Path.GetDirectoryName(path);
                if (!string.IsNullOrEmpty(directory)) Directory.CreateDirectory(directory);
                if (!File.Exists(path)) File.WriteAllText(path, CustomRulesTemplate, new System.Text.UTF8Encoding(false));
                EditorUtility.RevealInFinder(path);
            }
            catch (Exception exception)
            {
                Debug.LogWarning($"Could not open the package security rules file: {exception.Message}");
            }
        }

        private static bool ContainsIgnoreCase(string[] values, string extension)
        {
            if (string.IsNullOrEmpty(extension)) return false;
            foreach (var value in values)
                if (string.Equals(value, extension, StringComparison.OrdinalIgnoreCase))
                    return true;
            return false;
        }

        private static List<PackageSecurityRule> BuildTextRules()
        {
            return new List<PackageSecurityRule>
            {
                Rule("cs.process-launch", "Execution", "label.package_import_security.rule.cs_process_launch.title",
                    "label.package_import_security.rule.cs_process_launch.desc",
                    PackageSecuritySeverity.High,
                    @"\b(?:Process\s*\.\s*Start\s*\(|ProcessStartInfo\b|new\s+Process\s*\()", CSharp),
                Rule("shell-tool", "Execution", "label.package_import_security.rule.shell_tool.title",
                    "label.package_import_security.rule.shell_tool.desc",
                    PackageSecuritySeverity.Critical,
                    @"\b(?:powershell(?:\.exe)?|pwsh(?:\.exe)?|cmd\.exe|/bin/(?:ba)?sh|osascript|wscript|cscript|mshta(?:\.exe)?|certutil(?:\.exe)?|bitsadmin(?:\.exe)?|rundll32(?:\.exe)?|regsvr32(?:\.exe)?)\b",
                    Scripts),
                Rule("cs.dynamic-assembly-load", "Code loading", "label.package_import_security.rule.cs_dynamic_assembly_load.title",
                    "label.package_import_security.rule.cs_dynamic_assembly_load.desc",
                    PackageSecuritySeverity.Critical,
                    @"\bAssembly\s*\.\s*(?:Load|LoadFile|LoadFrom|UnsafeLoadFrom)\b|\bAppDomain\s*\.\s*CurrentDomain\s*\.\s*Load\b|\bAssemblyLoadContext\b",
                    CSharp),
                Rule("cs.reflection-emit", "Code loading", "label.package_import_security.rule.cs_reflection_emit.title",
                    "label.package_import_security.rule.cs_reflection_emit.desc",
                    PackageSecuritySeverity.High,
                    @"\bReflection\.Emit\b|\bCSharpCodeProvider\b|\bCodeDomProvider\b|\bMicrosoft\.CodeAnalysis\.CSharp\b|\bCSharpCompilation\b",
                    CSharp),
                Rule("cs.native-import", "Native code", "label.package_import_security.rule.cs_native_import.title",
                    "label.package_import_security.rule.cs_native_import.desc",
                    PackageSecuritySeverity.Warning,
                    @"\bDllImport\s*\(", CSharp),
                Rule("cs.dangerous-native-api", "Native code", "label.package_import_security.rule.cs_dangerous_native_api.title",
                    "label.package_import_security.rule.cs_dangerous_native_api.desc",
                    PackageSecuritySeverity.Critical,
                    @"\b(?:CreateProcess|ShellExecute|WinExec|LoadLibrary|GetProcAddress|VirtualAlloc|VirtualProtect|WriteProcessMemory|CreateRemoteThread|OpenProcess|SetWindowsHookEx|GetAsyncKeyState|keybd_event|SendInput|NtCreateThreadEx|RtlCreateUserThread)\b",
                    Scripts),
                Rule("persistence-command", "Persistence", "label.package_import_security.rule.persistence_command.title",
                    "label.package_import_security.rule.persistence_command.desc",
                    PackageSecuritySeverity.High,
                    @"(?:CurrentVersion\\+Run(?:Once)?|SpecialFolder\.Startup|StartupFolder|New-Service|\bschtasks\b|\breg\s+add\b|\bsc\s+create\b|\bWMI\b.{0,80}\bEventConsumer\b)",
                    Scripts),
                Rule("cs.registry-access", "Persistence", "label.package_import_security.rule.cs_registry_access.title",
                    "label.package_import_security.rule.cs_registry_access.desc",
                    PackageSecuritySeverity.Warning,
                    @"\bMicrosoft\.Win32\b|\bRegistryKey\b|\bRegistry\s*\.\s*(?:CurrentUser|LocalMachine|ClassesRoot)\b|\bHKEY_(?:CURRENT_USER|LOCAL_MACHINE|CLASSES_ROOT)\b",
                    Scripts),
                Rule("cs.base64-decode", "Obfuscation", "label.package_import_security.rule.cs_base64_decode.title",
                    "label.package_import_security.rule.cs_base64_decode.desc",
                    PackageSecuritySeverity.High,
                    @"\bConvert\s*\.\s*FromBase64String\b|\bFromBase64Transform\b",
                    Scripts),
                Rule("cs.obfuscated-bytes", "Obfuscation", "label.package_import_security.rule.cs_obfuscated_bytes.title",
                    "label.package_import_security.rule.cs_obfuscated_bytes.desc",
                    PackageSecuritySeverity.High,
                    @"(?:\\x[0-9a-fA-F]{2}){12,}|(?:0x[0-9a-fA-F]{2}\s*,\s*){20,}",
                    CSharp),
                Rule("cs.network-client", "Network", "label.package_import_security.rule.cs_network_client.title",
                    "label.package_import_security.rule.cs_network_client.desc",
                    PackageSecuritySeverity.Warning,
                    @"\b(?:HttpClient|WebClient|WebRequest|HttpWebRequest|TcpClient|UdpClient|Socket)\b|\bUnityWebRequest\b",
                    Scripts),
                Rule("cs.network-upload", "Network", "label.package_import_security.rule.cs_network_upload.title",
                    "label.package_import_security.rule.cs_network_upload.desc",
                    PackageSecuritySeverity.High,
                    @"\b(?:UploadFile|UploadData|UploadString|UploadValues|PutAsync|PostAsync|SendAsync|DownloadString|DownloadData|DownloadFile)\b",
                    Scripts),
                Rule("cs.credential-access", "Credentials", "label.package_import_security.rule.cs_credential_access.title",
                    "label.package_import_security.rule.cs_credential_access.desc",
                    PackageSecuritySeverity.High,
                    @"(?:Login Data|Local State|leveldb|AuthCookie|id_rsa|wallet\.dat|Cookies\b|ProtectedData\b|Discord.{0,30}(?:token|Token)|(?:TOKEN|SECRET|PASSWORD|API[_-]?KEY)\b.{0,40}Environment\.GetEnvironmentVariable|Environment\.GetEnvironmentVariable.{0,40}(?:TOKEN|SECRET|PASSWORD|API[_-]?KEY))",
                    Scripts),
                Rule("cs.anti-security", "Defense evasion", "label.package_import_security.rule.cs_anti_security.title",
                    "label.package_import_security.rule.cs_anti_security.desc",
                    PackageSecuritySeverity.Critical,
                    @"\b(?:AmsiScanBuffer|amsi\.dll|DisableAntiSpyware|Windows\s+Defender|MsMpEng|EventTracing|EtwEventWrite)\b",
                    Scripts),
                Rule("cs.editor-auto-run", "Auto execution", "label.package_import_security.rule.cs_editor_auto_run.title",
                    "label.package_import_security.rule.cs_editor_auto_run.desc",
                    PackageSecuritySeverity.Warning,
                    @"\[\s*(?:InitializeOnLoad|InitializeOnLoadMethod|DidReloadScripts|InitializeOnEnterPlayMode)\b",
                    CSharp),
                Rule("cs.long-base64-string", "Obfuscation", "label.package_import_security.rule.cs_long_base64_string.title",
                    "label.package_import_security.rule.cs_long_base64_string.desc",
                    PackageSecuritySeverity.Warning,
                    @"[A-Za-z0-9+/]{120,}={0,2}",
                    Scripts)
            };
        }

        private static List<PackageSecurityRule> BuildBinaryRules()
        {
            return new List<PackageSecurityRule>
            {
                Rule("bin.shell-tool", "Execution", "label.package_import_security.rule.bin_shell_tool.title",
                    "label.package_import_security.rule.bin_shell_tool.desc",
                    PackageSecuritySeverity.Critical,
                    @"(?i)\b(?:powershell(?:\.exe)?|pwsh(?:\.exe)?|cmd\.exe|/bin/(?:ba)?sh|osascript|mshta|certutil|bitsadmin|rundll32|regsvr32)\b"),
                Rule("bin.dangerous-native-api", "Native code", "label.package_import_security.rule.bin_dangerous_native_api.title",
                    "label.package_import_security.rule.bin_dangerous_native_api.desc",
                    PackageSecuritySeverity.Critical,
                    @"(?i)\b(?:WriteProcessMemory|CreateRemoteThread|VirtualAllocEx|LoadLibraryA|LoadLibraryW|GetProcAddress|SetWindowsHookEx|GetAsyncKeyState|NtCreateThreadEx|RtlCreateUserThread)\b"),
                Rule("bin.anti-security", "Defense evasion", "label.package_import_security.rule.bin_anti_security.title",
                    "label.package_import_security.rule.bin_anti_security.desc",
                    PackageSecuritySeverity.Critical,
                    @"(?i)\b(?:AmsiScanBuffer|amsi\.dll|DisableAntiSpyware|MsMpEng)\b"),
                Rule("bin.persistence", "Persistence", "label.package_import_security.rule.bin_persistence.title",
                    "label.package_import_security.rule.bin_persistence.desc",
                    PackageSecuritySeverity.High,
                    @"(?i)(?:CurrentVersion\\+Run(?:Once)?|\bschtasks\b|\breg\s+add\b|\.StartUp\b)"),
                Rule("bin.dynamic-assembly", "Code loading", "label.package_import_security.rule.bin_dynamic_assembly.title",
                    "label.package_import_security.rule.bin_dynamic_assembly.desc",
                    PackageSecuritySeverity.High,
                    @"(?i)\b(?:Assembly\.Load(?:File|From)?|FromBase64String|Reflection\.Emit)\b"),
                Rule("bin.network-upload", "Network", "label.package_import_security.rule.bin_network_upload.title",
                    "label.package_import_security.rule.bin_network_upload.desc",
                    PackageSecuritySeverity.High,
                    @"(?i)\b(?:UploadFile|UploadData|UploadString|DownloadString|DownloadData|WebClient|HttpClient)\b")
            };
        }

        private static PackageSecurityRule Rule(string id, string category, string title, string description,
            PackageSecuritySeverity severity, string pattern, params string[] extensions)
        {
            var options = RegexOptions.CultureInvariant;
            if (!pattern.StartsWith("(?i)", StringComparison.Ordinal)) options |= RegexOptions.IgnoreCase;
            return new PackageSecurityRule(id, category, title, description, severity,
                new Regex(pattern, options, MatchTimeout), extensions);
        }

        private static List<PackageSecurityRule> LoadCustomRules(string? projectRoot, bool binary)
        {
            var result = new List<PackageSecurityRule>();
            try
            {
                var root = !string.IsNullOrEmpty(projectRoot)
                    ? projectRoot!
                    : Path.GetDirectoryName(Application.dataPath) ?? string.Empty;
                if (string.IsNullOrEmpty(root)) return result;
                var path = Path.Combine(root, CustomRulesRelativePath);
                if (!File.Exists(path)) return result;

                var file = JsonUtility.FromJson<CustomRuleFile>(File.ReadAllText(path));
                if (file?.rules == null) return result;
                foreach (var custom in file.rules)
                {
                    if (custom == null || string.IsNullOrWhiteSpace(custom.pattern)) continue;
                    var severity = Enum.TryParse<PackageSecuritySeverity>(custom.severity, true, out var parsed)
                        ? parsed
                        : PackageSecuritySeverity.Warning;
                    var options = RegexOptions.CultureInvariant;
                    if (custom.ignoreCase) options |= RegexOptions.IgnoreCase;
                    try
                    {
                        var rule = new PackageSecurityRule(
                            string.IsNullOrWhiteSpace(custom.id) ? "custom.rule" : custom.id,
                            string.IsNullOrWhiteSpace(custom.category) ? "Custom" : custom.category,
                            string.IsNullOrWhiteSpace(custom.title) ? custom.id : custom.title,
                            custom.description ?? string.Empty,
                            severity,
                            new Regex(custom.pattern, options, MatchTimeout),
                            custom.extensions ?? Array.Empty<string>());
                        var appliesToBinary = ContainsIgnoreCase(rule.Extensions, ".dll") ||
                                              ContainsIgnoreCase(rule.Extensions, ".exe") ||
                                              ContainsIgnoreCase(rule.Extensions, ".so") ||
                                              ContainsIgnoreCase(rule.Extensions, ".dylib");
                        if (appliesToBinary == binary) result.Add(rule);
                    }
                    catch (ArgumentException)
                    {
                        // Ignore a malformed custom rule instead of breaking the whole scan.
                    }
                }
            }
            catch (Exception)
            {
                // A missing or broken custom rule file must never block package import scanning.
            }

            return result;
        }

        [Serializable]
        private sealed class CustomRuleFile
        {
            public CustomRule[] rules = Array.Empty<CustomRule>();
        }

        [Serializable]
        private sealed class CustomRule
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
    }
}
#endif
