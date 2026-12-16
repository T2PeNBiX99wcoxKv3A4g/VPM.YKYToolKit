using System;
using System.Collections.Generic;
using System.IO;
using io.github.ykysnk.utils;
using UnityEditor;
using UnityEngine;
using Object = UnityEngine.Object;

namespace io.github.ykysnk.ykyToolkit.Editor
{
    /// <summary>How one layer is combined with the layers below it in a texture container.</summary>
    public enum TextureContainerBlendMode
    {
        Normal,
        Multiply,
        Add,
        Screen,
        Overlay
    }

    /// <summary>One source texture in a texture container, stored as a GUID so moving files keeps the link.</summary>
    [Serializable]
    public sealed class TextureContainerLayer
    {
        public string textureGuid = "";
        public bool enabled = true;
        public TextureContainerBlendMode blendMode = TextureContainerBlendMode.Normal;
        [Range(0f, 1f)] public float opacity = 1f;

        [NonSerialized] public Texture2D? texture;

        /// <summary>Loads the referenced texture and caches it on this layer for the current session.</summary>
        public Texture2D? ResolveTexture()
        {
            if (texture != null) return texture;
            if (string.IsNullOrEmpty(textureGuid)) return null;

            var path = AssetDatabase.GUIDToAssetPath(textureGuid);
            texture = string.IsNullOrEmpty(path) ? null : AssetDatabase.LoadAssetAtPath<Texture2D>(path);
            return texture;
        }

        /// <summary>Assigns a texture and stores its asset GUID.</summary>
        public void SetTexture(Texture2D? value)
        {
            texture = value;
            textureGuid = value != null ? AssetDatabase.AssetPathToGUID(AssetDatabase.GetAssetPath(value)) : "";
        }
    }

    /// <summary>The serialized JSON body of a <c>.ykytexcontainer</c> file.</summary>
    [Serializable]
    public sealed class TextureContainerData
    {
        public List<TextureContainerLayer> layers = new();
    }

    /// <summary>Reads and writes the JSON source of a <c>.ykytexcontainer</c> asset and recognises containers.</summary>
    internal static class TextureContainerFile
    {
        internal const string Extension = ".ykytexcontainer";

        internal static TextureContainerData Load(string assetPath)
        {
            try
            {
                if (!string.IsNullOrEmpty(assetPath) && File.Exists(assetPath))
                {
                    var json = File.ReadAllText(assetPath);
                    if (!string.IsNullOrWhiteSpace(json))
                    {
                        var data = JsonUtility.FromJson<TextureContainerData>(json);
                        if (data != null)
                        {
                            data.layers ??= new List<TextureContainerLayer>();
                            data.layers.RemoveAll(layer => layer == null);
                            return data;
                        }
                    }
                }
            }
            catch (Exception e)
            {
                Utils.LogWarning(nameof(TextureContainerFile),
                    $"Failed to read texture container {assetPath}: {e.Message}");
            }

            return new TextureContainerData();
        }

        internal static void Save(string assetPath, TextureContainerData data)
        {
            var directory = Path.GetDirectoryName(assetPath);
            if (!string.IsNullOrEmpty(directory)) Directory.CreateDirectory(directory);
            File.WriteAllText(assetPath, JsonUtility.ToJson(data, true));
        }

        internal static bool IsContainerPath(string? assetPath) =>
            assetPath?.EndsWith(Extension, StringComparison.OrdinalIgnoreCase) == true;

        internal static bool IsContainer(Object? obj) =>
            obj != null && IsContainerPath(AssetDatabase.GetAssetPath(obj));

        internal static Texture2D? LoadTexture(string containerPath) =>
            string.IsNullOrEmpty(containerPath) ? null : AssetDatabase.LoadAssetAtPath<Texture2D>(containerPath);
    }
}
