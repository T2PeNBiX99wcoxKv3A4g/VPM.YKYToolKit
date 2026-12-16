using System;
using System.IO;
using io.github.ykysnk.utils;
using UnityEditor;
using UnityEngine;
using Object = UnityEngine.Object;

namespace io.github.ykysnk.ykyToolkit.Editor
{
    /// <summary>One RGBA channel source in a mask container.</summary>
    [Serializable]
    public sealed class TextureMaskChannel
    {
        public string textureGuid = "";
        public bool invert;

        [NonSerialized] public Texture2D? texture;

        public Texture2D? ResolveTexture()
        {
            if (texture != null) return texture;
            if (string.IsNullOrEmpty(textureGuid)) return null;

            var path = AssetDatabase.GUIDToAssetPath(textureGuid);
            texture = string.IsNullOrEmpty(path) ? null : AssetDatabase.LoadAssetAtPath<Texture2D>(path);
            return texture;
        }

        public void SetTexture(Texture2D? value)
        {
            texture = value;
            textureGuid = value != null ? AssetDatabase.AssetPathToGUID(AssetDatabase.GetAssetPath(value)) : "";
        }
    }

    /// <summary>
    ///     The serialized JSON body of a <c>.ykymaskcontainer</c> file: four black-and-white mask sources packed into
    ///     R, G, B and A, plus the texture options used to generate the resulting texture.
    /// </summary>
    [Serializable]
    public sealed class TextureMaskData
    {
        public TextureMaskChannel r = new();
        public TextureMaskChannel g = new();
        public TextureMaskChannel b = new();
        public TextureMaskChannel a = new();

        // Masks are data textures, so sRGB and alpha transparency default to off and wrap to Clamp.
        public TextureContainerTextureOptions options = TextureContainerTextureOptions.CreateMaskDefaults();
    }

    /// <summary>Reads and writes the JSON source of a <c>.ykymaskcontainer</c> asset and recognises mask containers.</summary>
    internal static class TextureMaskFile
    {
        internal const string Extension = ".ykymaskcontainer";

        internal static TextureMaskData Load(string assetPath)
        {
            try
            {
                if (!string.IsNullOrEmpty(assetPath) && File.Exists(assetPath))
                {
                    var json = File.ReadAllText(assetPath);
                    if (!string.IsNullOrWhiteSpace(json))
                    {
                        var data = JsonUtility.FromJson<TextureMaskData>(json);
                        if (data != null)
                        {
                            data.r ??= new TextureMaskChannel();
                            data.g ??= new TextureMaskChannel();
                            data.b ??= new TextureMaskChannel();
                            data.a ??= new TextureMaskChannel();
                            if (!json.Contains("\"options\""))
                            {
                                data.options = TextureContainerLegacyOptions.Read(json, true);
                            }
                            else
                            {
                                data.options ??= TextureContainerTextureOptions.CreateMaskDefaults();
                                data.options.Normalize();
                            }

                            return data;
                        }
                    }
                }
            }
            catch (Exception e)
            {
                Utils.LogWarning(nameof(TextureMaskFile),
                    $"Failed to read mask container {assetPath}: {e.Message}");
            }

            return new TextureMaskData();
        }

        internal static void Save(string assetPath, TextureMaskData data)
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
