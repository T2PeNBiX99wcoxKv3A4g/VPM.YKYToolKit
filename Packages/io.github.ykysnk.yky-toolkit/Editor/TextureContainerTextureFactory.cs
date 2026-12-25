using System.Collections.Generic;
using UnityEditor;
using UnityEngine;

namespace io.github.ykysnk.ykyToolkit.Editor
{
    /// <summary>Builds the generated <see cref="Texture2D" /> with the shared texture options and safe compression.</summary>
    internal static class TextureContainerTextureFactory
    {
        internal static readonly int[] MaxSizeOptions = { 32, 64, 128, 256, 512, 1024, 2048, 4096, 8192, 16384 };

        internal static int NormalizeMaxSize(int value)
        {
            var best = MaxSizeOptions[0];
            var bestDifference = int.MaxValue;
            foreach (var option in MaxSizeOptions)
            {
                var difference = Mathf.Abs(option - value);
                if (difference >= bestDifference) continue;
                best = option;
                bestDifference = difference;
            }

            return best;
        }

        /// <summary>Computes the final output dimensions after Max Size and Non-Power of 2 scaling.</summary>
        internal static (int width, int height) ComputeSize(int desiredWidth, int desiredHeight, int maxSize,
            TextureContainerNpotScale npotScale)
        {
            var width = Mathf.Max(1, desiredWidth);
            var height = Mathf.Max(1, desiredHeight);

            if (maxSize > 0)
            {
                var longest = Mathf.Max(width, height);
                if (longest > maxSize)
                {
                    var scale = (float)maxSize / longest;
                    width = Mathf.Max(1, Mathf.RoundToInt(width * scale));
                    height = Mathf.Max(1, Mathf.RoundToInt(height * scale));
                }
            }

            if (npotScale != TextureContainerNpotScale.None)
            {
                if (!Mathf.IsPowerOfTwo(width)) width = ScaleNonPowerOfTwo(width, npotScale);
                if (!Mathf.IsPowerOfTwo(height)) height = ScaleNonPowerOfTwo(height, npotScale);
            }

            return (width, height);
        }

        private static int ScaleNonPowerOfTwo(int value, TextureContainerNpotScale npotScale)
        {
            switch (npotScale)
            {
                case TextureContainerNpotScale.ToNearest:
                    var log = Mathf.Log(value, 2f);
                    return Mathf.Max(1, Mathf.RoundToInt(Mathf.Pow(2f, Mathf.Round(log))));
                case TextureContainerNpotScale.ToLarger:
                    return Mathf.Max(1, Mathf.NextPowerOfTwo(value));
                case TextureContainerNpotScale.ToSmaller:
                    var power = 1;
                    while (power * 2 <= value) power *= 2;
                    return power;
                default:
                    return value;
            }
        }

        internal static Texture2D Create(string name, Color32[] pixels, int width, int height,
            TextureContainerTextureOptions options, TextureContainerPlatformSettings platform)
        {
            options.Normalize();
            platform.Normalize();

            ApplyAlphaAndSwizzle(pixels, options.alphaSource, options.swizzleR, options.swizzleG, options.swizzleB,
                options.swizzleA);

            var isDefaultPlatform = ReferenceEquals(platform, options.defaultPlatform);
            var hasTransparentPixels = false;
            for (var i = 0; i < pixels.Length; i++)
            {
                if (pixels[i].a >= 255) continue;
                hasTransparentPixels = true;
                break;
            }

            var format = ResolveFormat(options, platform, isDefaultPlatform, hasTransparentPixels,
                out var compressionQuality);
            var hasMipmaps = options.mipmaps;
            var baseFormat = format == TextureContainerFormat.RGB24 ? TextureFormat.RGB24 : TextureFormat.RGBA32;

            var texture = new Texture2D(width, height, baseFormat, hasMipmaps, !options.sRGBColor)
            {
                name = name,
                wrapMode = options.wrapMode,
                filterMode = options.filterMode,
                anisoLevel = Mathf.Clamp(options.anisoLevel, 0, 16),
                alphaIsTransparency = options.alphaIsTransparency &&
                                     options.alphaSource != TextureContainerAlphaSource.None
            };

            if (hasMipmaps)
            {
                var levels = BuildMipChain(pixels, width, height, options);
                for (var level = 0; level < levels.Count; level++)
                    texture.SetPixels32(levels[level], level);
                texture.Apply(false, false);
            }
            else
            {
                texture.SetPixels32(pixels);
                texture.Apply(false, false);
            }

            // Only formats verified in this Editor are passed to the native compressor; unsupported formats can
            // crash the Editor. Tiny textures are left uncompressed because block compression needs whole blocks.
            var compressed = false;
            var blockSize = format switch
            {
                TextureContainerFormat.ASTC4x4 => 4,
                TextureContainerFormat.ASTC6x6 => 6,
                TextureContainerFormat.ASTC8x8 => 8,
                TextureContainerFormat.ETC2RGBA8 => 4,
                TextureContainerFormat.DXT1 or TextureContainerFormat.DXT5 or TextureContainerFormat.BC7 => 4,
                _ => 0
            };
            if (blockSize > 0 && width >= blockSize && height >= blockSize &&
                width % blockSize == 0 && height % blockSize == 0)
            {
                var textureFormat = ResolveCompressedTextureFormat(format, platform, options);
                EditorUtility.CompressTexture(texture, textureFormat, compressionQuality);
                compressed = true;
            }

            if (!options.readable)
                texture.Apply(false, true);
            else if (compressed)
                texture.Apply(false, false);

            ApplySerializedProperties(texture, options);
            return texture;
        }

        private static TextureContainerFormat ResolveFormat(TextureContainerTextureOptions options,
            TextureContainerPlatformSettings platform, bool isDefaultPlatform, bool hasTransparentPixels,
            out TextureCompressionQuality compressionQuality)
        {
            if (isDefaultPlatform)
            {
                if (platform.format != TextureContainerFormat.Automatic &&
                    platform.format != TextureContainerFormat.RGBA32 &&
                    platform.format != TextureContainerFormat.RGB24)
                {
                    compressionQuality = MapCompressorQuality(platform.compressorQualityPercent);
                }
                else
                {
                    compressionQuality = platform.compression switch
                    {
                        TextureContainerCompressionMode.HighQuality => TextureCompressionQuality.Best,
                        TextureContainerCompressionMode.LowQuality => TextureCompressionQuality.Fast,
                        TextureContainerCompressionMode.Uncompressed => TextureCompressionQuality.Normal,
                        _ => MapCompressorQuality(platform.compressorQualityPercent)
                    };
                }
            }
            else
            {
                compressionQuality = platform.compressorQuality;
            }

            if (platform.format != TextureContainerFormat.Automatic) return platform.format;

            // Match TextureImporter's Automatic choice: only textures that actually contain alpha need DXT5/BC7.
            var hasAlpha = hasTransparentPixels;
            if (isDefaultPlatform)
            {
                return platform.compression switch
                {
                    TextureContainerCompressionMode.Uncompressed => TextureContainerFormat.RGBA32,
                    TextureContainerCompressionMode.HighQuality => TextureContainerFormat.BC7,
                    _ => hasAlpha ? TextureContainerFormat.DXT5 : TextureContainerFormat.DXT1
                };
            }

            return platform.compressorQuality switch
            {
                TextureCompressionQuality.Best => TextureContainerFormat.BC7,
                _ => hasAlpha ? TextureContainerFormat.DXT5 : TextureContainerFormat.DXT1
            };
        }

        private static TextureFormat ResolveCompressedTextureFormat(TextureContainerFormat format,
            TextureContainerPlatformSettings platform, TextureContainerTextureOptions options)
        {
            // Crunch runs on top of DXT/ETC block formats and is stored as a compressed texture asset. Only those
            // formats have crunched TextureFormat variants; explicit BC7/ASTC/RGBA formats stay uncompressed-crunch.
            var useCrunch = platform.crunchCompression || options.defaultPlatform.crunchCompression;
            if (useCrunch)
            {
                switch (format)
                {
                    case TextureContainerFormat.DXT1:
                        return TextureFormat.DXT1Crunched;
                    case TextureContainerFormat.DXT5:
                        return TextureFormat.DXT5Crunched;
                    case TextureContainerFormat.ETC2RGBA8:
                        return TextureFormat.ETC2_RGBA8Crunched;
                }
            }

            return format switch
            {
                TextureContainerFormat.DXT1 => TextureFormat.DXT1,
                TextureContainerFormat.DXT5 => TextureFormat.DXT5,
                TextureContainerFormat.BC7 => TextureFormat.BC7,
                TextureContainerFormat.ASTC4x4 => TextureFormat.ASTC_4x4,
                TextureContainerFormat.ASTC6x6 => TextureFormat.ASTC_6x6,
                TextureContainerFormat.ASTC8x8 => TextureFormat.ASTC_8x8,
                TextureContainerFormat.ETC2RGBA8 => TextureFormat.ETC2_RGBA8,
                _ => TextureFormat.RGBA32
            };
        }

        private static TextureCompressionQuality MapCompressorQuality(int percent) => percent switch
        {
            <= 33 => TextureCompressionQuality.Fast,
            <= 66 => TextureCompressionQuality.Normal,
            _ => TextureCompressionQuality.Best
        };

        private static void ApplySerializedProperties(Texture2D texture, TextureContainerTextureOptions options)
        {
            var serialized = new SerializedObject(texture);
            var ignoreLimit = serialized.FindProperty("m_IgnoreMipmapLimit");
            if (ignoreLimit != null) ignoreLimit.boolValue = !options.useMipmapLimits;
            var limitGroup = serialized.FindProperty("m_MipmapLimitGroupName");
            if (limitGroup != null) limitGroup.stringValue = options.mipmapLimitGroup ?? "";
            var streaming = serialized.FindProperty("m_StreamingMipmaps");
            if (streaming != null) streaming.boolValue = options.mipStreaming && options.mipmaps;
            var priority = serialized.FindProperty("m_StreamingMipmapsPriority");
            if (priority != null) priority.intValue = Mathf.Clamp(options.streamingMipmapsPriority, 0, 255);
            var vtOnly = serialized.FindProperty("m_VTOnly");
            if (vtOnly != null) vtOnly.boolValue = options.virtualTextureOnly;
            serialized.ApplyModifiedPropertiesWithoutUndo();
        }

        private static List<Color32[]> BuildMipChain(Color32[] basePixels, int width, int height,
            TextureContainerTextureOptions options)
        {
            var levels = new List<Color32[]> { basePixels };
            var previous = basePixels;
            var previousWidth = width;
            var previousHeight = height;
            var baseCoverage = options.preserveCoverage &&
                               options.alphaSource != TextureContainerAlphaSource.None
                ? ComputeCoverage(basePixels, options.alphaCutoff)
                : -1f;

            while (previousWidth > 1 || previousHeight > 1)
            {
                var nextWidth = Mathf.Max(1, previousWidth / 2);
                var nextHeight = Mathf.Max(1, previousHeight / 2);
                var next = Downsample(previous, previousWidth, previousHeight, nextWidth, nextHeight,
                    options.mipmapFilter);
                if (baseCoverage >= 0f)
                    PreserveCoverage(next, baseCoverage);
                levels.Add(next);
                previous = next;
                previousWidth = nextWidth;
                previousHeight = nextHeight;
            }

            return levels;
        }

        private static float ComputeCoverage(Color32[] pixels, float cutoff)
        {
            if (pixels.Length == 0) return 0f;
            var cutoffByte = Mathf.RoundToInt(Mathf.Clamp01(cutoff) * 255f);
            var covered = 0;
            for (var i = 0; i < pixels.Length; i++)
                if (pixels[i].a >= cutoffByte) covered++;
            return (float)covered / pixels.Length;
        }

        private static void PreserveCoverage(Color32[] pixels, float targetCoverage)
        {
            if (pixels.Length == 0) return;
            var targetCount = Mathf.RoundToInt(Mathf.Clamp01(targetCoverage) * pixels.Length);
            var histogram = new int[256];
            for (var i = 0; i < pixels.Length; i++) histogram[pixels[i].a]++;

            var threshold = 128;
            var covered = 0;
            var bestDifference = int.MaxValue;
            for (var value = 255; value >= 0; value--)
            {
                covered += histogram[value];
                var difference = Mathf.Abs(covered - targetCount);
                if (difference >= bestDifference) continue;
                bestDifference = difference;
                threshold = value;
            }

            for (var i = 0; i < pixels.Length; i++)
            {
                var pixel = pixels[i];
                var alpha = pixel.a >= threshold ? (byte)255 : (byte)0;
                pixels[i] = new Color32(pixel.r, pixel.g, pixel.b, alpha);
            }
        }

        private static Color32[] Downsample(Color32[] source, int sourceWidth, int sourceHeight, int targetWidth,
            int targetHeight, TextureContainerMipmapFilter filter)
        {
            var result = new Color32[targetWidth * targetHeight];
            var parallel = (long)targetWidth * targetHeight >= 65536;

            void ProcessRow(int y)
            {
                for (var x = 0; x < targetWidth; x++)
                {
                    result[y * targetWidth + x] = filter == TextureContainerMipmapFilter.Kaiser
                        ? FilterKaiser(source, sourceWidth, sourceHeight, targetWidth, targetHeight, x, y)
                        : FilterBox(source, sourceWidth, sourceHeight, targetWidth, targetHeight, x, y);
                }
            }

            if (parallel) System.Threading.Tasks.Parallel.For(0, targetHeight, ProcessRow);
            else for (var y = 0; y < targetHeight; y++) ProcessRow(y);
            return result;
        }

        private static Color32 FilterBox(Color32[] source, int sw, int sh, int tw, int th, int x, int y)
        {
            var startX = Mathf.Clamp(Mathf.FloorToInt((float)x * sw / tw), 0, sw - 1);
            var endX = Mathf.Clamp(Mathf.CeilToInt((float)(x + 1) * sw / tw) - 1, startX, sw - 1);
            var startY = Mathf.Clamp(Mathf.FloorToInt((float)y * sh / th), 0, sh - 1);
            var endY = Mathf.Clamp(Mathf.CeilToInt((float)(y + 1) * sh / th) - 1, startY, sh - 1);

            var sum = Vector4.zero;
            var count = 0;
            for (var sy = startY; sy <= endY; sy++)
            for (var sx = startX; sx <= endX; sx++)
            {
                var color = source[sy * sw + sx];
                var alpha = color.a / 255f;
                sum += new Vector4(color.r / 255f * alpha, color.g / 255f * alpha, color.b / 255f * alpha,
                    alpha);
                count++;
            }

            return ToColor(sum / count);
        }

        private static Color32 FilterKaiser(Color32[] source, int sw, int sh, int tw, int th, int x, int y)
        {
            var fx = (x + 0.5f) * sw / tw - 0.5f;
            var fy = (y + 0.5f) * sh / th - 0.5f;
            var baseX = Mathf.FloorToInt(fx);
            var baseY = Mathf.FloorToInt(fy);
            var tx = fx - baseX;
            var ty = fy - baseY;

            var sum = Vector4.zero;
            var weightSum = 0f;
            for (var j = -1; j <= 2; j++)
            {
                var wy = KaiserWeight(j - ty);
                for (var i = -1; i <= 2; i++)
                {
                    var weight = KaiserWeight(i - tx) * wy;
                    if (Mathf.Abs(weight) < 1e-6f) continue;
                    var sx = Mathf.Clamp(baseX + i, 0, sw - 1);
                    var sy = Mathf.Clamp(baseY + j, 0, sh - 1);
                    var color = source[sy * sw + sx];
                    var alpha = color.a / 255f;
                    sum += new Vector4(color.r / 255f * alpha, color.g / 255f * alpha, color.b / 255f * alpha,
                        alpha) * weight;
                    weightSum += weight;
                }
            }

            return Mathf.Abs(weightSum) < 1e-6f ? default : ToColor(sum / weightSum);
        }

        private static float KaiserWeight(float x)
        {
            const float radius = 2f;
            const float alpha = 3f;
            if (Mathf.Abs(x) >= radius) return 0f;
            var sinc = Mathf.Abs(x) < 1e-5f ? 1f : Mathf.Sin(Mathf.PI * x) / (Mathf.PI * x);
            var t = x / radius;
            var window = BesselI0(alpha * Mathf.Sqrt(Mathf.Max(0f, 1f - t * t))) / BesselI0(alpha);
            return sinc * window;
        }

        private static float BesselI0(float x)
        {
            var sum = 1f;
            var term = 1f;
            var halfX = x * 0.5f;
            for (var k = 1; k <= 12; k++)
            {
                term *= halfX / k;
                sum += term * term;
            }

            return sum;
        }

        private static Color32 ToColor(Vector4 value)
        {
            if (value.w <= 0f) return default;
            return new Color(
                Mathf.Clamp01(value.x / value.w),
                Mathf.Clamp01(value.y / value.w),
                Mathf.Clamp01(value.z / value.w),
                Mathf.Clamp01(value.w));
        }

        internal static void ApplyAlphaAndSwizzle(Color32[] pixels, TextureContainerAlphaSource alphaSource,
            TextureContainerSwizzle swizzleR, TextureContainerSwizzle swizzleG, TextureContainerSwizzle swizzleB,
            TextureContainerSwizzle swizzleA)
        {
            var needsAlpha = alphaSource != TextureContainerAlphaSource.FromInput;
            var needsSwizzle = swizzleR != TextureContainerSwizzle.R || swizzleG != TextureContainerSwizzle.G ||
                               swizzleB != TextureContainerSwizzle.B || swizzleA != TextureContainerSwizzle.A;
            if (!needsAlpha && !needsSwizzle) return;

            for (var i = 0; i < pixels.Length; i++)
            {
                var pixel = pixels[i];
                var r = pixel.r;
                var g = pixel.g;
                var b = pixel.b;
                var a = pixel.a;

                if (alphaSource == TextureContainerAlphaSource.None)
                    a = 255;
                else if (alphaSource == TextureContainerAlphaSource.FromGrayScale)
                    a = (byte)Mathf.RoundToInt(Mathf.Clamp(
                        0.299f * r + 0.587f * g + 0.114f * b, 0f, 255f));

                pixels[i] = new Color32(
                    Swizzle(swizzleR, r, g, b, a),
                    Swizzle(swizzleG, r, g, b, a),
                    Swizzle(swizzleB, r, g, b, a),
                    Swizzle(swizzleA, r, g, b, a));
            }
        }

        private static byte Swizzle(TextureContainerSwizzle source, byte r, byte g, byte b, byte a) => source switch
        {
            TextureContainerSwizzle.R => r,
            TextureContainerSwizzle.G => g,
            TextureContainerSwizzle.B => b,
            TextureContainerSwizzle.A => a,
            _ => 0
        };
    }
}
