#if YKYTOOLKIT_VRC_AVATARS
using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Text;
using io.github.ykysnk.utils;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace io.github.ykysnk.ykyToolkit.Editor
{
    internal static partial class AvatarUploadThumbnailUtility
    {
        private static bool EnsureThumbnailsFolder()
        {
            try
            {
                EnsureFolderPath(AvatarUploadRegistry.FolderPath);
                EnsureFolderPath(AvatarUploadRegistry.ThumbnailsFolderPath);
                if (AssetDatabase.IsValidFolder(AvatarUploadRegistry.ThumbnailsFolderPath)) return true;

                Directory.CreateDirectory(Path.GetFullPath(AvatarUploadRegistry.ThumbnailsFolderPath));
                AssetDatabase.Refresh();
                return AssetDatabase.IsValidFolder(AvatarUploadRegistry.ThumbnailsFolderPath);
            }
            catch (Exception exception)
            {
                Utils.LogError(nameof(AvatarUploadThumbnailUtility), $"Could not create the thumbnails folder: {exception.Message}");
                return false;
            }
        }

        private static void EnsureFolderPath(string assetFolderPath)
        {
            if (string.IsNullOrEmpty(assetFolderPath)) return;
            if (AssetDatabase.IsValidFolder(assetFolderPath)) return;

            var parent = Path.GetDirectoryName(assetFolderPath)?.Replace('\\', '/') ?? string.Empty;
            if (parent.Length > 0 && !string.Equals(parent, assetFolderPath, StringComparison.OrdinalIgnoreCase))
                EnsureFolderPath(parent);

            if (parent.Length == 0) return;
            var folderName = Path.GetFileName(assetFolderPath);
            if (string.IsNullOrEmpty(folderName)) return;

            var guid = AssetDatabase.CreateFolder(parent, folderName);
            if (string.IsNullOrEmpty(guid) && !AssetDatabase.IsValidFolder(assetFolderPath))
            {
                Directory.CreateDirectory(Path.GetFullPath(assetFolderPath));
                AssetDatabase.Refresh();
            }
        }

        private static bool IsInsideThumbnailsFolder(string assetPath)
        {
            if (string.IsNullOrEmpty(assetPath)) return false;
            var folderPrefix = AvatarUploadRegistry.ThumbnailsFolderPath.TrimEnd('/') + "/";
            return assetPath.StartsWith(folderPrefix, StringComparison.OrdinalIgnoreCase);
        }

        private static bool IsSupportedImageFile(string filePath)
        {
            var extension = (Path.GetExtension(filePath) ?? string.Empty).ToLowerInvariant();
            return extension == ".png" || extension == ".jpg" || extension == ".jpeg";
        }

        private static string SanitizeFileNamePart(string? raw, string fallback)
        {
            var text = (raw ?? string.Empty).Trim();
            if (text.Length == 0) return fallback;
            var invalidChars = Path.GetInvalidFileNameChars();
            var builder = new StringBuilder(text.Length);
            foreach (var character in text)
            {
                if (char.IsWhiteSpace(character) ||
                    character == '/' ||
                    character == '\\' ||
                    character == ':' ||
                    character == '*' ||
                    character == '?' ||
                    character == '"' ||
                    character == '<' ||
                    character == '>' ||
                    character == '|' ||
                    character == '.' ||
                    Array.IndexOf(invalidChars, character) >= 0)
                {
                    builder.Append('_');
                }
                else
                {
                    builder.Append(character);
                }
            }

            var result = builder.ToString().Trim('_', '.', ' ');
            return result.Length == 0 ? fallback : result;
        }

        private static AvatarUploadSettings? FindSettingsClone(GameObject root, string uploaderId)
        {
            var components = root.GetComponentsInChildren<AvatarUploadSettings>(true);
            if (components == null || components.Length == 0) return null;
            if (!string.IsNullOrEmpty(uploaderId))
            {
                foreach (var component in components)
                {
                    if (component != null && string.Equals(component.uploaderId, uploaderId, StringComparison.Ordinal))
                        return component;
                }
            }

            return components.Length == 1 ? components[0] : null;
        }

        private static int[]? BuildIndexPath(Transform root, Transform target)
        {
            if (root == null || target == null) return null;
            if (target == root) return Array.Empty<int>();
            var indices = new List<int>();
            var current = target;
            while (current != null && current != root)
            {
                var parent = current.parent;
                if (parent == null) return null;
                indices.Add(current.GetSiblingIndex());
                current = parent;
            }

            if (current != root) return null;
            indices.Reverse();
            return indices.ToArray();
        }

        private static Transform? ResolveTransformByIndexPath(Transform root, int[] indices)
        {
            var current = root;
            foreach (var index in indices)
            {
                if (current == null || index < 0 || index >= current.childCount) return null;
                current = current.GetChild(index);
            }

            return current;
        }

        private static void CleanupPreview(GameObject? previewRoot, Scene previewScene)
        {
            try
            {
                if (previewRoot != null && EditorSceneManager.IsPreviewSceneObject(previewRoot))
                {
                    PrefabUtility.UnloadPrefabContents(previewRoot);
                    return;
                }
            }
            catch (Exception exception)
            {
                Utils.LogWarning(nameof(AvatarUploadThumbnailUtility), $"Could not unload the prefab preview: {exception.Message}");
            }

            try
            {
                if (previewScene.IsValid()) EditorSceneManager.ClosePreviewScene(previewScene);
            }
            catch (Exception exception)
            {
                Utils.LogWarning(nameof(AvatarUploadThumbnailUtility), $"Could not close the preview scene: {exception.Message}");
            }
        }

    }
}
#endif
