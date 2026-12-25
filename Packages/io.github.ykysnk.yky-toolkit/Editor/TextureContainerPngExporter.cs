using System;
using UnityEditor;
using UnityEngine;
using Object = UnityEngine.Object;

namespace io.github.ykysnk.ykyToolkit.Editor
{
    /// <summary>Bakes a texture or mask container into the final RGBA image and encodes it as a real PNG file.</summary>
    internal static class TextureContainerPngExporter
    {
        internal static byte[] BakeTextureContainerPng(TextureContainerData data)
        {
            if (data == null) throw new ArgumentNullException(nameof(data));
            data.options ??= new TextureContainerTextureOptions();
            data.options.Normalize();
            var platform = data.options.GetActivePlatform();
            platform.Normalize();

            Color32[] pixels;
            int width;
            int height;
            try
            {
                pixels = TextureContainerBaker.Render(data, platform, out width, out height);
            }
            catch (InvalidOperationException)
            {
                // Match the importer's empty-container output: a valid transparent 1x1 texture.
                width = 1;
                height = 1;
                pixels = new[] { new Color32(0, 0, 0, 0) };
            }

            FinalizePixels(pixels, data.options, platform);
            return EncodePng(pixels, width, height);
        }

        internal static byte[] BakeTextureMaskPng(TextureMaskData data)
        {
            if (data == null) throw new ArgumentNullException(nameof(data));
            data.options ??= TextureContainerTextureOptions.CreateMaskDefaults();
            data.options.Normalize();
            var platform = data.options.GetActivePlatform();
            platform.Normalize();

            var pixels = TextureMaskBaker.Render(data, platform, out var width, out var height);
            FinalizePixels(pixels, data.options, platform);
            return EncodePng(pixels, width, height);
        }

        private static void FinalizePixels(Color32[] pixels, TextureContainerTextureOptions options,
            TextureContainerPlatformSettings platform)
        {
            TextureContainerTextureFactory.ApplyAlphaAndSwizzle(pixels, options.alphaSource, options.swizzleR,
                options.swizzleG, options.swizzleB, options.swizzleA);

            // RGB-only formats discard alpha; Automatic and compressed format results keep the baked alpha.
            if (platform.format is TextureImporterFormat.RGB24 or TextureImporterFormat.RGB16
                or TextureImporterFormat.RGB48)
            {
                for (var i = 0; i < pixels.Length; i++)
                    pixels[i].a = 255;
            }
        }

        private static byte[] EncodePng(Color32[] pixels, int width, int height)
        {
            var texture = new Texture2D(width, height, TextureFormat.RGBA32, false);
            try
            {
                texture.SetPixels32(pixels);
                texture.Apply(false, false);
                return texture.EncodeToPNG();
            }
            finally
            {
                Object.DestroyImmediate(texture);
            }
        }
    }
}
