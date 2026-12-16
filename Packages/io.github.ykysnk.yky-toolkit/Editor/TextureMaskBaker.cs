using System;
using System.Threading.Tasks;
using UnityEngine;

namespace io.github.ykysnk.ykyToolkit.Editor
{
    /// <summary>Packs up to four black-and-white mask textures into the R, G, B and A channels of one RGBA buffer.</summary>
    internal static class TextureMaskBaker
    {
        /// <summary>
        ///     Each channel reads the luminance of its mask (inverted when requested). Empty channels are 0. Width,
        ///     height, Max Size and Non-Power of 2 decide the output size, and resizing uses the container algorithm.
        /// </summary>
        internal static Color32[] Render(TextureMaskData data, TextureContainerPlatformSettings platform,
            out int width, out int height)
        {
            var options = data.options;
            var channels = new[] { data.r, data.g, data.b, data.a };
            var pixels = new Color32[4][];
            var sourceWidths = new int[4];
            var sourceHeights = new int[4];
            var present = new bool[4];

            var automaticWidth = 0;
            var automaticHeight = 0;
            var hasSource = false;

            for (var i = 0; i < 4; i++)
            {
                var texture = channels[i]?.ResolveTexture();
                if (texture == null) continue;

                pixels[i] = TextureContainerBaker.ReadPixels(texture, out var sw, out var sh);
                sourceWidths[i] = sw;
                sourceHeights[i] = sh;
                present[i] = true;

                if (!hasSource)
                {
                    automaticWidth = sw;
                    automaticHeight = sh;
                    hasSource = true;
                }
            }

            var desiredWidth = Mathf.Max(1, hasSource ? automaticWidth : 1);
            var desiredHeight = Mathf.Max(1, hasSource ? automaticHeight : 1);
            var (targetWidth, targetHeight) = TextureContainerTextureFactory.ComputeSize(desiredWidth, desiredHeight,
                platform.maxSize, options.npotScale);
            width = targetWidth;
            height = targetHeight;

            var output = new Color32[targetWidth * targetHeight];
            var algorithm = platform.resizeAlgorithm;
            var parallel = (long)targetWidth * targetHeight >= 65536;

            void ProcessRow(int y)
            {
                var cache = new Color32[4];
                for (var x = 0; x < targetWidth; x++)
                {
                    for (var i = 0; i < 4; i++)
                    {
                        cache[i] = SampleChannel(i, x, y, channels, pixels, sourceWidths, sourceHeights, present,
                            targetWidth, targetHeight, algorithm);
                    }

                    output[y * targetWidth + x] = new Color32(cache[0].r, cache[1].r, cache[2].r, cache[3].r);
                }
            }

            if (parallel)
                Parallel.For(0, targetHeight, ProcessRow);
            else
                for (var y = 0; y < targetHeight; y++)
                    ProcessRow(y);

            return output;
        }

        private static Color32 SampleChannel(int index, int x, int y, TextureMaskChannel[] channels,
            Color32[][] pixels, int[] sourceWidths, int[] sourceHeights, bool[] present, int width, int height,
            TextureContainerResizeAlgorithm algorithm)
        {
            if (!present[index]) return new Color32(0, 0, 0, 255);

            var color = sourceWidths[index] == width && sourceHeights[index] == height
                ? pixels[index][y * width + x]
                : TextureContainerBaker.SampleImage(pixels[index], sourceWidths[index], sourceHeights[index], width,
                    height, x, y, algorithm);

            var luminance = Mathf.Clamp(0.299f * color.r + 0.587f * color.g + 0.114f * color.b, 0f, 255f);
            var value = (byte)Mathf.RoundToInt(luminance);
            if (channels[index]?.invert == true) value = (byte)(255 - value);
            return new Color32(value, value, value, 255);
        }
    }
}
