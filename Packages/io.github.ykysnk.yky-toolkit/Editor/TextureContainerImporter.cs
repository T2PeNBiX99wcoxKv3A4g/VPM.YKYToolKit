using System;
using System.IO;
using UnityEditor;
using UnityEditor.AssetImporters;
using UnityEngine;

namespace io.github.ykysnk.ykyToolkit.Editor
{
    /// <summary>
    ///     Imports a <c>.ykytexcontainer</c> JSON file into a real <see cref="Texture2D" /> main object, so the container
    ///     asset itself can be assigned to Material texture slots. Layers stay in the JSON source, and editing it
    ///     reimports the texture in place while keeping the asset GUID and existing Material references.
    /// </summary>
    [ScriptedImporter(1, "ykytexcontainer")]
    public sealed class TextureContainerImporter : ScriptedImporter
    {
        public override void OnImportAsset(AssetImportContext ctx)
        {
            var data = TextureContainerFile.Load(ctx.assetPath);

            foreach (var layer in data.layers)
            {
                if (layer == null || string.IsNullOrEmpty(layer.textureGuid)) continue;
                var sourcePath = AssetDatabase.GUIDToAssetPath(layer.textureGuid);
                if (!string.IsNullOrEmpty(sourcePath))
                    ctx.DependsOnSourceAsset(sourcePath);
            }

            Color32[] pixels;
            int width;
            int height;
            try
            {
                pixels = TextureContainerBaker.Render(data.layers, out width, out height);
            }
            catch (InvalidOperationException)
            {
                // No enabled layer with a texture: still provide a valid (1x1 transparent) main object.
                width = 1;
                height = 1;
                pixels = new[] { new Color32(0, 0, 0, 0) };
            }

            var texture = new Texture2D(width, height, TextureFormat.RGBA32, data.mipmaps, !data.sRGBColor)
            {
                name = Path.GetFileNameWithoutExtension(ctx.assetPath),
                wrapMode = data.wrapMode,
                filterMode = data.filterMode,
                anisoLevel = Mathf.Clamp(data.anisoLevel, 0, 16),
                alphaIsTransparency = data.alphaIsTransparency
            };
            texture.SetPixels32(pixels);
            texture.Apply(data.mipmaps, false);

            if (data.compression != TextureContainerCompression.None && width >= 4 && height >= 4)
            {
                var format = data.compression switch
                {
                    TextureContainerCompression.DXT1 => TextureFormat.DXT1,
                    TextureContainerCompression.DXT5 => TextureFormat.DXT5,
                    TextureContainerCompression.BC7 => TextureFormat.BC7,
                    _ => TextureFormat.RGBA32
                };
                EditorUtility.CompressTexture(texture, format, data.compressionQuality);
            }

            ctx.AddObjectToAsset("main", texture);
            ctx.SetMainObject(texture);
        }
    }
}
