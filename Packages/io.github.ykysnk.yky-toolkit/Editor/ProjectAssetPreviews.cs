using System.Collections.Generic;
using System.IO;
using UnityEditor;
using UnityEngine;

namespace io.github.ykysnk.ykyToolkit.Editor
{
    /// <summary>
    ///     Supplies the Project window with the generated texture of the toolkit's ScriptedImporter containers. Their main
    ///     object is a regular <see cref="Texture2D" />, but Unity's cached icon for a ScriptedImporter asset is only the
    ///     generic texture icon. Returning the main texture draws the image content in lists and trees just like a PNG.
    /// </summary>
    internal static class ProjectAssetPreviews
    {
        private const string TextureContainerExtension = ".ykytexcontainer";
        private const string MaskContainerExtension = ".ykymaskcontainer";

        private static readonly Dictionary<string, Texture2D?> PreviewsByGuid = new();
        private static readonly Dictionary<int, Texture2D?> PreviewsByInstanceId = new();

        static ProjectAssetPreviews()
        {
            EditorApplication.projectChanged += Invalidate;
        }

        internal static Texture2D? GetPreview(string? guid)
        {
            if (string.IsNullOrEmpty(guid)) return null;
            if (PreviewsByGuid.TryGetValue(guid!, out var cached)) return cached;

            var preview = LoadPreview(AssetDatabase.GUIDToAssetPath(guid!));
            PreviewsByGuid[guid!] = preview;
            return preview;
        }

        internal static Texture2D? GetPreviewForInstance(int instanceId)
        {
            if (instanceId <= 0) return null;
            if (PreviewsByInstanceId.TryGetValue(instanceId, out var cached)) return cached;

            var preview = LoadPreview(AssetDatabase.GetAssetPath(instanceId));
            PreviewsByInstanceId[instanceId] = preview;
            return preview;
        }

        private static Texture2D? LoadPreview(string? assetPath)
        {
            if (string.IsNullOrEmpty(assetPath)) return null;

            var extension = Path.GetExtension(assetPath).ToLowerInvariant();
            if (extension != TextureContainerExtension && extension != MaskContainerExtension) return null;

            return AssetDatabase.LoadMainAssetAtPath(assetPath) as Texture2D;
        }

        private static void Invalidate()
        {
            PreviewsByGuid.Clear();
            PreviewsByInstanceId.Clear();
        }
    }
}
