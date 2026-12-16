using System;
using System.Collections.Generic;
using System.IO;
using io.github.ykysnk.utils;
using UnityEditor;
using UnityEngine;
using Object = UnityEngine.Object;

namespace io.github.ykysnk.ykyToolkit.Editor
{
    /// <summary>How the merged texture is compressed when it is imported.</summary>
    public enum TextureContainerCompression
    {
        None,
        DXT1,
        DXT5,
        BC7
    }

    /// <summary>How one layer is combined with the layers below it in a texture container.</summary>
    public enum TextureContainerBlendMode
    {
        Normal,
        Multiply,
        Add,
        Screen,
        Overlay,
        Darken,
        Lighten,
        Difference,
        Subtract
    }

    /// <summary>One source texture in a texture container, stored as a GUID so moving files keeps the link.</summary>
    [Serializable]
    public sealed class TextureContainerLayer
    {
        public string textureGuid = "";
        public bool enabled = true;
        public TextureContainerBlendMode blendMode = TextureContainerBlendMode.Normal;
        [Range(0f, 1f)] public float opacity = 1f;
        public Color tint = Color.white;
        public bool useTextureAlpha = true;
        public float hue = 0f;
        public float saturation = 1f;
        public float value = 1f;
        public float gamma = 1f;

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

        /// <summary>Output size; 0 uses the first enabled layer's source size.</summary>
        public int width = 0;
        public int height = 0;

        // Texture options applied when the importer builds the Texture2D. The defaults match Unity's defaults.
        public bool sRGBColor = true;
        public bool alphaIsTransparency = true;
        public bool mipmaps = true;
        public TextureWrapMode wrapMode = TextureWrapMode.Repeat;
        public FilterMode filterMode = FilterMode.Bilinear;
        public int anisoLevel = 1;
        public TextureContainerCompression compression = TextureContainerCompression.None;
        public TextureCompressionQuality compressionQuality = TextureCompressionQuality.Normal;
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

                            // Files written before the layer colour adjustments existed lack these keys; keep the
                            // old behaviour (white tint, alpha used, hue 0, saturation/value/gamma 1).
                            if (!json.Contains("\"saturation\""))
                            {
                                foreach (var layer in data.layers)
                                {
                                    layer.tint = Color.white;
                                    layer.useTextureAlpha = true;
                                    layer.hue = 0f;
                                    layer.saturation = 1f;
                                    layer.value = 1f;
                                    layer.gamma = 1f;
                                }
                            }

                            // Files written before the texture options existed lack these keys; keep the old
                            // behaviour (sRGB, mipmaps, alpha transparency, bilinear, repeat, aniso 1, uncompressed).
                            if (!json.Contains("\"sRGBColor\""))
                            {
                                data.sRGBColor = true;
                                data.alphaIsTransparency = true;
                                data.mipmaps = true;
                                data.wrapMode = TextureWrapMode.Repeat;
                                data.filterMode = FilterMode.Bilinear;
                                data.anisoLevel = 1;
                                data.compression = TextureContainerCompression.None;
                                data.compressionQuality = TextureCompressionQuality.Normal;
                            }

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
