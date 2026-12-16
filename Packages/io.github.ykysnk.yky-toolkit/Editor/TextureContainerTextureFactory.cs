using UnityEditor;
using UnityEngine;

namespace io.github.ykysnk.ykyToolkit.Editor
{
    /// <summary>Builds the generated <see cref="Texture2D" /> with the shared texture options and safe compression.</summary>
    internal static class TextureContainerTextureFactory
    {
        internal static Texture2D Create(string name, Color32[] pixels, int width, int height, bool sRGBColor,
            bool alphaIsTransparency, bool mipmaps, TextureWrapMode wrapMode, FilterMode filterMode, int anisoLevel,
            TextureContainerCompression compression, TextureCompressionQuality compressionQuality)
        {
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

            return texture;
        }
    }
}
