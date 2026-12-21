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
            PackageSecuritySeverity.Critical => "CRITICAL",
            PackageSecuritySeverity.High => "HIGH",
            PackageSecuritySeverity.Warning => "WARNING",
            _ => "INFO"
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
                Rule("cs.process-launch", "Execution", "Process launch",
                    "Code starts an external process (Process.Start / ProcessStartInfo).",
                    PackageSecuritySeverity.High,
                    @"\b(?:Process\s*\.\s*Start\s*\(|ProcessStartInfo\b|new\s+Process\s*\()", CSharp),
                Rule("shell-tool", "Execution", "Shell or living-off-the-land tool",
                    "Shell command or a known LOLBin tool name appears in script content.",
                    PackageSecuritySeverity.Critical,
                    @"\b(?:powershell(?:\.exe)?|pwsh(?:\.exe)?|cmd\.exe|/bin/(?:ba)?sh|osascript|wscript|cscript|mshta(?:\.exe)?|certutil(?:\.exe)?|bitsadmin(?:\.exe)?|rundll32(?:\.exe)?|regsvr32(?:\.exe)?)\b",
                    Scripts),
                Rule("cs.dynamic-assembly-load", "Code loading", "Dynamic assembly load",
                    "Code loads an assembly dynamically from a file or byte array.",
                    PackageSecuritySeverity.Critical,
                    @"\bAssembly\s*\.\s*(?:Load|LoadFile|LoadFrom|UnsafeLoadFrom)\b|\bAppDomain\s*\.\s*CurrentDomain\s*\.\s*Load\b|\bAssemblyLoadContext\b",
                    CSharp),
                Rule("cs.reflection-emit", "Code loading", "Runtime code compilation / emit",
                    "Code compiles or emits IL at runtime.",
                    PackageSecuritySeverity.High,
                    @"\bReflection\.Emit\b|\bCSharpCodeProvider\b|\bCodeDomProvider\b|\bMicrosoft\.CodeAnalysis\.CSharp\b|\bCSharpCompilation\b",
                    CSharp),
                Rule("cs.native-import", "Native code", "P/Invoke import",
                    "Code declares a native P/Invoke import. Review the imported native library and API.",
                    PackageSecuritySeverity.Warning,
                    @"\bDllImport\s*\(", CSharp),
                Rule("cs.dangerous-native-api", "Native code", "Dangerous native API",
                    "Code references APIs commonly used for process injection, memory patching or credential/key capture.",
                    PackageSecuritySeverity.Critical,
                    @"\b(?:CreateProcess|ShellExecute|WinExec|LoadLibrary|GetProcAddress|VirtualAlloc|VirtualProtect|WriteProcessMemory|CreateRemoteThread|OpenProcess|SetWindowsHookEx|GetAsyncKeyState|keybd_event|SendInput|NtCreateThreadEx|RtlCreateUserThread)\b",
                    Scripts),
                Rule("persistence-command", "Persistence", "Persistence command or registry run key",
                    "Code contains a persistence mechanism (registry Run key, scheduled task, service or startup folder).",
                    PackageSecuritySeverity.High,
                    @"(?:CurrentVersion\\+Run(?:Once)?|SpecialFolder\.Startup|StartupFolder|New-Service|\bschtasks\b|\breg\s+add\b|\bsc\s+create\b|\bWMI\b.{0,80}\bEventConsumer\b)",
                    Scripts),
                Rule("cs.registry-access", "Persistence", "Direct registry access",
                    "Code accesses the Windows registry directly.",
                    PackageSecuritySeverity.Warning,
                    @"\bMicrosoft\.Win32\b|\bRegistryKey\b|\bRegistry\s*\.\s*(?:CurrentUser|LocalMachine|ClassesRoot)\b|\bHKEY_(?:CURRENT_USER|LOCAL_MACHINE|CLASSES_ROOT)\b",
                    Scripts),
                Rule("cs.base64-decode", "Obfuscation", "Base64 decoding",
                    "Code decodes Base64 data, often used to hide a payload.",
                    PackageSecuritySeverity.High,
                    @"\bConvert\s*\.\s*FromBase64String\b|\bFromBase64Transform\b",
                    Scripts),
                Rule("cs.obfuscated-bytes", "Obfuscation", "Obfuscated byte array",
                    "Code contains a long escaped or numeric byte sequence.",
                    PackageSecuritySeverity.High,
                    @"(?:\\x[0-9a-fA-F]{2}){12,}|(?:0x[0-9a-fA-F]{2}\s*,\s*){20,}",
                    CSharp),
                Rule("cs.network-client", "Network", "Network client usage",
                    "Code can make outbound network connections.",
                    PackageSecuritySeverity.Warning,
                    @"\b(?:HttpClient|WebClient|WebRequest|HttpWebRequest|TcpClient|UdpClient|Socket)\b|\bUnityWebRequest\b",
                    Scripts),
                Rule("cs.network-upload", "Network", "Network upload or POST",
                    "Code uploads or posts data over the network.",
                    PackageSecuritySeverity.High,
                    @"\b(?:UploadFile|UploadData|UploadString|UploadValues|PutAsync|PostAsync|SendAsync|DownloadString|DownloadData|DownloadFile)\b",
                    Scripts),
                Rule("cs.credential-access", "Credentials", "Credential or secret access",
                    "Code references browser credentials, tokens, private keys or wallet files.",
                    PackageSecuritySeverity.High,
                    @"(?:Login Data|Local State|leveldb|AuthCookie|id_rsa|wallet\.dat|Cookies\b|ProtectedData\b|Discord.{0,30}(?:token|Token)|(?:TOKEN|SECRET|PASSWORD|API[_-]?KEY)\b.{0,40}Environment\.GetEnvironmentVariable|Environment\.GetEnvironmentVariable.{0,40}(?:TOKEN|SECRET|PASSWORD|API[_-]?KEY))",
                    Scripts),
                Rule("cs.anti-security", "Defense evasion", "Security tool tampering",
                    "Code references AMSI, Windows Defender or event tracing tampering.",
                    PackageSecuritySeverity.Critical,
                    @"\b(?:AmsiScanBuffer|amsi\.dll|DisableAntiSpyware|Windows\s+Defender|MsMpEng|EventTracing|EtwEventWrite)\b",
                    Scripts),
                Rule("cs.editor-auto-run", "Auto execution", "Runs automatically in the editor",
                    "Code runs automatically on editor load or script reload/prefab/play mode changes.",
                    PackageSecuritySeverity.Warning,
                    @"\[\s*(?:InitializeOnLoad|InitializeOnLoadMethod|DidReloadScripts|InitializeOnEnterPlayMode)\b",
                    CSharp),
                Rule("cs.long-base64-string", "Obfuscation", "Long encoded string",
                    "Script contains a long Base64-like literal.",
                    PackageSecuritySeverity.Warning,
                    @"[A-Za-z0-9+/]{120,}={0,2}",
                    Scripts)
            };
        }

        private static List<PackageSecurityRule> BuildBinaryRules()
        {
            return new List<PackageSecurityRule>
            {
                Rule("bin.shell-tool", "Execution", "Shell command inside binary",
                    "Compiled file contains a shell or LOLBin command string.",
                    PackageSecuritySeverity.Critical,
                    @"(?i)\b(?:powershell(?:\.exe)?|pwsh(?:\.exe)?|cmd\.exe|/bin/(?:ba)?sh|osascript|mshta|certutil|bitsadmin|rundll32|regsvr32)\b"),
                Rule("bin.dangerous-native-api", "Native code", "Dangerous native API inside binary",
                    "Compiled file references process injection, memory patching or key capture APIs.",
                    PackageSecuritySeverity.Critical,
                    @"(?i)\b(?:WriteProcessMemory|CreateRemoteThread|VirtualAllocEx|LoadLibraryA|LoadLibraryW|GetProcAddress|SetWindowsHookEx|GetAsyncKeyState|NtCreateThreadEx|RtlCreateUserThread)\b"),
                Rule("bin.anti-security", "Defense evasion", "Security tool tampering inside binary",
                    "Compiled file references AMSI or security tool internals.",
                    PackageSecuritySeverity.Critical,
                    @"(?i)\b(?:AmsiScanBuffer|amsi\.dll|DisableAntiSpyware|MsMpEng)\b"),
                Rule("bin.persistence", "Persistence", "Persistence string inside binary",
                    "Compiled file contains a registry run key or scheduled task command.",
                    PackageSecuritySeverity.High,
                    @"(?i)(?:CurrentVersion\\+Run(?:Once)?|\bschtasks\b|\breg\s+add\b|\.StartUp\b)"),
                Rule("bin.dynamic-assembly", "Code loading", "Dynamic code loading inside binary",
                    "Compiled file references dynamic assembly loading or Base64 decoding.",
                    PackageSecuritySeverity.High,
                    @"(?i)\b(?:Assembly\.Load(?:File|From)?|FromBase64String|Reflection\.Emit)\b"),
                Rule("bin.network-upload", "Network", "Network upload inside binary",
                    "Compiled file contains network upload or download APIs.",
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
