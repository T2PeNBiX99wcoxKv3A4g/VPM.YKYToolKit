using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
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

        /// <summary>Merges the enabled layers in list order using the resolved platform settings.</summary>
        internal static Color32[] Render(TextureContainerData data, TextureContainerPlatformSettings platform,
            out int width, out int height)
        {
            var enabled = EnabledLayers(data.layers);
            if (enabled.Count == 0) throw new InvalidOperationException("The container has no enabled layers.");

            var firstTexture = enabled[0].ResolveTexture();
            if (firstTexture == null) throw new InvalidOperationException("The container has no enabled layers.");

            var options = data.options;
            var firstSource = ReadPixels(firstTexture, out var firstWidth, out var firstHeight);
            var (targetWidth, targetHeight) = TextureContainerTextureFactory.ComputeSize(firstWidth, firstHeight,
                platform.maxSize, options.npotScale);
            width = targetWidth;
            height = targetHeight;

            var output = new Color32[targetWidth * targetHeight];
            var algorithm = platform.resizeAlgorithm;
            var parallel = (long)targetWidth * targetHeight >= 65536;

            for (var layerIndex = 0; layerIndex < enabled.Count; layerIndex++)
            {
                var layer = enabled[layerIndex];
                var texture = layer.ResolveTexture();
                if (texture == null) continue;

                Color32[] source;
                int sourceWidth;
                int sourceHeight;
                if (layerIndex == 0)
                {
                    source = firstSource;
                    sourceWidth = firstWidth;
                    sourceHeight = firstHeight;
                }
                else
                {
                    source = ReadPixels(texture, out sourceWidth, out sourceHeight);
                }

                var sameSize = sourceWidth == targetWidth && sourceHeight == targetHeight;
                var opacity = Mathf.Clamp01(layer.opacity);
                var transform = LayerTransform.Create(layer, targetWidth, targetHeight);

                Color32[]? maskSource = null;
                var maskWidth = 0;
                var maskHeight = 0;
                var maskStrength = Mathf.Clamp01(layer.maskStrength);
                if (layer.useMask && maskStrength > 0f)
                {
                    var maskTexture = layer.ResolveMask();
                    if (maskTexture != null)
                        maskSource = ReadPixels(maskTexture, out maskWidth, out maskHeight);
                }
                var maskSameSize = maskSource != null && maskWidth == targetWidth && maskHeight == targetHeight;

                void ProcessRow(int y)
                {
                    for (var x = 0; x < targetWidth; x++)
                    {
                        var index = y * targetWidth + x;
                        var sourceColor = transform.IsIdentity && sameSize
                            ? source[index]
                            : transform.IsIdentity
                                ? SampleImage(source, sourceWidth, sourceHeight, targetWidth, targetHeight, x, y,
                                    algorithm)
                                : transform.Sample(source, sourceWidth, sourceHeight, targetWidth, targetHeight, x,
                                    y, algorithm);

                        var maskAmount = 1f;
                        if (maskSource != null)
                        {
                            var maskColor = transform.IsIdentity && maskSameSize
                                ? maskSource[index]
                                : transform.IsIdentity
                                    ? SampleImage(maskSource, maskWidth, maskHeight, targetWidth, targetHeight, x, y,
                                        algorithm)
                                    : transform.Sample(maskSource, maskWidth, maskHeight, targetWidth, targetHeight, x,
                                        y, algorithm);
                            var luminance = (0.299f * maskColor.r + 0.587f * maskColor.g +
                                             0.114f * maskColor.b) / 255f;
                            var rawMask = Mathf.Clamp01(luminance) * (maskColor.a / 255f);
                            maskAmount = Mathf.Lerp(1f, rawMask, maskStrength);
                        }

                        var adjusted = AdjustColor(sourceColor, layer);
                        var dst = output[index];
                        var dstA = dst.a / 255f;
                        var srcA = (layer.useTextureAlpha ? sourceColor.a / 255f : 1f) * opacity *
                                   Mathf.Clamp01(layer.tint.a) * maskAmount;
                        if (layerIndex > 0 && layer.clipToLayerBelow) srcA *= dstA;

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

                if (parallel)
                    Parallel.For(0, targetHeight, ProcessRow);
                else
                    for (var y = 0; y < targetHeight; y++)
                        ProcessRow(y);
            }

            return output;
        }

        private static float Luminance(Vector3 color) =>
            0.299f * color.x + 0.587f * color.y + 0.114f * color.z;

        private static float EdgeSmoothStep(float edge0, float edge1, float value)
        {
            var t = Mathf.Clamp01((value - edge0) / (edge1 - edge0));
            return t * t * (3f - 2f * t);
        }

        /// <summary>
        ///     Moves pixels sharing the source color's chroma direction toward the target color. Chroma is decomposed
        ///     into a scale on the source chroma axis plus an achromatic (white/shadow) term so dark and highlighted
        ///     variants keep their luminance relationship instead of all being pushed by the same RGB offset.
        /// </summary>
        private static Vector3 ApplyColorMatch(Vector3 pixel, Vector3 source, Vector3 target)
        {
            var pixelLuma = Luminance(pixel);
            var sourceLuma = Luminance(source);
            var pixelChroma = pixel - new Vector3(pixelLuma, pixelLuma, pixelLuma);
            var sourceChroma = source - new Vector3(sourceLuma, sourceLuma, sourceLuma);
            var sourceChromaSquared = Vector3.Dot(sourceChroma, sourceChroma);

            if (sourceChromaSquared <= 1e-6f)
            {
                // Neutral source maps neutral pixels while preserving their brightness ratio.
                var neutralWeight = 1f - EdgeSmoothStep(0.06f, 0.28f, pixelChroma.magnitude);
                if (neutralWeight <= 0f) return pixel;
                var ratio = sourceLuma > 1e-4f ? pixelLuma / sourceLuma : pixelLuma;
                var neutralMatched = new Vector3(target.x * ratio, target.y * ratio, target.z * ratio);
                return Vector3.Lerp(pixel, neutralMatched, neutralWeight);
            }

            var axisScale = Vector3.Dot(pixelChroma, sourceChroma) / sourceChromaSquared;
            if (axisScale <= 0f) return pixel;
            var residual = pixelChroma - sourceChroma * axisScale;
            var weight = 1f - EdgeSmoothStep(0.06f, 0.32f, residual.magnitude);
            if (weight <= 0f) return pixel;

            var achromatic = pixelLuma - sourceLuma * axisScale;
            var matched = target * axisScale + new Vector3(achromatic, achromatic, achromatic);
            return Vector3.Lerp(pixel, matched, weight);
        }

        private static Vector3 AdjustColor(Color32 pixel, TextureContainerLayer layer)
        {
            var r = pixel.r / 255f;
            var g = pixel.g / 255f;
            var b = pixel.b / 255f;

            if (layer.useColorMatch && layer.colorMatchStrength > 0f)
            {
                var source = new Vector3(layer.colorMatchSource.r, layer.colorMatchSource.g,
                    layer.colorMatchSource.b);
                var target = new Vector3(layer.colorMatchTarget.r, layer.colorMatchTarget.g,
                    layer.colorMatchTarget.b);
                var color = new Vector3(r, g, b);
                color = ApplyColorMatch(color, source, target);
                color = Vector3.Lerp(new Vector3(r, g, b), color,
                    Mathf.Clamp01(layer.colorMatchStrength));
                r = Mathf.Clamp01(color.x);
                g = Mathf.Clamp01(color.y);
                b = Mathf.Clamp01(color.z);
            }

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
                case TextureContainerBlendMode.HardLight:
                    outR = HardLight(dstR, srcR);
                    outG = HardLight(dstG, srcG);
                    outB = HardLight(dstB, srcB);
                    return;
                case TextureContainerBlendMode.SoftLight:
                    outR = SoftLight(dstR, srcR);
                    outG = SoftLight(dstG, srcG);
                    outB = SoftLight(dstB, srcB);
                    return;
                case TextureContainerBlendMode.ColorDodge:
                    outR = ColorDodge(dstR, srcR);
                    outG = ColorDodge(dstG, srcG);
                    outB = ColorDodge(dstB, srcB);
                    return;
                case TextureContainerBlendMode.ColorBurn:
                    outR = ColorBurn(dstR, srcR);
                    outG = ColorBurn(dstG, srcG);
                    outB = ColorBurn(dstB, srcB);
                    return;
                case TextureContainerBlendMode.Exclusion:
                    outR = Exclusion(dstR, srcR);
                    outG = Exclusion(dstG, srcG);
                    outB = Exclusion(dstB, srcB);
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

        private static float HardLight(float backdrop, float source) =>
            source < 0.5f ? 2f * backdrop * source : 1f - 2f * (1f - backdrop) * (1f - source);

        private static float SoftLight(float backdrop, float source)
        {
            if (source <= 0.5f) return backdrop - (1f - 2f * source) * backdrop * (1f - backdrop);
            var d = backdrop <= 0.25f
                ? ((16f * backdrop - 12f) * backdrop + 4f) * backdrop
                : Mathf.Sqrt(backdrop);
            return backdrop + (2f * source - 1f) * (d - backdrop);
        }

        private static float ColorDodge(float backdrop, float source)
        {
            if (source >= 1f) return 1f;
            return Mathf.Min(1f, backdrop / (1f - source));
        }

        private static float ColorBurn(float backdrop, float source)
        {
            if (source <= 0f) return 0f;
            return 1f - Mathf.Min(1f, (1f - backdrop) / source);
        }

        private static float Exclusion(float backdrop, float source) =>
            backdrop + source - 2f * backdrop * source;

        private static byte ToByte(float value) =>
            (byte)Mathf.RoundToInt(Mathf.Clamp01(value) * 255f);

        internal static Color32 SampleImage(Color32[] source, int sourceWidth, int sourceHeight, int targetWidth,
            int targetHeight, int x, int y, TextureContainerResizeAlgorithm algorithm)
        {
            var fx = (x + 0.5f) * sourceWidth / targetWidth - 0.5f;
            var fy = (y + 0.5f) * sourceHeight / targetHeight - 0.5f;
            return SampleAt(source, sourceWidth, sourceHeight, fx, fy, algorithm);
        }

        private static Color32 SampleAt(Color32[] source, int sourceWidth, int sourceHeight, float fx, float fy,
            TextureContainerResizeAlgorithm algorithm) =>
            algorithm == TextureContainerResizeAlgorithm.Mitchell
                ? SampleMitchellAt(source, sourceWidth, sourceHeight, fx, fy)
                : SampleBilinearAt(source, sourceWidth, sourceHeight, fx, fy);

        private static Color32 SampleMitchellAt(Color32[] source, int sourceWidth, int sourceHeight, float fx,
            float fy)
        {
            var baseX = Mathf.FloorToInt(fx);
            var baseY = Mathf.FloorToInt(fy);
            var tx = fx - baseX;
            var ty = fy - baseY;

            var sum = Vector4.zero;
            var weightSum = 0f;

            for (var j = -1; j <= 2; j++)
            {
                var wy = MitchellKernel(j - ty);
                if (wy == 0f) continue;

                for (var i = -1; i <= 2; i++)
                {
                    var weight = MitchellKernel(i - tx) * wy;
                    if (weight == 0f) continue;

                    var color = At(source, sourceWidth, sourceHeight, baseX + i, baseY + j);
                    var alpha = color.a / 255f;
                    sum += new Vector4(color.r / 255f * alpha, color.g / 255f * alpha, color.b / 255f * alpha,
                        alpha) * weight;
                    weightSum += weight;
                }
            }

            if (Mathf.Abs(weightSum) < 1e-6f) return default;
            var a = sum.w / weightSum;
            if (a <= 0f) return default;

            return new Color(
                Mathf.Clamp01(sum.x / weightSum / a),
                Mathf.Clamp01(sum.y / weightSum / a),
                Mathf.Clamp01(sum.z / weightSum / a),
                Mathf.Clamp01(a));
        }

        private static float MitchellKernel(float x)
        {
            x = Mathf.Abs(x);
            const float b = 1f / 3f;
            const float c = 1f / 3f;
            var x2 = x * x;
            var x3 = x2 * x;
            if (x < 1f)
                return ((12f - 9f * b - 6f * c) * x3 + (-18f + 12f * b + 6f * c) * x2 + (6f - 2f * b)) / 6f;
            if (x < 2f)
                return ((-b - 6f * c) * x3 + (6f * b + 30f * c) * x2 + (-12f * b - 48f * c) * x +
                        (8f * b + 24f * c)) / 6f;
            return 0f;
        }

        internal static Color32 SampleBilinear(Color32[] source, int sourceWidth, int sourceHeight, int targetWidth,
            int targetHeight, int x, int y)
        {
            var fx = (x + 0.5f) * sourceWidth / targetWidth - 0.5f;
            var fy = (y + 0.5f) * sourceHeight / targetHeight - 0.5f;
            return SampleBilinearAt(source, sourceWidth, sourceHeight, fx, fy);
        }

        private static Color32 SampleBilinearAt(Color32[] source, int sourceWidth, int sourceHeight, float fx,
            float fy)
        {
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

        /// <summary>Precomputed per-layer placement used to sample a transformed layer pixel by pixel.</summary>
        private readonly struct LayerTransform
        {
            private readonly float _offsetX;
            private readonly float _offsetY;
            private readonly float _scaleX;
            private readonly float _scaleY;
            private readonly float _cos;
            private readonly float _sin;
            private readonly bool _flipX;
            private readonly bool _flipY;

            public bool IsIdentity { get; }

            private LayerTransform(TextureContainerLayer layer, int targetWidth, int targetHeight)
            {
                _offsetX = layer.offsetX * targetWidth;
                _offsetY = layer.offsetY * targetHeight;
                _scaleX = Mathf.Max(0.001f, Mathf.Abs(layer.scaleX));
                _scaleY = Mathf.Max(0.001f, Mathf.Abs(layer.scaleY));
                var radians = layer.rotation * Mathf.Deg2Rad;
                _cos = Mathf.Cos(radians);
                _sin = Mathf.Sin(radians);
                _flipX = layer.flipX;
                _flipY = layer.flipY;
                IsIdentity = Mathf.Approximately(layer.offsetX, 0f) &&
                             Mathf.Approximately(layer.offsetY, 0f) &&
                             Mathf.Approximately(layer.scaleX, 1f) &&
                             Mathf.Approximately(layer.scaleY, 1f) &&
                             Mathf.Approximately(layer.rotation, 0f) &&
                             !layer.flipX && !layer.flipY;
            }

            public static LayerTransform Create(TextureContainerLayer layer, int targetWidth, int targetHeight) =>
                new(layer, targetWidth, targetHeight);

            public Color32 Sample(Color32[] source, int sourceWidth, int sourceHeight, int targetWidth,
                int targetHeight, int x, int y, TextureContainerResizeAlgorithm algorithm)
            {
                var dx = x + 0.5f - targetWidth * 0.5f - _offsetX;
                var dy = y + 0.5f - targetHeight * 0.5f - _offsetY;

                var rotatedX = dx * _cos + dy * _sin;
                var rotatedY = -dx * _sin + dy * _cos;
                rotatedX /= _scaleX;
                rotatedY /= _scaleY;
                if (_flipX) rotatedX = -rotatedX;
                if (_flipY) rotatedY = -rotatedY;

                var sourceX = sourceWidth * 0.5f + rotatedX * sourceWidth / targetWidth;
                var sourceY = sourceHeight * 0.5f + rotatedY * sourceHeight / targetHeight;
                if (sourceX < 0f || sourceX >= sourceWidth || sourceY < 0f || sourceY >= sourceHeight)
                    return default;

                return SampleAt(source, sourceWidth, sourceHeight, sourceX - 0.5f, sourceY - 0.5f, algorithm);
            }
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
