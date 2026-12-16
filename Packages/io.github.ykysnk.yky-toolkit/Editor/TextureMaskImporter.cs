using System.IO;
using UnityEditor;
using UnityEditor.AssetImporters;
using UnityEngine;

namespace io.github.ykysnk.ykyToolkit.Editor
{
    /// <summary>
    ///     Imports a <c>.ykymaskcontainer</c> JSON file into a real <see cref="Texture2D" /> main object that packs the
    ///     four mask channels. The asset itself can be assigned to Material texture slots.
    /// </summary>
    [ScriptedImporter(1, "ykymaskcontainer")]
    public sealed class TextureMaskImporter : ScriptedImporter
    {
        public override void OnImportAsset(AssetImportContext ctx)
        {
            var data = TextureMaskFile.Load(ctx.assetPath);
            foreach (var channel in new[] { data.r, data.g, data.b, data.a })
            {
                if (channel == null || string.IsNullOrEmpty(channel.textureGuid)) continue;
                var sourcePath = AssetDatabase.GUIDToAssetPath(channel.textureGuid);
                if (!string.IsNullOrEmpty(sourcePath))
                    ctx.DependsOnSourceAsset(sourcePath);
            }

            var pixels = TextureMaskBaker.Render(data, out var width, out var height);
            var texture = TextureContainerTextureFactory.Create(Path.GetFileNameWithoutExtension(ctx.assetPath),
                pixels, width, height, data.sRGBColor, data.alphaIsTransparency, data.mipmaps, data.wrapMode,
                data.filterMode, data.anisoLevel, data.compression, data.compressionQuality, data.alphaSource,
                data.swizzleR, data.swizzleG, data.swizzleB, data.swizzleA, data.readable);

            ctx.AddObjectToAsset("main", texture);
            ctx.SetMainObject(texture);
        }
    }
}
