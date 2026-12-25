using System;
using System.Collections.Generic;
using System.IO;
using io.github.ykysnk.utils;
using UnityEditor;
using UnityEngine;
using Object = UnityEngine.Object;

namespace io.github.ykysnk.ykyToolkit.Editor
{
    /// <summary>Legacy compression mode kept for reading files written before the format/platform settings existed.</summary>
    public enum TextureContainerCompression
    {
        None,
        DXT1,
        DXT5,
        BC7
    }

    /// <summary>How the output alpha is produced before swizzling.</summary>
    public enum TextureContainerAlphaSource
    {
        None,
        FromInput,
        FromGrayScale
    }

    /// <summary>Non-power-of-two scaling applied to the output size.</summary>
    public enum TextureContainerNpotScale
    {
        None,
        ToNearest,
        ToLarger,
        ToSmaller
    }

    /// <summary>Resampling filter used when a source must change size.</summary>
    public enum TextureContainerResizeAlgorithm
    {
        Mitchell,
        Bilinear
    }

    /// <summary>Input channel fed into one output channel by the swizzle setting.</summary>
    public enum TextureContainerSwizzle
    {
        None,
        R,
        G,
        B,
        A
    }

    /// <summary>Matches the Texture Type choices of Unity's TextureImporter.</summary>
    public enum TextureContainerTextureType
    {
        Default,
        NormalMap,
        GUI,
        Sprite,
        Cursor,
        Cookie,
        Lightmap,
        SingleChannel
    }

    /// <summary>Matches the Texture Shape choices of Unity's TextureImporter.</summary>
    public enum TextureContainerTextureShape
    {
        Texture2D,
        TextureCube,
        Texture2DArray,
        Texture3D
    }

    /// <summary>Mipmap generation filter.</summary>
    public enum TextureContainerMipmapFilter
    {
        Box,
        Kaiser
    }

    /// <summary>Android ETC2 fallback override choice.</summary>
    public enum TextureContainerEtc2Fallback
    {
        UseBuildSettings,
        Quality32Bit,
        Quality16Bit,
        Quality32BitDownscaled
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
        Subtract,
        HardLight,
        SoftLight,
        ColorDodge,
        ColorBurn,
        Exclusion
    }

    /// <summary>One source texture in a texture container, stored as a GUID so moving files keeps the link.</summary>
    [Serializable]
    public sealed class TextureContainerLayer
    {
        public string textureGuid = "";
        public string maskGuid = "";
        public bool useMask = false;
        [Range(0f, 1f)] public float maskStrength = 1f;
        public bool useColorMatch = false;
        public Color colorMatchSource = Color.white;
        public Color colorMatchTarget = Color.white;
        [Range(0f, 1f)] public float colorMatchStrength = 1f;
        public bool enabled = true;
        public bool clipToLayerBelow = false;
        public TextureContainerBlendMode blendMode = TextureContainerBlendMode.Normal;
        [Range(0f, 1f)] public float opacity = 1f;
        public Color tint = Color.white;
        public bool useTextureAlpha = true;
        public float offsetX = 0f;
        public float offsetY = 0f;
        public float scaleX = 1f;
        public float scaleY = 1f;
        public float rotation = 0f;
        public bool flipX = false;
        public bool flipY = false;
        public float hue = 0f;
        public float saturation = 1f;
        public float value = 1f;
        public float gamma = 1f;

        [NonSerialized] public Texture2D? texture;
        [NonSerialized] public Texture2D? mask;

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

        /// <summary>Loads the optional layer mask texture and caches it for the current session.</summary>
        public Texture2D? ResolveMask()
        {
            if (mask != null) return mask;
            if (string.IsNullOrEmpty(maskGuid)) return null;

            var path = AssetDatabase.GUIDToAssetPath(maskGuid);
            mask = string.IsNullOrEmpty(path) ? null : AssetDatabase.LoadAssetAtPath<Texture2D>(path);
            return mask;
        }

        /// <summary>Assigns the optional layer mask; white keeps the layer and black removes it.</summary>
        public void SetMask(Texture2D? value)
        {
            mask = value;
            maskGuid = value != null ? AssetDatabase.AssetPathToGUID(AssetDatabase.GetAssetPath(value)) : "";
        }
    }

    /// <summary>Platform override settings copied from Unity's per-platform texture settings.</summary>
    [Serializable]
    public sealed class TextureContainerPlatformSettings
    {
        public bool overridden;
        public int maxSize = 2048;
        public TextureContainerResizeAlgorithm resizeAlgorithm = TextureContainerResizeAlgorithm.Mitchell;
        public TextureImporterFormat format = TextureImporterFormat.Automatic;
        public TextureImporterCompression compression = TextureImporterCompression.Compressed;
        public TextureCompressionQuality compressorQuality = TextureCompressionQuality.Normal;
        public int compressorQualityPercent = 50;
        public bool crunchCompression;
        public TextureContainerEtc2Fallback etc2FallbackOverride = TextureContainerEtc2Fallback.UseBuildSettings;

        public void Normalize()
        {
            maxSize = TextureContainerTextureFactory.NormalizeMaxSize(maxSize);
            compressorQualityPercent = Mathf.Clamp(compressorQualityPercent, 0, 100);
        }
    }

    /// <summary>All TextureImporter-style settings applied when a container builds its Texture2D.</summary>
    [Serializable]
    public sealed class TextureContainerTextureOptions
    {
        public TextureContainerTextureType textureType = TextureContainerTextureType.Default;
        public TextureContainerTextureShape textureShape = TextureContainerTextureShape.Texture2D;
        public bool sRGBColor = true;
        public TextureContainerAlphaSource alphaSource = TextureContainerAlphaSource.FromInput;
        public bool alphaIsTransparency = false;

        public TextureContainerNpotScale npotScale = TextureContainerNpotScale.None;
        public bool readable = false;
        public bool virtualTextureOnly = false;
        public bool mipmaps = true;
        public bool useMipmapLimits = true;
        public string mipmapLimitGroup = "";
        public bool mipStreaming = false;
        public int streamingMipmapsPriority = 0;
        public TextureContainerMipmapFilter mipmapFilter = TextureContainerMipmapFilter.Kaiser;
        public bool preserveCoverage = false;
        public float alphaCutoff = 0.5f;
        public bool replicateBorder = false;
        public bool fadeoutToGray = false;
        public bool ignorePngGamma = false;
        public TextureWrapMode wrapMode = TextureWrapMode.Repeat;
        public FilterMode filterMode = FilterMode.Bilinear;
        public int anisoLevel = 1;
        public TextureContainerSwizzle swizzleR = TextureContainerSwizzle.R;
        public TextureContainerSwizzle swizzleG = TextureContainerSwizzle.G;
        public TextureContainerSwizzle swizzleB = TextureContainerSwizzle.B;
        public TextureContainerSwizzle swizzleA = TextureContainerSwizzle.A;

        public TextureContainerPlatformSettings defaultPlatform = new();
        public TextureContainerPlatformSettings standalone = new();
        public TextureContainerPlatformSettings android = new();
        public TextureContainerPlatformSettings ios = new();
        public int formatEncodingVersion = 1;

        public static TextureContainerTextureOptions CreateMaskDefaults() => new()
        {
            sRGBColor = false,
            alphaIsTransparency = false,
            wrapMode = TextureWrapMode.Clamp
        };

        public TextureContainerPlatformSettings GetPlatformSettings(BuildTarget target)
        {
            switch (target)
            {
                case BuildTarget.Android:
                    return android is { overridden: true } ? android : defaultPlatform;
                case BuildTarget.iOS:
                    return ios is { overridden: true } ? ios : defaultPlatform;
                case BuildTarget.StandaloneWindows:
                case BuildTarget.StandaloneWindows64:
                case BuildTarget.StandaloneOSX:
                case BuildTarget.StandaloneLinux64:
                    return standalone is { overridden: true } ? standalone : defaultPlatform;
                default:
                    return defaultPlatform;
            }
        }

        public TextureContainerPlatformSettings GetActivePlatform() =>
            GetPlatformSettings(EditorUserBuildSettings.activeBuildTarget);

        public void Normalize()
        {
            defaultPlatform ??= new TextureContainerPlatformSettings();
            standalone ??= new TextureContainerPlatformSettings();
            android ??= new TextureContainerPlatformSettings();
            ios ??= new TextureContainerPlatformSettings();
            defaultPlatform.Normalize();
            standalone.Normalize();
            android.Normalize();
            ios.Normalize();
            anisoLevel = Mathf.Clamp(anisoLevel, 0, 16);
            streamingMipmapsPriority = Mathf.Clamp(streamingMipmapsPriority, 0, 255);
            alphaCutoff = Mathf.Clamp01(alphaCutoff);
            mipmapLimitGroup ??= "";
        }
    }

    /// <summary>The serialized JSON body of a <c>.ykytexcontainer</c> file.</summary>
    [Serializable]
    public sealed class TextureContainerData
    {
        public List<TextureContainerLayer> layers = new();
        public TextureContainerTextureOptions options = new();
    }

    /// <summary>Reads old root-level option fields from files created before options became a nested object.</summary>
    [Serializable]
    internal sealed class TextureContainerLegacyOptions
    {
        public bool sRGBColor = true;
        public bool alphaIsTransparency = true;
        public bool mipmaps = true;
        public TextureWrapMode wrapMode = TextureWrapMode.Repeat;
        public FilterMode filterMode = FilterMode.Bilinear;
        public int anisoLevel = 1;
        public TextureContainerCompression compression = TextureContainerCompression.None;
        public TextureCompressionQuality compressionQuality = TextureCompressionQuality.Normal;
        public TextureContainerAlphaSource alphaSource = TextureContainerAlphaSource.FromInput;
        public TextureContainerNpotScale npotScale = TextureContainerNpotScale.None;
        public bool readable = false;
        public int maxSize = 2048;
        // Old enum order: 0 = Bilinear, 1 = Mitchell. Kept as an int so old files do not swap the algorithm.
        public int resizeAlgorithm = 0;
        public TextureContainerSwizzle swizzleR = TextureContainerSwizzle.R;
        public TextureContainerSwizzle swizzleG = TextureContainerSwizzle.G;
        public TextureContainerSwizzle swizzleB = TextureContainerSwizzle.B;
        public TextureContainerSwizzle swizzleA = TextureContainerSwizzle.A;

        internal static TextureContainerTextureOptions Read(string json, bool maskDefaults)
        {
            var legacy = new TextureContainerLegacyOptions
            {
                sRGBColor = !maskDefaults,
                alphaIsTransparency = !maskDefaults,
                wrapMode = maskDefaults ? TextureWrapMode.Clamp : TextureWrapMode.Repeat
            };
            JsonUtility.FromJsonOverwrite(json, legacy);

            var hasExtendedOptions = json.Contains("\"maxSize\"");
            if (!hasExtendedOptions)
            {
                legacy.alphaSource = TextureContainerAlphaSource.FromInput;
                legacy.npotScale = TextureContainerNpotScale.None;
                legacy.readable = true;
                legacy.maxSize = 2048;
                legacy.resizeAlgorithm = 0;
                legacy.swizzleR = TextureContainerSwizzle.R;
                legacy.swizzleG = TextureContainerSwizzle.G;
                legacy.swizzleB = TextureContainerSwizzle.B;
                legacy.swizzleA = TextureContainerSwizzle.A;
            }

            var options = maskDefaults
                ? TextureContainerTextureOptions.CreateMaskDefaults()
                : new TextureContainerTextureOptions();
            options.sRGBColor = legacy.sRGBColor;
            options.alphaIsTransparency = legacy.alphaIsTransparency;
            options.mipmaps = legacy.mipmaps;
            options.wrapMode = legacy.wrapMode;
            options.filterMode = legacy.filterMode;
            options.anisoLevel = legacy.anisoLevel;
            options.alphaSource = legacy.alphaSource;
            options.npotScale = legacy.npotScale;
            options.readable = legacy.readable;
            options.swizzleR = legacy.swizzleR;
            options.swizzleG = legacy.swizzleG;
            options.swizzleB = legacy.swizzleB;
            options.swizzleA = legacy.swizzleA;

            var platform = options.defaultPlatform;
            platform.maxSize = legacy.maxSize;
            platform.resizeAlgorithm = legacy.resizeAlgorithm == 1
                ? TextureContainerResizeAlgorithm.Mitchell
                : TextureContainerResizeAlgorithm.Bilinear;
            platform.compressorQuality = legacy.compressionQuality;
            platform.compressorQualityPercent = legacy.compressionQuality switch
            {
                TextureCompressionQuality.Fast => 25,
                TextureCompressionQuality.Best => 75,
                _ => 50
            };
            switch (legacy.compression)
            {
                case TextureContainerCompression.DXT1:
                    platform.format = TextureImporterFormat.DXT1;
                    platform.compression = TextureImporterCompression.Compressed;
                    break;
                case TextureContainerCompression.DXT5:
                    platform.format = TextureImporterFormat.DXT5;
                    platform.compression = TextureImporterCompression.Compressed;
                    break;
                case TextureContainerCompression.BC7:
                    platform.format = TextureImporterFormat.BC7;
                    platform.compression = TextureImporterCompression.Compressed;
                    break;
                default:
                    platform.format = TextureImporterFormat.Automatic;
                    platform.compression = TextureImporterCompression.Uncompressed;
                    break;
            }

            options.Normalize();
            return options;
        }
    }

    /// <summary>Reads and writes the JSON source of a <c>.ykytexcontainer</c> asset and recognises containers.</summary>
    internal static class TextureContainerFile
    {
        internal const string Extension = ".ykytexcontainer";

        private static void MigrateLegacyFormats(TextureContainerTextureOptions options)
        {
            options.defaultPlatform.format = MigrateLegacyFormat((int)options.defaultPlatform.format);
            options.standalone.format = MigrateLegacyFormat((int)options.standalone.format);
            options.android.format = MigrateLegacyFormat((int)options.android.format);
            options.ios.format = MigrateLegacyFormat((int)options.ios.format);
        }

        private static TextureImporterFormat MigrateLegacyFormat(int value) => value switch
        {
            1 => TextureImporterFormat.DXT1,
            2 => TextureImporterFormat.DXT5,
            3 => TextureImporterFormat.BC7,
            4 => TextureImporterFormat.ASTC_4x4,
            5 => TextureImporterFormat.ASTC_6x6,
            6 => TextureImporterFormat.ASTC_8x8,
            7 => TextureImporterFormat.ETC2_RGBA8,
            8 => TextureImporterFormat.RGBA32,
            9 => TextureImporterFormat.RGB24,
            _ => TextureImporterFormat.Automatic
        };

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
                            foreach (var layer in data.layers)
                            {
                                layer.textureGuid ??= "";
                                layer.maskGuid ??= "";
                            }

                            if (!json.Contains("\"maskStrength\""))
                            {
                                foreach (var layer in data.layers)
                                    layer.maskStrength = 1f;
                            }

                            var hasColorMatchSource = json.Contains("\"colorMatchSource\"");
                            var hasColorMatchTarget = json.Contains("\"colorMatchTarget\"");
                            var hasColorMatchStrength = json.Contains("\"colorMatchStrength\"");
                            if (!hasColorMatchSource || !hasColorMatchTarget || !hasColorMatchStrength)
                            {
                                foreach (var layer in data.layers)
                                {
                                    if (!hasColorMatchSource) layer.colorMatchSource = Color.white;
                                    if (!hasColorMatchTarget) layer.colorMatchTarget = Color.white;
                                    if (!hasColorMatchStrength) layer.colorMatchStrength = 1f;
                                    layer.useColorMatch = false;
                                }
                            }

                            var hasOffsetX = json.Contains("\"offsetX\"");
                            var hasOffsetY = json.Contains("\"offsetY\"");
                            var hasScaleX = json.Contains("\"scaleX\"");
                            var hasScaleY = json.Contains("\"scaleY\"");
                            var hasRotation = json.Contains("\"rotation\"");
                            var hasFlipX = json.Contains("\"flipX\"");
                            var hasFlipY = json.Contains("\"flipY\"");
                            var hasClip = json.Contains("\"clipToLayerBelow\"");
                            if (!hasOffsetX || !hasOffsetY || !hasScaleX || !hasScaleY || !hasRotation ||
                                !hasFlipX || !hasFlipY || !hasClip)
                            {
                                foreach (var layer in data.layers)
                                {
                                    if (!hasOffsetX) layer.offsetX = 0f;
                                    if (!hasOffsetY) layer.offsetY = 0f;
                                    if (!hasScaleX) layer.scaleX = 1f;
                                    if (!hasScaleY) layer.scaleY = 1f;
                                    if (!hasRotation) layer.rotation = 0f;
                                    if (!hasFlipX) layer.flipX = false;
                                    if (!hasFlipY) layer.flipY = false;
                                    if (!hasClip) layer.clipToLayerBelow = false;
                                }
                            }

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

                            if (!json.Contains("\"options\""))
                            {
                                data.options = TextureContainerLegacyOptions.Read(json, false);
                            }
                            else
                            {
                                data.options ??= new TextureContainerTextureOptions();
                                data.options.Normalize();
                                if (!json.Contains("\"formatEncodingVersion\""))
                                    MigrateLegacyFormats(data.options);
                                data.options.formatEncodingVersion = 1;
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
