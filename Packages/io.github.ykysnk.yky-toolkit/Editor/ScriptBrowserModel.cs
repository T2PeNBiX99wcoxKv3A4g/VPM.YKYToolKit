using System;
using System.Collections.Generic;
using UnityEditor;
using UnityEditor.Compilation;

namespace io.github.ykysnk.ykyToolkit.Editor
{
    /// <summary>Which project root a script belongs to. Assets and Packages stay clearly separated everywhere.</summary>
    internal enum ScriptBrowserSource
    {
        Assets,
        Packages
    }

    /// <summary>One parsed C# attribute, for example <c>[MenuItem("Tools/Foo")]</c>.</summary>
    internal sealed class ScriptBrowserAttributeInfo
    {
        internal ScriptBrowserAttributeInfo(string raw, string name, string arguments)
        {
            Raw = raw;
            Name = name;
            Arguments = arguments;
        }

        internal string Raw { get; }
        internal string Name { get; }
        internal string Arguments { get; }
    }

    /// <summary>One type declaration found in a script file.</summary>
    internal sealed class ScriptBrowserTypeInfo
    {
        internal string Name { get; set; } = string.Empty;
        internal string Keyword { get; set; } = "class";
        internal string Modifiers { get; set; } = string.Empty;
        internal bool IsStatic { get; set; }
        internal bool IsAbstract { get; set; }
        internal bool IsSealed { get; set; }
        internal bool IsPartial { get; set; }
        internal int LineNumber { get; set; }
        internal List<string> BaseTypes { get; } = new();
        internal List<ScriptBrowserAttributeInfo> Attributes { get; } = new();
        internal string Display { get; set; } = string.Empty;
    }

    /// <summary>One parsed method declaration.</summary>
    internal sealed class ScriptBrowserMethodInfo
    {
        internal string Name { get; set; } = string.Empty;
        internal string Modifiers { get; set; } = string.Empty;
        internal string ReturnType { get; set; } = string.Empty;
        internal bool IsPublicOrProtected { get; set; }
        internal int LineNumber { get; set; }
        internal List<ScriptBrowserAttributeInfo> Attributes { get; } = new();
    }

    /// <summary>A menu command attribute and the method that handles it.</summary>
    internal sealed class ScriptBrowserMenuCommand
    {
        internal ScriptBrowserMenuCommand(string path, string methodName)
        {
            Path = path;
            MethodName = methodName;
        }

        internal string Path { get; }
        internal string MethodName { get; }
    }

    /// <summary>One source file under Assets or Packages with parsed metadata and a generated summary.</summary>
    internal sealed class ScriptBrowserEntry
    {
        internal ScriptBrowserSource Source { get; set; } = ScriptBrowserSource.Assets;
        internal string FileName { get; set; } = string.Empty;
        internal string AssetPath { get; set; } = string.Empty;
        internal string FolderPath { get; set; } = string.Empty;
        internal string FullPath { get; set; } = string.Empty;
        internal string AssemblyName { get; set; } = string.Empty;

        /// <summary>Full asset folder path, which starts with <c>Assets/</c> or <c>Packages/</c>.</summary>
        internal string FolderDisplay => FolderPath;

        internal int LineCount { get; set; }
        internal bool IsSkipped { get; set; }
        internal string Kind { get; set; } = "Unknown";
        internal string KindBadge { get; set; } = "Unknown";
        internal string NamespaceDisplay { get; set; } = string.Empty;
        internal List<string> Usings { get; } = new();
        internal List<string> Defines { get; } = new();
        internal List<ScriptBrowserTypeInfo> Types { get; } = new();
        internal List<ScriptBrowserMethodInfo> PublicMethods { get; } = new();
        internal List<string> AllMethods { get; } = new();
        internal List<ScriptBrowserAttributeInfo> Attributes { get; } = new();
        internal HashSet<string> AttributeNameSet { get; } = new(StringComparer.Ordinal);
        internal List<string> MenuItems { get; } = new();
        internal List<ScriptBrowserMenuCommand> MenuCommands { get; } = new();
        internal List<string> CustomEditorTargets { get; } = new();
        internal string DocSummary { get; set; } = string.Empty;
        internal string Summary { get; set; } = string.Empty;
        internal string ShortSummary { get; set; } = string.Empty;
        internal string SearchHaystack { get; set; } = string.Empty;
        internal string? RawSource { get; set; }
        internal string? SearchMatchLine { get; set; }
        internal int SearchMatchLineNumber { get; set; }
    }

    /// <summary>One row of the aggregated folder tree. Assets and Packages have separate roots.</summary>
    internal sealed class ScriptBrowserFolderNode
    {
        internal ScriptBrowserFolderNode(ScriptBrowserSource source, string folderPath, string displayName, int depth)
        {
            Source = source;
            FolderPath = folderPath;
            DisplayName = displayName;
            Depth = depth;
        }

        internal ScriptBrowserSource Source { get; }
        internal string FolderPath { get; }
        internal string DisplayName { get; }
        internal int Depth { get; }
        internal int ScriptCount { get; set; }
        internal int TotalLines { get; set; }
        internal List<ScriptBrowserFolderNode> Children { get; } = new();
        internal bool IsCombined => FolderPath.Length == 0;
        internal bool IsRoot => FolderPath.Equals(Source == ScriptBrowserSource.Assets ? "Assets" : "Packages",
            StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>Result of one scan under Assets and Packages.</summary>
    internal sealed class ScriptBrowserScanResult
    {
        internal List<ScriptBrowserEntry> Entries { get; } = new();
        internal List<ScriptBrowserFolderNode> FolderRows { get; set; } = new();
        internal int FolderCount { get; set; }
        internal int TotalLines { get; set; }
        internal int SkippedCount { get; set; }
        internal bool Cancelled { get; set; }
        internal bool Failed { get; set; }
        internal int ScriptCount => Entries.Count;

        internal int AssetsScriptCount { get; set; }
        internal int PackagesScriptCount { get; set; }
        internal int AssetsFolderCount { get; set; }
        internal int PackagesFolderCount { get; set; }
        internal int AssetsTotalLines { get; set; }
        internal int PackagesTotalLines { get; set; }
    }

    /// <summary>
    ///     Last successful Script Browser scan. It lives outside the window so closing and reopening the window reuses
    ///     the parsed entries; a script compilation clears it so the next open rescans automatically.
    /// </summary>
    [InitializeOnLoad]
    internal static class ScriptBrowserCache
    {
        internal static ScriptBrowserScanResult? Result { get; private set; }
        internal static double ElapsedSeconds { get; private set; }

        static ScriptBrowserCache()
        {
            CompilationPipeline.compilationStarted += _ => Clear();
        }

        internal static void Store(ScriptBrowserScanResult result, double elapsedSeconds)
        {
            Result = result;
            ElapsedSeconds = elapsedSeconds;
        }

        internal static void Clear()
        {
            Result = null;
            ElapsedSeconds = 0.0;
        }
    }
}
