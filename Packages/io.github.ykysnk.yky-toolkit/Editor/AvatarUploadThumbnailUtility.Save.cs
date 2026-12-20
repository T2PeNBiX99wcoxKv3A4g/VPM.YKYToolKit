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
        private static bool SavePngAndAssign(AvatarUploadSettings settings, byte[] pngBytes, string undoName)
        {
            if (settings == null || pngBytes == null || pngBytes.Length == 0) return false;
            if (!EnsureThumbnailsFolder()) return false;

            var uploaderId = EnsureUploaderId(settings);
            var assetPath = BuildThumbnailAssetPath(settings, uploaderId);
            var oldPath = settings.thumbnail != null ? AssetDatabase.GetAssetPath(settings.thumbnail) ?? string.Empty : string.Empty;

            try
            {
                var texture = WriteAndImportThumbnailAsset(assetPath, pngBytes);
                if (texture == null)
                {
                    Utils.LogError(nameof(AvatarUploadThumbnailUtility), $"Failed to load thumbnail texture at '{assetPath}'.");
                    return false;
                }

                AssignThumbnail(settings, texture, undoName);

                if (oldPath.Length > 0 &&
                    !string.Equals(oldPath, assetPath, StringComparison.OrdinalIgnoreCase) &&
                    IsOwnedThumbnailPath(oldPath, uploaderId))
                {
                    try
                    {
                        AssetDatabase.DeleteAsset(oldPath);
                    }
                    catch (Exception exception)
                    {
                        Utils.LogWarning(nameof(AvatarUploadThumbnailUtility),
                            $"Could not delete previous thumbnail '{oldPath}': {exception.Message}");
                    }
                }

                return true;
            }
            catch (Exception exception)
            {
                Utils.LogError(nameof(AvatarUploadThumbnailUtility), $"Failed to save thumbnail asset: {exception.Message}");
                return false;
            }
        }

        private static string BuildThumbnailAssetPath(AvatarUploadSettings settings, string uploaderId)
        {
            var rawName = string.IsNullOrWhiteSpace(settings.avatarName)
                ? (settings.gameObject != null ? settings.gameObject.name : "avatar")
                : settings.avatarName;
            var namePart = SanitizeFileNamePart(rawName, "avatar");
            if (namePart.Length > 40) namePart = namePart.Substring(0, 40).TrimEnd('_', '.', ' ');
            if (namePart.Length == 0) namePart = "avatar";
            var idPart = SanitizeFileNamePart(uploaderId, "avatar");
            if (idPart.Length > 32) idPart = idPart.Substring(0, 32);
            return $"{AvatarUploadRegistry.ThumbnailsFolderPath}/{namePart}_{idPart}.png";
        }

        private static Texture2D? WriteAndImportThumbnailAsset(string assetPath, byte[] pngBytes)
        {
            try
            {
                var fullPath = Path.GetFullPath(assetPath);
                var directory = Path.GetDirectoryName(fullPath);
                if (!string.IsNullOrEmpty(directory)) Directory.CreateDirectory(directory);
                File.WriteAllBytes(fullPath, pngBytes);
                AssetDatabase.ImportAsset(assetPath, ImportAssetOptions.ForceUpdate);

                var importer = AssetImporter.GetAtPath(assetPath) as TextureImporter;
                if (importer != null)
                {
                    importer.textureType = TextureImporterType.Default;
                    importer.sRGBTexture = true;
                    importer.npotScale = TextureImporterNPOTScale.None;
                    importer.wrapMode = TextureWrapMode.Clamp;
                    importer.filterMode = FilterMode.Bilinear;
                    importer.maxTextureSize = 2048;
                    importer.alphaIsTransparency = true;
                    importer.isReadable = false;
                    importer.SaveAndReimport();
                }
                else
                {
                    AssetDatabase.Refresh();
                }

                return AssetDatabase.LoadAssetAtPath<Texture2D>(assetPath);
            }
            catch (Exception exception)
            {
                Utils.LogError(nameof(AvatarUploadThumbnailUtility), $"Failed to write thumbnail asset '{assetPath}': {exception.Message}");
                return null;
            }
        }

        private static void AssignThumbnail(AvatarUploadSettings settings, Texture2D texture, string undoName)
        {
            if (!EditorUtility.IsPersistent(settings)) Undo.RecordObject(settings, undoName);
            settings.thumbnail = texture;
            EditorUtility.SetDirty(settings);
            if (!EditorUtility.IsPersistent(settings) && PrefabUtility.IsPartOfPrefabInstance(settings))
                PrefabUtility.RecordPrefabInstancePropertyModifications(settings);
            AvatarUploadRegistryStore.Register(settings);
        }

        private static bool IsOwnedThumbnailPath(string assetPath, string? uploaderId)
        {
            if (!IsInsideThumbnailsFolder(assetPath) || string.IsNullOrWhiteSpace(uploaderId)) return false;
            var idPart = SanitizeFileNamePart(uploaderId, string.Empty);
            if (idPart.Length == 0) return false;
            if (idPart.Length > 32) idPart = idPart.Substring(0, 32);
            var fileName = Path.GetFileName(assetPath) ?? string.Empty;
            return fileName.EndsWith("_" + idPart + ".png", StringComparison.OrdinalIgnoreCase);
        }

        private static string EnsureUploaderId(AvatarUploadSettings settings)
        {
            if (!string.IsNullOrWhiteSpace(settings.uploaderId)) return settings.uploaderId;
            var id = Guid.NewGuid().ToString("N");
            if (!EditorUtility.IsPersistent(settings)) Undo.RecordObject(settings, "Generate Avatar Uploader ID");
            settings.uploaderId = id;
            EditorUtility.SetDirty(settings);
            if (!EditorUtility.IsPersistent(settings) && PrefabUtility.IsPartOfPrefabInstance(settings))
                PrefabUtility.RecordPrefabInstancePropertyModifications(settings);
            return id;
        }

    }
}
#endif
