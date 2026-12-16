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

        internal static Texture2D Create(string name, Color32[] pixels, int width, int height, bool sRGBColor,
            bool alphaIsTransparency, bool mipmaps, TextureWrapMode wrapMode, FilterMode filterMode, int anisoLevel,
            TextureContainerCompression compression, TextureCompressionQuality compressionQuality,
            TextureContainerAlphaSource alphaSource, TextureContainerSwizzle swizzleR, TextureContainerSwizzle swizzleG,
            TextureContainerSwizzle swizzleB, TextureContainerSwizzle swizzleA, bool readable)
        {
            ApplyAlphaAndSwizzle(pixels, alphaSource, swizzleR, swizzleG, swizzleB, swizzleA);

            var texture = new Texture2D(width, height, TextureFormat.RGBA32, mipmaps, !sRGBColor)
            {
                name = name,
                wrapMode = wrapMode,
                filterMode = filterMode,
                anisoLevel = Mathf.Clamp(anisoLevel, 0, 16),
                alphaIsTransparency = alphaIsTransparency
            };
            texture.SetPixels32(pixels);
            texture.Apply(mipmaps, false);

            // Only formats verified in this Editor are passed to the native compressor; unsupported formats can
            // crash the Editor. Tiny textures are left uncompressed because block compression needs 4x4 blocks.
            if (compression != TextureContainerCompression.None && width >= 4 && height >= 4)
            {
                var format = compression switch
                {
                    TextureContainerCompression.DXT1 => TextureFormat.DXT1,
                    TextureContainerCompression.DXT5 => TextureFormat.DXT5,
                    TextureContainerCompression.BC7 => TextureFormat.BC7,
                    _ => TextureFormat.RGBA32
                };
                EditorUtility.CompressTexture(texture, format, compressionQuality);
            }

            if (!readable)
                texture.Apply(false, true);

            return texture;
        }

        private static void ApplyAlphaAndSwizzle(Color32[] pixels, TextureContainerAlphaSource alphaSource,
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
