using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Threading;
using Cysharp.Threading.Tasks;
using io.github.ykysnk.utils;
using UnityEditor;
using UnityEditor.PackageManager;
using UnityEngine;
using Progress = UnityEditor.Progress;

namespace io.github.ykysnk.ykyToolkit.Editor
{
    internal enum ProjectAssetCategory
    {
        Scripts = 0,
        Prefabs = 1,
        Materials = 2,
        Textures = 3,
        Models = 4,
        Animations = 5,
        Scenes = 6,
        Shaders = 7,
        Audio = 8,
        Fonts = 9,
        Other = 10
    }

    /// <summary>One file or folder entry in the project asset scan rankings.</summary>
    internal sealed class ProjectAssetRankRow
    {
        internal string Path = string.Empty;
        internal string Name = string.Empty;
        internal string FullPath = string.Empty;
        internal long SizeBytes;
        internal bool IsFolder;
    }

    internal sealed class ProjectAssetScanResult
    {
        internal const int CategoryCount = 11;

        internal bool Cancelled { get; set; }
        internal double ElapsedSeconds { get; set; }

        // Assets/ source, measured separately from Packages/.
        internal int AssetFiles { get; set; }
        internal long AssetBytes { get; set; }
        internal int[] CategoryFileCounts { get; } = new int[CategoryCount];
        internal long[] CategoryBytes { get; } = new long[CategoryCount];
        internal List<ProjectAssetRankRow> LargestAssetFiles { get; } = new();
        internal List<ProjectAssetRankRow> LargestAssetFolders { get; } = new();

        // Packages/ source (embedded packages and resolved registry packages), measured separately from Assets/.
        internal int PackageFiles { get; set; }
        internal long PackageBytes { get; set; }
        internal int[] PackageCategoryFileCounts { get; } = new int[CategoryCount];
        internal long[] PackageCategoryBytes { get; } = new long[CategoryCount];
        internal List<ProjectAssetRankRow> LargestPackageFiles { get; } = new();
        internal List<ProjectAssetRankRow> LargestPackageFolders { get; } = new();
    }

    /// <summary>
    ///     Counts project assets by category and measures file and folder sizes. Assets/ and Packages/ are scanned and
    ///     reported separately. The disk work runs on a below-normal-priority background thread in small batches behind
    ///     a cancelable progress bar so the editor stays responsive, and skips unreadable files instead of failing.
    ///     Unity .meta files are not counted.
    /// </summary>
    internal sealed class ProjectAssetScanner
    {
        private const int MaxLargestFiles = 20;
        private const int MaxLargestFolders = 15;
        private const int BatchSize = 256;

        private readonly Dictionary<string, string> _packageRoots = new(StringComparer.OrdinalIgnoreCase);
        private string _progressTitle = "Performance Diagnostics - Project Asset Scan";
        private int _progressId = -1;
        private CancellationTokenSource? _cancelSource;
        private double _nextProgressTime;
        private bool _cancelled;

        internal async UniTask<ProjectAssetScanResult> ScanAsync(CancellationToken cancellationToken = default)
        {
            var result = new ProjectAssetScanResult();
            _progressTitle = PerformanceText.L("label.performance.progress.project.title",
                "Performance Diagnostics - Project Asset Scan");
            _nextProgressTime = 0.0;
            _cancelled = false;
            _progressId = Progress.Start(_progressTitle,
                PerformanceText.L("label.performance.progress.project.preparing", "Preparing asset list..."),
                Progress.Options.Managed);
            _cancelSource = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            var token = _cancelSource.Token;
            if (_progressId >= 0)
            {
                Progress.RegisterCancelCallback(_progressId, () =>
                {
                    if (_cancelSource == null || EditorApplication.isCompiling || EditorApplication.isUpdating)
                        return false;
                    _cancelSource.Cancel();
                    return true;
                });
            }

            _packageRoots.Clear();

            var watch = Stopwatch.StartNew();
            var failed = false;
            try
            {
                var assetPaths = new List<string>();
                var packagePaths = new List<string>();
                CollectAssetPaths(assetPaths, packagePaths);
                LoadPackageRoots();

                var total = assetPaths.Count + packagePaths.Count;
                ReportProgress(
                    PerformanceText.L("label.performance.progress.project.preparing", "Preparing asset list..."),
                    0f, true);
                token.ThrowIfCancellationRequested();

                var projectRoot = GetProjectRoot();
                var separator = Path.DirectorySeparatorChar;
                var assetFolderSizes = new Dictionary<string, long>(StringComparer.OrdinalIgnoreCase);
                var packageFolderSizes = new Dictionary<string, long>(StringComparer.OrdinalIgnoreCase);
                var scanPaths = new List<string>(total);
                scanPaths.AddRange(assetPaths);
                scanPaths.AddRange(packagePaths);

                for (var batchStart = 0; batchStart < scanPaths.Count && !_cancelled; batchStart += BatchSize)
                {
                    token.ThrowIfCancellationRequested();
                    var batchEnd = Math.Min(batchStart + BatchSize, scanPaths.Count);
                    var start = batchStart;
                    var end = batchEnd;
                    await Util.RunOnBackgroundThread(() =>
                    {
                        for (var i = start; i < end; i++)
                        {
                            token.ThrowIfCancellationRequested();
                            ScanPath(scanPaths[i], projectRoot, separator, result, assetFolderSizes,
                                packageFolderSizes);
                        }
                        return true;
                    }, token);

                    var lastPath = scanPaths[batchEnd - 1];
                    ReportProgress(
                        PerformanceText.Lf("label.performance.progress.project", "Scanning: {0}", lastPath),
                        total > 0 ? (float)batchEnd / total : 1f);
                }

                if (token.IsCancellationRequested) _cancelled = true;
                result.Cancelled = _cancelled;

                if (!result.Cancelled)
                {
                    await Util.RunOnBackgroundThread(() =>
                    {
                        BuildFolderRows(assetFolderSizes, "Assets", projectRoot, separator, result.LargestAssetFolders);
                        BuildFolderRows(packageFolderSizes, "Packages", projectRoot, separator,
                            result.LargestPackageFolders);
                        return true;
                    });
                }
            }
            catch (OperationCanceledException)
            {
                _cancelled = true;
                result.Cancelled = true;
            }
            catch (Exception e)
            {
                failed = true;
                Utils.LogError(nameof(ProjectAssetScanner), $"Project asset scan failed: {e}");
                result.Cancelled = true;
            }
            finally
            {
                FinishProgress(failed
                    ? Progress.Status.Failed
                    : result.Cancelled || _cancelled
                        ? Progress.Status.Canceled
                        : Progress.Status.Succeeded);
                if (_cancelSource != null)
                {
                    _cancelSource.Dispose();
                    _cancelSource = null;
                }

                watch.Stop();
                result.ElapsedSeconds = watch.Elapsed.TotalSeconds;
            }

            return result;
        }

        private void ScanPath(string path, string projectRoot, char separator, ProjectAssetScanResult result,
            Dictionary<string, long> assetFolderSizes, Dictionary<string, long> packageFolderSizes)
        {
            if (path.EndsWith(".meta", StringComparison.OrdinalIgnoreCase)) return;
            var isPackage = path.StartsWith("Packages/", StringComparison.Ordinal);
            var fullPath = GetFullPath(path, projectRoot, separator);

            long size;
            try
            {
                var info = new FileInfo(fullPath);
                if (!info.Exists) return;
                size = info.Length;
            }
            catch (Exception)
            {
                return;
            }

            var category = Categorize(path);
            if (isPackage)
            {
                result.PackageFiles++;
                result.PackageBytes += size;
                result.PackageCategoryFileCounts[(int)category]++;
                result.PackageCategoryBytes[(int)category] += size;
                InsertLargestFile(result.LargestPackageFiles, path, size, fullPath);
                AccumulateFolderSizes(packageFolderSizes, path, size);
            }
            else
            {
                result.AssetFiles++;
                result.AssetBytes += size;
                result.CategoryFileCounts[(int)category]++;
                result.CategoryBytes[(int)category] += size;
                InsertLargestFile(result.LargestAssetFiles, path, size, fullPath);
                AccumulateFolderSizes(assetFolderSizes, path, size);
            }
        }

        private static void CollectAssetPaths(List<string> assetPaths, List<string> packagePaths)
        {
            string[] allPaths = Array.Empty<string>();
            try
            {
                allPaths = AssetDatabase.GetAllAssetPaths();
            }
            catch (Exception e)
            {
                Utils.LogWarning(nameof(ProjectAssetScanner), $"Could not list project assets: {e.Message}");
            }

            foreach (var path in allPaths)
            {
                if (string.IsNullOrEmpty(path)) continue;
                if (path.StartsWith("Assets/", StringComparison.Ordinal)) assetPaths.Add(path);
                else if (path.StartsWith("Packages/", StringComparison.Ordinal)) packagePaths.Add(path);
            }

            // Fallback for an editor whose AssetDatabase has not finished warming up yet.
            if (assetPaths.Count == 0) CollectAssetPathsFromDisk(assetPaths, Application.dataPath, "Assets");
            if (packagePaths.Count == 0)
                CollectAssetPathsFromDisk(packagePaths, Path.Combine(GetProjectRoot(), "Packages"), "Packages");
        }

        private static void CollectAssetPathsFromDisk(List<string> targetPaths, string rootFolder, string assetPrefix)
        {
            try
            {
                if (!Directory.Exists(rootFolder)) return;

                var normalizedRoot = rootFolder.TrimEnd('\\', '/');
                var separator = Path.DirectorySeparatorChar;
                var stack = new Stack<string>();
                stack.Push(normalizedRoot);

                while (stack.Count > 0)
                {
                    var directory = stack.Pop();

                    string[] files;
                    try
                    {
                        files = Directory.GetFiles(directory);
                    }
                    catch (Exception)
                    {
                        files = Array.Empty<string>();
                    }

                    foreach (var file in files)
                    {
                        if (file.EndsWith(".meta", StringComparison.OrdinalIgnoreCase)) continue;
                        if (file.Length <= normalizedRoot.Length) continue;
                        var relative = file.Substring(normalizedRoot.Length).TrimStart(separator, '/')
                            .Replace(separator, '/');
                        if (relative.Length > 0) targetPaths.Add(assetPrefix + "/" + relative);
                    }

                    string[] subDirectories;
                    try
                    {
                        subDirectories = Directory.GetDirectories(directory);
                    }
                    catch (Exception)
                    {
                        subDirectories = Array.Empty<string>();
                    }

                    foreach (var subDirectory in subDirectories) stack.Push(subDirectory);
                }
            }
            catch (Exception e)
            {
                Utils.LogWarning(nameof(ProjectAssetScanner), $"Could not enumerate '{rootFolder}': {e.Message}");
            }
        }

        private void LoadPackageRoots()
        {
            try
            {
                var packages = UnityEditor.PackageManager.PackageInfo.GetAllRegisteredPackages();
                if (packages == null) return;

                foreach (var package in packages)
                {
                    if (package == null) continue;
                    var name = package.name;
                    var resolvedPath = package.resolvedPath;
                    if (string.IsNullOrEmpty(name) || string.IsNullOrEmpty(resolvedPath)) continue;
                    _packageRoots[name] = resolvedPath;
                }
            }
            catch (Exception e)
            {
                Utils.LogWarning(nameof(ProjectAssetScanner), $"Could not resolve package folders: {e.Message}");
            }
        }

        private string GetFullPath(string assetPath, string projectRoot, char separator)
        {
            if (!assetPath.StartsWith("Packages/", StringComparison.Ordinal))
                return Path.Combine(projectRoot, assetPath.Replace('/', separator));

            var rest = assetPath.Substring("Packages/".Length);
            var slash = rest.IndexOf('/');
            var packageName = slash > 0 ? rest.Substring(0, slash) : rest;
            var relative = slash > 0 && slash + 1 < rest.Length ? rest.Substring(slash + 1) : string.Empty;

            if (_packageRoots.TryGetValue(packageName, out var root) && !string.IsNullOrEmpty(root))
            {
                return relative.Length > 0
                    ? Path.Combine(root, relative.Replace('/', separator))
                    : root;
            }

            // Embedded packages live under the project's Packages folder even when not registered yet.
            return Path.Combine(projectRoot, assetPath.Replace('/', separator));
        }

        private static void InsertLargestFile(List<ProjectAssetRankRow> list, string path, long size,
            string fullPath)
        {
            var index = 0;
            while (index < list.Count && list[index].SizeBytes >= size) index++;
            if (index >= MaxLargestFiles) return;

            list.Insert(index, new ProjectAssetRankRow
            {
                Path = path,
                Name = GetLeafName(path),
                FullPath = fullPath,
                SizeBytes = size,
                IsFolder = false
            });

            if (list.Count > MaxLargestFiles) list.RemoveAt(list.Count - 1);
        }

        private static void AccumulateFolderSizes(Dictionary<string, long> folderSizes, string assetPath, long size)
        {
            var slash = assetPath.LastIndexOf('/');
            while (slash > 0)
            {
                var directory = assetPath.Substring(0, slash);
                folderSizes.TryGetValue(directory, out var current);
                folderSizes[directory] = current + size;
                slash = directory.LastIndexOf('/');
            }
        }

        private void BuildFolderRows(Dictionary<string, long> folderSizes, string rootToSkip, string projectRoot,
            char separator, List<ProjectAssetRankRow> target)
        {
            var folders = new List<ProjectAssetRankRow>();
            foreach (var pair in folderSizes)
            {
                if (string.Equals(pair.Key, rootToSkip, StringComparison.OrdinalIgnoreCase)) continue;
                folders.Add(new ProjectAssetRankRow
                {
                    Path = pair.Key,
                    Name = GetLeafName(pair.Key),
                    FullPath = GetFullPath(pair.Key, projectRoot, separator),
                    SizeBytes = pair.Value,
                    IsFolder = true
                });
            }

            folders.Sort((a, b) =>
            {
                var bySize = b.SizeBytes.CompareTo(a.SizeBytes);
                if (bySize != 0) return bySize;
                return string.Compare(a.Path, b.Path, StringComparison.OrdinalIgnoreCase);
            });

            for (var i = 0; i < folders.Count && i < MaxLargestFolders; i++) target.Add(folders[i]);
        }

        private static ProjectAssetCategory Categorize(string path)
        {
            var extension = Path.GetExtension(path).ToLowerInvariant();
            switch (extension)
            {
                case ".cs":
                    return ProjectAssetCategory.Scripts;
                case ".prefab":
                    return ProjectAssetCategory.Prefabs;
                case ".mat":
                    return ProjectAssetCategory.Materials;
                case ".png":
                case ".jpg":
                case ".jpeg":
                case ".tga":
                case ".psd":
                case ".exr":
                case ".tif":
                case ".tiff":
                case ".bmp":
                case ".gif":
                case ".hdr":
                    return ProjectAssetCategory.Textures;
                case ".fbx":
                case ".obj":
                case ".blend":
                case ".dae":
                case ".3ds":
                case ".dxf":
                case ".max":
                case ".ma":
                case ".mb":
                case ".lxo":
                    return ProjectAssetCategory.Models;
                case ".anim":
                case ".controller":
                case ".overridecontroller":
                case ".mask":
                case ".playable":
                    return ProjectAssetCategory.Animations;
                case ".unity":
                    return ProjectAssetCategory.Scenes;
                case ".shader":
                case ".cginc":
                case ".hlsl":
                case ".compute":
                case ".shadergraph":
                case ".shadersubgraph":
                    return ProjectAssetCategory.Shaders;
                case ".wav":
                case ".mp3":
                case ".ogg":
                case ".aif":
                case ".aiff":
                case ".flac":
                case ".mod":
                case ".it":
                case ".s3m":
                case ".xm":
                    return ProjectAssetCategory.Audio;
                case ".ttf":
                case ".otf":
                case ".fnt":
                    return ProjectAssetCategory.Fonts;
                default:
                    return ProjectAssetCategory.Other;
            }
        }

        private static string GetLeafName(string path)
        {
            var slash = path.LastIndexOf('/');
            return slash >= 0 && slash + 1 < path.Length ? path.Substring(slash + 1) : path;
        }

        private static string GetProjectRoot()
        {
            try
            {
                var root = Path.GetDirectoryName(Application.dataPath);
                if (!string.IsNullOrEmpty(root)) return root!;
            }
            catch (Exception)
            {
                // Fall back to the data folder below.
            }

            return Application.dataPath;
        }

        private void ReportProgress(string info, float progress, bool force = false)
        {
            if (_cancelled || _progressId < 0) return;

            var now = EditorApplication.timeSinceStartup;
            if (!force && now < _nextProgressTime) return;

            _nextProgressTime = now + 0.05;
            try
            {
                Progress.Report(_progressId, Mathf.Clamp01(progress), info);
            }
            catch (Exception)
            {
            }
        }

        private void FinishProgress(Progress.Status status)
        {
            var progressId = _progressId;
            _progressId = -1;
            if (progressId < 0) return;
            try
            {
                Progress.UnregisterCancelCallback(progressId);
            }
            catch (Exception)
            {
            }

            try
            {
                Progress.Finish(progressId, status);
            }
            catch (Exception)
            {
            }
        }
    }
}
