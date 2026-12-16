using System;
using UnityEngine;

namespace io.github.ykysnk.ykyToolkit.Editor
{
    /// <summary>Packs up to four black-and-white mask textures into the R, G, B and A channels of one RGBA buffer.</summary>
    internal static class TextureMaskBaker
    {
        /// <summary>
        ///     Each channel reads the luminance of its mask (inverted when requested). Empty channels are 0. A custom
        ///     width/height resamples the masks; otherwise the first assigned mask sets the output size.
        /// </summary>
        internal static Color32[] Render(TextureMaskData data, out int width, out int height)
        {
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

            width = data.width > 0 ? data.width : Mathf.Max(1, hasSource ? automaticWidth : 1);
            height = data.height > 0 ? data.height : Mathf.Max(1, hasSource ? automaticHeight : 1);

            var output = new Color32[width * height];
            var cache = new Color32[4];

            for (var y = 0; y < height; y++)
            {
                for (var x = 0; x < width; x++)
                {
                    for (var i = 0; i < 4; i++)
                    {
                        cache[i] = SampleChannel(i, x, y, channels, pixels, sourceWidths, sourceHeights, present,
                            width, height);
                    }

                    output[y * width + x] = new Color32(cache[0].r, cache[1].r, cache[2].r, cache[3].r);
                }
            }

            return output;
        }

        private static Color32 SampleChannel(int index, int x, int y, TextureMaskChannel[] channels,
            Color32[][] pixels, int[] sourceWidths, int[] sourceHeights, bool[] present, int width, int height)
        {
            if (!present[index]) return new Color32(0, 0, 0, 255);

            var color = sourceWidths[index] == width && sourceHeights[index] == height
                ? pixels[index][y * width + x]
                : TextureContainerBaker.SampleBilinear(pixels[index], sourceWidths[index], sourceHeights[index], width,
                    height, x, y);

            var luminance = Mathf.Clamp(0.299f * color.r + 0.587f * color.g + 0.114f * color.b, 0f, 255f);
            var value = (byte)Mathf.RoundToInt(luminance);
            if (channels[index]?.invert == true) value = (byte)(255 - value);
            return new Color32(value, value, value, 255);
        }
    }
}
