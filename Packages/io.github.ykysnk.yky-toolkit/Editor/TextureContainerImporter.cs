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
                if (layer == null) continue;
                if (!string.IsNullOrEmpty(layer.textureGuid))
                {
                    var sourcePath = AssetDatabase.GUIDToAssetPath(layer.textureGuid);
                    if (!string.IsNullOrEmpty(sourcePath))
                        ctx.DependsOnSourceAsset(sourcePath);
                }

                if (!string.IsNullOrEmpty(layer.maskGuid))
                {
                    var maskPath = AssetDatabase.GUIDToAssetPath(layer.maskGuid);
                    if (!string.IsNullOrEmpty(maskPath))
                        ctx.DependsOnSourceAsset(maskPath);
                }
            }

            var platform = data.options.GetActivePlatform();
            Color32[] pixels;
            int width;
            int height;
            try
            {
                pixels = TextureContainerBaker.Render(data, platform, out width, out height);
            }
            catch (InvalidOperationException)
            {
                // No enabled layer with a texture: still provide a valid (1x1 transparent) main object.
                width = 1;
                height = 1;
                pixels = new[] { new Color32(0, 0, 0, 0) };
            }

            var texture = TextureContainerTextureFactory.Create(Path.GetFileNameWithoutExtension(ctx.assetPath),
                pixels, width, height, data.options, platform);

            ctx.AddObjectToAsset("main", texture);
            ctx.SetMainObject(texture);
        }
    }
}
