using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEngine;
using Object = UnityEngine.Object;

namespace io.github.ykysnk.ykyToolkit.Editor
{
    /// <summary>Merges the enabled layers of a <see cref="TextureContainer" /> into a PNG asset in the project.</summary>
    internal static class TextureContainerBaker
    {
        private const string DefaultSuffix = "_Baked";

        /// <summary>Project-relative path the container bakes to, or empty when the container is not a project asset.</summary>
        internal static string ResolveOutputPath(TextureContainer container)
        {
            if (!string.IsNullOrWhiteSpace(container.outputPath))
                return container.outputPath.Replace('\\', '/');

            var assetPath = AssetDatabase.GetAssetPath(container);
            if (string.IsNullOrEmpty(assetPath)) return "";

            var directory = Path.GetDirectoryName(assetPath)?.Replace('\\', '/') ?? "";
            var name = Path.GetFileNameWithoutExtension(assetPath);
            if (string.IsNullOrEmpty(name)) name = "TextureContainer";
            return string.IsNullOrEmpty(directory)
                ? $"{name}{DefaultSuffix}.png"
                : $"{directory}/{name}{DefaultSuffix}.png";
        }

        internal static List<TextureContainerLayer> EnabledLayers(TextureContainer container) =>
            container.layers.Where(layer => layer != null && layer.enabled && layer.texture != null).ToList();

        internal static bool TryBake(TextureContainer container, out Texture2D? output, out string error)
        {
            output = null;
            error = "";

            try
            {
                if (EnabledLayers(container).Count == 0)
                {
                    error = "label.texture_container.error_no_layers";
                    return false;
                }

                var path = ResolveOutputPath(container);
                if (string.IsNullOrEmpty(path))
                {
                    error = "label.texture_container.error_no_output";
                    return false;
                }

                if (container.layers.Any(layer => layer != null && layer.texture != null &&
                                                  string.Equals(AssetDatabase.GetAssetPath(layer.texture), path,
                                                      StringComparison.OrdinalIgnoreCase)))
                {
                    error = "label.texture_container.error_output_is_layer";
                    return false;
                }

                var pixels = Render(container, out var width, out var height);
                var fullPath = ToFullPath(path);
                var directory = Path.GetDirectoryName(fullPath);
                if (!string.IsNullOrEmpty(directory)) Directory.CreateDirectory(directory);

                var existed = File.Exists(fullPath);
                var texture = new Texture2D(width, height, TextureFormat.RGBA32, false);
                try
                {
                    texture.SetPixels32(pixels);
                    texture.Apply();
                    File.WriteAllBytes(fullPath, texture.EncodeToPNG());
                }
                finally
                {
                    Object.DestroyImmediate(texture);
                }

                container.outputPath = path;
                EditorUtility.SetDirty(container);

                if (!existed)
                {
                    AssetDatabase.ImportAsset(path, ImportAssetOptions.ForceUpdate);
                    if (AssetImporter.GetAtPath(path) is TextureImporter importer)
                    {
                        importer.textureType = TextureImporterType.Default;
                        importer.sRGBTexture = true;
                        importer.alphaIsTransparency = true;
                        importer.mipmapEnabled = true;
                        importer.npotScale = TextureImporterNPOTScale.None;
                        importer.maxTextureSize = RequiredMaxTextureSize(width, height);
                        importer.SaveAndReimport();
                    }
                }
                else
                {
                    AssetDatabase.ImportAsset(path, ImportAssetOptions.ForceUpdate);
                    // Keep the user's import settings, but never let the imported texture be downscaled below the
                    // baked resolution when the container grew since the first bake.
                    if (AssetImporter.GetAtPath(path) is TextureImporter existing &&
                        existing.maxTextureSize < RequiredMaxTextureSize(width, height))
                    {
                        existing.maxTextureSize = RequiredMaxTextureSize(width, height);
                        existing.SaveAndReimport();
                    }
                }

                AssetDatabase.SaveAssets();
                output = AssetDatabase.LoadAssetAtPath<Texture2D>(path);
                if (output != null) return true;

                error = "label.texture_container.error_import";
                return false;
            }
            catch (Exception e)
            {
                error = e.Message;
                Debug.LogException(e);
                return false;
            }
        }

        /// <summary>Merges the enabled layers from bottom to top. The first enabled layer sets the canvas size.</summary>
        internal static Color32[] Render(TextureContainer container, out int width, out int height)
        {
            var layers = EnabledLayers(container);
            if (layers.Count == 0) throw new InvalidOperationException("The container has no enabled layers.");

            Color32[]? output = null;
            width = 0;
            height = 0;

            foreach (var layer in layers)
            {
                var texture = layer.texture!;
                var source = ReadPixels(texture, out var sourceWidth, out var sourceHeight);

                if (output == null)
                {
                    width = Mathf.Max(1, sourceWidth);
                    height = Mathf.Max(1, sourceHeight);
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

                        var srcA = sourceColor.a / 255f * opacity;
                        var dst = output[index];
                        var dstA = dst.a / 255f;

                        if (srcA <= 0f)
                        {
                            output[index] = dst;
                            continue;
                        }

                        var srcR = sourceColor.r / 255f;
                        var srcG = sourceColor.g / 255f;
                        var srcB = sourceColor.b / 255f;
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
                default:
                    outR = srcR;
                    outG = srcG;
                    outB = srcB;
                    return;
            }
        }

        private static float Overlay(float backdrop, float source) =>
            backdrop < 0.5f ? 2f * backdrop * source : 1f - 2f * (1f - backdrop) * (1f - source);

        private static int RequiredMaxTextureSize(int width, int height) =>
            Mathf.Clamp(Mathf.NextPowerOfTwo(Mathf.Max(width, height)), 32, 16384);

        private static byte ToByte(float value) =>
            (byte)Mathf.RoundToInt(Mathf.Clamp01(value) * 255f);

        private static Color32 SampleBilinear(Color32[] source, int sourceWidth, int sourceHeight, int targetWidth,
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
                Debug.LogWarning($"[YKYToolkit] Failed to decode {path} from its file, falling back to the texture: {e.Message}");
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
