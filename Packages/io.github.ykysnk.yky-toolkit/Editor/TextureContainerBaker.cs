using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using io.github.ykysnk.utils;
using UnityEditor;
using UnityEngine;
using Object = UnityEngine.Object;

namespace io.github.ykysnk.ykyToolkit.Editor
{
    /// <summary>Merges the enabled layers of a texture container into one RGBA pixel buffer.</summary>
    internal static class TextureContainerBaker
    {
        /// <summary>Layers that are enabled and have a texture, in compositing order (first is the base).</summary>
        internal static List<TextureContainerLayer> EnabledLayers(IEnumerable<TextureContainerLayer> layers) =>
            layers.Where(layer => layer != null && layer.enabled && layer.ResolveTexture() != null).ToList();

        /// <summary>Merges the enabled layers in list order.</summary>
        internal static Color32[] Render(TextureContainerData data, out int width, out int height)
        {
            var enabled = EnabledLayers(data.layers);
            if (enabled.Count == 0) throw new InvalidOperationException("The container has no enabled layers.");

            Color32[]? output = null;
            width = 0;
            height = 0;

            foreach (var layer in enabled)
            {
                var texture = layer.ResolveTexture();
                if (texture == null) continue;

                var source = ReadPixels(texture, out var sourceWidth, out var sourceHeight);
                if (output == null)
                {
                    width = data.width > 0 ? data.width : Mathf.Max(1, sourceWidth);
                    height = data.height > 0 ? data.height : Mathf.Max(1, sourceHeight);
                    output = new Color32[width * height];
                }

                var sameSize = sourceWidth == width && sourceHeight == height;
                var opacity = Mathf.Clamp01(layer.opacity);

                for (var y = 0; y < height; y++)
                {
                    for (var x = 0; x < width; x++)
                    {
                        var index = y * width + x;
                        var sourceColor = sameSize
                            ? source[index]
                            : SampleBilinear(source, sourceWidth, sourceHeight, width, height, x, y);

                        var adjusted = AdjustColor(sourceColor, layer);
                        var srcA = (layer.useTextureAlpha ? sourceColor.a / 255f : 1f) * opacity *
                                   Mathf.Clamp01(layer.tint.a);
                        var dst = output[index];
                        var dstA = dst.a / 255f;

                        if (srcA <= 0f)
                        {
                            output[index] = dst;
                            continue;
                        }

                        var srcR = adjusted.x;
                        var srcG = adjusted.y;
                        var srcB = adjusted.z;
                        var dstR = dst.r / 255f;
                        var dstG = dst.g / 255f;
                        var dstB = dst.b / 255f;

                        Blend(layer.blendMode, dstR, dstG, dstB, srcR, srcG, srcB, out var mixR, out var mixG,
                            out var mixB);

                        var outA = srcA + dstA * (1f - srcA);
                        if (outA <= 0f)
                        {
                            output[index] = default;
                            continue;
                        }

                        var srcWeight = srcA * (1f - dstA);
                        var mixWeight = srcA * dstA;
                        var dstWeight = (1f - srcA) * dstA;

                        output[index] = new Color32(
                            ToByte((srcWeight * srcR + mixWeight * mixR + dstWeight * dstR) / outA),
                            ToByte((srcWeight * srcG + mixWeight * mixG + dstWeight * dstG) / outA),
                            ToByte((srcWeight * srcB + mixWeight * mixB + dstWeight * dstB) / outA),
                            ToByte(outA));
                    }
                }
            }

            return output ?? throw new InvalidOperationException("The container has no enabled layers.");
        }

        private static Vector3 AdjustColor(Color32 pixel, TextureContainerLayer layer)
        {
            var r = pixel.r / 255f;
            var g = pixel.g / 255f;
            var b = pixel.b / 255f;

            var tint = layer.tint;
            if (!Mathf.Approximately(tint.r, 1f) || !Mathf.Approximately(tint.g, 1f) ||
                !Mathf.Approximately(tint.b, 1f))
            {
                r = Mathf.Clamp01(r * tint.r);
                g = Mathf.Clamp01(g * tint.g);
                b = Mathf.Clamp01(b * tint.b);
            }

            if (!Mathf.Approximately(layer.hue, 0f) || !Mathf.Approximately(layer.saturation, 1f) ||
                !Mathf.Approximately(layer.value, 1f))
            {
                var max = Mathf.Max(r, Mathf.Max(g, b));
                var min = Mathf.Min(r, Mathf.Min(g, b));
                var delta = max - min;
                var h = 0f;
                if (delta > 1e-6f)
                {
                    if (max == r)
                        h = (g - b) / delta;
                    else if (max == g)
                        h = (b - r) / delta + 2f;
                    else
                        h = (r - g) / delta + 4f;
                    h /= 6f;
                    if (h < 0f) h += 1f;
                }

                var s = max <= 1e-6f ? 0f : delta / max;
                var v = max;

                h = Mathf.Repeat(h + layer.hue / 360f, 1f);
                s = Mathf.Clamp01(s * layer.saturation);
                v = Mathf.Clamp01(v * layer.value);

                if (s <= 1e-6f)
                {
                    r = g = b = v;
                }
                else
                {
                    var sector = Mathf.FloorToInt(h * 6f);
                    var f = h * 6f - sector;
                    var p = v * (1f - s);
                    var q = v * (1f - s * f);
                    var t = v * (1f - s * (1f - f));
                    switch (sector % 6)
                    {
                        case 0: r = v; g = t; b = p; break;
                        case 1: r = q; g = v; b = p; break;
                        case 2: r = p; g = v; b = t; break;
                        case 3: r = p; g = q; b = v; break;
                        case 4: r = t; g = p; b = v; break;
                        default: r = v; g = p; b = q; break;
                    }
                }
            }

            if (layer.gamma > 0.0001f && !Mathf.Approximately(layer.gamma, 1f))
            {
                var inverseGamma = 1f / layer.gamma;
                r = Mathf.Pow(Mathf.Clamp01(r), inverseGamma);
                g = Mathf.Pow(Mathf.Clamp01(g), inverseGamma);
                b = Mathf.Pow(Mathf.Clamp01(b), inverseGamma);
            }

            return new Vector3(Mathf.Clamp01(r), Mathf.Clamp01(g), Mathf.Clamp01(b));
        }

        private static void Blend(TextureContainerBlendMode mode, float dstR, float dstG, float dstB, float srcR,
            float srcG, float srcB, out float outR, out float outG, out float outB)
        {
            switch (mode)
            {
                case TextureContainerBlendMode.Multiply:
                    outR = dstR * srcR;
                    outG = dstG * srcG;
                    outB = dstB * srcB;
                    return;
                case TextureContainerBlendMode.Add:
                    outR = Mathf.Min(1f, dstR + srcR);
                    outG = Mathf.Min(1f, dstG + srcG);
                    outB = Mathf.Min(1f, dstB + srcB);
                    return;
                case TextureContainerBlendMode.Screen:
                    outR = 1f - (1f - dstR) * (1f - srcR);
                    outG = 1f - (1f - dstG) * (1f - srcG);
                    outB = 1f - (1f - dstB) * (1f - srcB);
                    return;
                case TextureContainerBlendMode.Overlay:
                    outR = Overlay(dstR, srcR);
                    outG = Overlay(dstG, srcG);
                    outB = Overlay(dstB, srcB);
                    return;
                case TextureContainerBlendMode.Darken:
                    outR = Mathf.Min(dstR, srcR);
                    outG = Mathf.Min(dstG, srcG);
                    outB = Mathf.Min(dstB, srcB);
                    return;
                case TextureContainerBlendMode.Lighten:
                    outR = Mathf.Max(dstR, srcR);
                    outG = Mathf.Max(dstG, srcG);
                    outB = Mathf.Max(dstB, srcB);
                    return;
                case TextureContainerBlendMode.Difference:
                    outR = Mathf.Abs(dstR - srcR);
                    outG = Mathf.Abs(dstG - srcG);
                    outB = Mathf.Abs(dstB - srcB);
                    return;
                case TextureContainerBlendMode.Subtract:
                    outR = Mathf.Max(0f, dstR - srcR);
                    outG = Mathf.Max(0f, dstG - srcG);
                    outB = Mathf.Max(0f, dstB - srcB);
                    return;
                default:
                    outR = srcR;
                    outG = srcG;
                    outB = srcB;
                    return;
            }
        }

        private static float Overlay(float backdrop, float source) =>
            backdrop < 0.5f ? 2f * backdrop * source : 1f - 2f * (1f - backdrop) * (1f - source);

        private static byte ToByte(float value) =>
            (byte)Mathf.RoundToInt(Mathf.Clamp01(value) * 255f);

        internal static Color32 SampleBilinear(Color32[] source, int sourceWidth, int sourceHeight, int targetWidth,
            int targetHeight, int x, int y)
        {
            var fx = (x + 0.5f) * sourceWidth / targetWidth - 0.5f;
            var fy = (y + 0.5f) * sourceHeight / targetHeight - 0.5f;
            var x0 = Mathf.FloorToInt(fx);
            var y0 = Mathf.FloorToInt(fy);
            var tx = fx - x0;
            var ty = fy - y0;

            var c00 = ToPremultiplied(At(source, sourceWidth, sourceHeight, x0, y0));
            var c10 = ToPremultiplied(At(source, sourceWidth, sourceHeight, x0 + 1, y0));
            var c01 = ToPremultiplied(At(source, sourceWidth, sourceHeight, x0, y0 + 1));
            var c11 = ToPremultiplied(At(source, sourceWidth, sourceHeight, x0 + 1, y0 + 1));

            var top = Vector4.Lerp(c00, c10, tx);
            var bottom = Vector4.Lerp(c01, c11, tx);
            var value = Vector4.Lerp(top, bottom, ty);

            if (value.w <= 0f) return default;
            return new Color(
                value.x / value.w,
                value.y / value.w,
                value.z / value.w,
                value.w);
        }

        private static Vector4 ToPremultiplied(Color32 color)
        {
            var alpha = color.a / 255f;
            return new Vector4(color.r / 255f * alpha, color.g / 255f * alpha, color.b / 255f * alpha, alpha);
        }

        private static Color32 At(Color32[] source, int width, int height, int x, int y)
        {
            x = Mathf.Clamp(x, 0, width - 1);
            y = Mathf.Clamp(y, 0, height - 1);
            return source[y * width + x];
        }

        /// <summary>
        ///     Reads straight RGBA bytes from a texture. PNG/JPEG assets are decoded from the file first so the result
        ///     has the full source resolution even when the imported texture is downscaled or not readable; other
        ///     textures fall back to a GPU copy.
        /// </summary>
        internal static Color32[] ReadPixels(Texture2D texture, out int width, out int height)
        {
            var path = AssetDatabase.GetAssetPath(texture);
            if (!string.IsNullOrEmpty(path) && TryDecodeSourceFile(path, out var decoded, out width, out height))
                return decoded;

            if (texture.isReadable)
            {
                try
                {
                    width = texture.width;
                    height = texture.height;
                    return texture.GetPixels32();
                }
                catch (UnityException)
                {
                    // Fall through to the GPU copy for textures whose readable flag changes between calls.
                }
            }

            width = Mathf.Max(1, texture.width);
            height = Mathf.Max(1, texture.height);

            var previous = RenderTexture.active;
            var temporary = RenderTexture.GetTemporary(width, height, 0,
                RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB);
            var copy = new Texture2D(width, height, TextureFormat.RGBA32, false);
            try
            {
                Graphics.Blit(texture, temporary);
                RenderTexture.active = temporary;
                copy.ReadPixels(new Rect(0, 0, width, height), 0, 0, false);
                copy.Apply(false, false);
                return copy.GetPixels32();
            }
            finally
            {
                RenderTexture.active = previous;
                RenderTexture.ReleaseTemporary(temporary);
                Object.DestroyImmediate(copy);
            }
        }

        private static bool TryDecodeSourceFile(string path, out Color32[] pixels, out int width, out int height)
        {
            pixels = Array.Empty<Color32>();
            width = 0;
            height = 0;

            var extension = Path.GetExtension(path).ToLowerInvariant();
            if (extension != ".png" && extension != ".jpg" && extension != ".jpeg") return false;

            var fullPath = ToFullPath(path);
            if (!File.Exists(fullPath)) return false;

            var decoded = new Texture2D(2, 2, TextureFormat.RGBA32, false, false);
            try
            {
                if (!decoded.LoadImage(File.ReadAllBytes(fullPath), false)) return false;
                width = decoded.width;
                height = decoded.height;
                pixels = decoded.GetPixels32();
                return true;
            }
            catch (Exception e)
            {
                Utils.LogWarning(nameof(TextureContainerBaker),
                    $"Failed to decode {path} from its file, falling back to the texture: {e.Message}");
                return false;
            }
            finally
            {
                Object.DestroyImmediate(decoded);
            }
        }

        private static string ToFullPath(string projectRelativePath)
        {
            if (Path.IsPathRooted(projectRelativePath)) return projectRelativePath;
            var project = Directory.GetParent(Application.dataPath)?.FullName ?? "";
            return Path.Combine(project, projectRelativePath);
        }
    }
}
