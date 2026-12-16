using System;
using System.Collections.Generic;
using System.IO;
using io.github.ykysnk.utils;
using UnityEditor;
using UnityEngine;

namespace io.github.ykysnk.ykyToolkit.Editor
{
    /// <summary>
    ///     Stores a folder's custom icon inside the folder itself: the texture is copied as <c>FolderIcon.&lt;ext&gt;</c>
    ///     next to a <c>FolderIcon.asset</c> (<see cref="FolderIconData" />) whose serialized texture reference keeps
    ///     the assignment with the project. Only these two files are used.
    /// </summary>
    [InitializeOnLoad]
    internal static class FolderIconStore
    {
        internal const string IconBaseName = "FolderIcon";
        internal const string ConfigFileName = "FolderIcon.asset";
        private const string ImageExtensions = ".png,.jpg,.jpeg,.tga,.bmp,.psd";
        private static readonly string[] ImageExtensionList = ImageExtensions.Split(',');

        private static readonly Dictionary<string, Texture2D?> IconsByFolderGuid = new();
        private static readonly Dictionary<int, string> FolderGuidByInstanceId = new();

        static FolderIconStore()
        {
            EditorApplication.projectChanged += Invalidate;
        }

        internal static string? GetExplicitIconGuid(string folderGuid)
        {
            if (string.IsNullOrEmpty(folderGuid)) return null;

            var folderPath = AssetDatabase.GUIDToAssetPath(folderGuid);
            if (string.IsNullOrEmpty(folderPath) || !AssetDatabase.IsValidFolder(folderPath)) return null;

            var configIcon = LoadConfigIcon(folderPath);
            if (configIcon == null) return null;
            var iconGuid = AssetDatabase.AssetPathToGUID(AssetDatabase.GetAssetPath(configIcon));
            return string.IsNullOrEmpty(iconGuid) ? null : iconGuid;
        }

        internal static Texture2D? GetIcon(string folderGuid)
        {
            if (string.IsNullOrEmpty(folderGuid)) return null;
            if (IconsByFolderGuid.TryGetValue(folderGuid, out var cached)) return cached;

            var folderPath = AssetDatabase.GUIDToAssetPath(folderGuid);
            var icon = AssetDatabase.IsValidFolder(folderPath) ? LoadConfigIcon(folderPath) : null;
            IconsByFolderGuid[folderGuid] = icon;
            return icon;
        }

        internal static Texture2D? GetIconForInstance(int instanceId)
        {
            if (instanceId <= 0) return null;
            if (!FolderGuidByInstanceId.TryGetValue(instanceId, out var guid))
            {
                var path = AssetDatabase.GetAssetPath(instanceId);
                guid = string.IsNullOrEmpty(path) ? "" : AssetDatabase.AssetPathToGUID(path);
                FolderGuidByInstanceId[instanceId] = guid;
            }

            return string.IsNullOrEmpty(guid) ? null : GetIcon(guid);
        }

        /// <summary>
        ///     Copies <paramref name="icon" /> into the folder as <c>FolderIcon.&lt;ext&gt;</c> and updates
        ///     <c>FolderIcon.asset</c> so the folder's serialized reference points to the copied texture.
        /// </summary>
        internal static bool SetIcon(string folderPath, Texture2D? icon)
        {
            if (string.IsNullOrEmpty(folderPath) || !AssetDatabase.IsValidFolder(folderPath) || icon == null)
                return false;

            var sourcePath = AssetDatabase.GetAssetPath(icon);
            if (string.IsNullOrEmpty(sourcePath)) return false;

            var targetPath = CopyTextureIntoFolder(folderPath, sourcePath);
            if (string.IsNullOrEmpty(targetPath)) return false;
            var copiedPath = targetPath!;

            AssetDatabase.ImportAsset(copiedPath, ImportAssetOptions.ForceUpdate);
            var copied = AssetDatabase.LoadAssetAtPath<Texture2D>(copiedPath);
            if (copied == null)
            {
                Utils.LogWarning(nameof(FolderIconStore), $"Failed to load copied folder icon at {copiedPath}.");
                return false;
            }

            var configPath = folderPath + "/" + ConfigFileName;
            var config = AssetDatabase.LoadAssetAtPath<FolderIconData>(configPath);
            if (config == null)
            {
                if (AssetDatabase.LoadMainAssetAtPath(configPath) != null)
                {
                    Utils.LogWarning(nameof(FolderIconStore),
                        $"Cannot create {configPath}: another asset already uses that path.");
                    return false;
                }

                config = ScriptableObject.CreateInstance<FolderIconData>();
                config.icon = copied;
                AssetDatabase.CreateAsset(config, configPath);
            }
            else
            {
                config.icon = copied;
                EditorUtility.SetDirty(config);
            }

            AssetDatabase.SaveAssets();
            Invalidate();
            return true;
        }

        /// <summary>
        ///     Copies an image file from outside (or inside) the project into the folder as
        ///     <c>FolderIcon.&lt;ext&gt;</c> and returns the imported texture. The caller can then link it with
        ///     <see cref="SetIcon" />.
        /// </summary>
        internal static Texture2D? ImportExternalIcon(string folderPath, string sourceFilePath)
        {
            if (string.IsNullOrEmpty(folderPath) || !AssetDatabase.IsValidFolder(folderPath) ||
                string.IsNullOrEmpty(sourceFilePath) || !File.Exists(sourceFilePath))
                return null;

            var extension = Path.GetExtension(sourceFilePath).ToLowerInvariant();
            if (string.IsNullOrEmpty(extension) || Array.IndexOf(ImageExtensionList, extension) < 0)
                return null;

            var targetAssetPath = folderPath + "/" + IconBaseName + extension;
            var targetFullPath = ToFullPath(targetAssetPath);
            var sourceFullPath = Path.GetFullPath(sourceFilePath);
            try
            {
                if (!string.Equals(sourceFullPath, Path.GetFullPath(targetFullPath),
                        StringComparison.OrdinalIgnoreCase))
                {
                    DeleteOtherFolderIconTextures(folderPath, targetAssetPath);
                    File.Copy(sourceFullPath, targetFullPath, true);
                }
            }
            catch (Exception e)
            {
                Utils.LogError(nameof(FolderIconStore),
                    $"Failed to copy external folder icon {sourceFilePath}: {e.Message}");
                return null;
            }

            AssetDatabase.ImportAsset(targetAssetPath, ImportAssetOptions.ForceUpdate);
            return AssetDatabase.LoadAssetAtPath<Texture2D>(targetAssetPath);
        }

        internal static void ClearIcon(string folderPath)
        {
            if (string.IsNullOrEmpty(folderPath)) return;

            var configPath = folderPath + "/" + ConfigFileName;
            if (AssetDatabase.LoadMainAssetAtPath(configPath) != null)
                AssetDatabase.DeleteAsset(configPath);
            DeleteFolderIconFiles(folderPath);

            AssetDatabase.SaveAssets();
            Invalidate();
        }

        internal static void Invalidate()
        {
            IconsByFolderGuid.Clear();
            FolderGuidByInstanceId.Clear();
            EditorApplication.RepaintProjectWindow();
        }

        private static Texture2D? LoadConfigIcon(string folderPath)
        {
            var config = AssetDatabase.LoadAssetAtPath<FolderIconData>(folderPath + "/" + ConfigFileName);
            return config != null ? config.icon : null;
        }

        private static string? CopyTextureIntoFolder(string folderPath, string sourceAssetPath)
        {
            var extension = Path.GetExtension(sourceAssetPath).ToLowerInvariant();
            if (string.IsNullOrEmpty(extension) || Array.IndexOf(ImageExtensionList, extension) < 0)
            {
                Utils.LogWarning(nameof(FolderIconStore),
                    $"Cannot copy {sourceAssetPath}: only texture image files are supported as folder icons.");
                return null;
            }

            var targetAssetPath = folderPath + "/" + IconBaseName + extension;
            var sourceFullPath = ToFullPath(sourceAssetPath);
            var targetFullPath = ToFullPath(targetAssetPath);

            try
            {
                if (string.Equals(Path.GetFullPath(sourceFullPath), Path.GetFullPath(targetFullPath),
                        StringComparison.OrdinalIgnoreCase))
                    return targetAssetPath;

                DeleteOtherFolderIconTextures(folderPath, targetAssetPath);
                if (!File.Exists(sourceFullPath))
                {
                    if (AssetDatabase.LoadMainAssetAtPath(targetAssetPath) != null)
                        AssetDatabase.DeleteAsset(targetAssetPath);
                    if (!AssetDatabase.CopyAsset(sourceAssetPath, targetAssetPath))
                    {
                        Utils.LogWarning(nameof(FolderIconStore),
                            $"Failed to copy texture asset {sourceAssetPath} to {targetAssetPath}.");
                        return null;
                    }
                }
                else
                {
                    File.Copy(sourceFullPath, targetFullPath, true);
                }
            }
            catch (Exception e)
            {
                Utils.LogError(nameof(FolderIconStore),
                    $"Failed to copy folder icon {sourceAssetPath} to {targetAssetPath}: {e.Message}");
                return null;
            }

            return targetAssetPath;
        }

        private static void DeleteOtherFolderIconTextures(string folderPath, string keepAssetPath)
        {
            var keepFullPath = ToFullPath(keepAssetPath);
            foreach (var file in GetDirectFolderIconFiles(folderPath))
            {
                if (string.Equals(Path.GetFullPath(file), Path.GetFullPath(keepFullPath),
                        StringComparison.Ordinal))
                    continue;
                var assetPath = folderPath + "/" + Path.GetFileName(file);
                AssetDatabase.DeleteAsset(assetPath);
            }
        }

        private static void DeleteFolderIconFiles(string folderPath)
        {
            foreach (var file in GetDirectFolderIconFiles(folderPath))
            {
                var assetPath = folderPath + "/" + Path.GetFileName(file);
                AssetDatabase.DeleteAsset(assetPath);
            }
        }

        private static IEnumerable<string> GetDirectFolderIconFiles(string folderPath)
        {
            var fullPath = ToFullPath(folderPath);
            if (!Directory.Exists(fullPath)) yield break;

            foreach (var file in Directory.GetFiles(fullPath))
            {
                var baseName = Path.GetFileNameWithoutExtension(file);
                var extension = Path.GetExtension(file).ToLowerInvariant();
                if (!string.Equals(baseName, IconBaseName, StringComparison.OrdinalIgnoreCase)) continue;
                if (Array.IndexOf(ImageExtensionList, extension) < 0) continue;
                yield return file;
            }
        }

        private static string ToFullPath(string assetPath)
        {
            var projectRoot = Directory.GetParent(Application.dataPath)?.FullName ?? "";
            return Path.Combine(projectRoot, assetPath.Replace('/', Path.DirectorySeparatorChar));
        }
    }
}
