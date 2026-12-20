#if YKYTOOLKIT_VRC_AVATARS
using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Text;
using io.github.ykysnk.utils;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace io.github.ykysnk.ykyToolkit.Editor
{
    internal static partial class AvatarUploadThumbnailUtility
    {
        internal static string? PrepareCroppedThumbnailForUpload(AvatarUploadSettings settings, int width = 800, int height = 600)
        {
            if (settings == null) return null;
            var thumbnail = settings.thumbnail;
            if (thumbnail == null) return null;
            if (width <= 0 || height <= 0)
            {
                Utils.LogWarning(nameof(AvatarUploadThumbnailUtility), $"Invalid thumbnail size {width}x{height}.");
                return null;
            }

            byte[]? sourceBytes = null;
            try
            {
                var assetPath = AssetDatabase.GetAssetPath(thumbnail) ?? string.Empty;
                if (assetPath.Length > 0)
                {
                    var fullPath = Path.GetFullPath(assetPath);
                    if (File.Exists(fullPath) && IsSupportedImageFile(fullPath))
                        sourceBytes = File.ReadAllBytes(fullPath);
                }
            }
            catch (Exception exception)
            {
                Utils.LogWarning(nameof(AvatarUploadThumbnailUtility),
                    $"Could not read the thumbnail image file: {exception.Message}");
            }

            if (sourceBytes == null || sourceBytes.Length == 0)
            {
                try
                {
                    if (thumbnail.isReadable) sourceBytes = thumbnail.EncodeToPNG();
                }
                catch (Exception exception)
                {
                    Utils.LogWarning(nameof(AvatarUploadThumbnailUtility),
                        $"Could not encode the thumbnail texture: {exception.Message}");
                }
            }

            if (sourceBytes == null || sourceBytes.Length == 0)
            {
                Utils.LogWarning(nameof(AvatarUploadThumbnailUtility),
                    "Cannot prepare the cropped thumbnail: the thumbnail texture is not readable and has no source image file.");
                return null;
            }

            Texture2D? decoded = null;
            Texture2D? output = null;
            try
            {
                decoded = new Texture2D(2, 2, TextureFormat.RGBA32, false);
                if (!ImageConversion.LoadImage(decoded, sourceBytes, false))
                {
                    Utils.LogWarning(nameof(AvatarUploadThumbnailUtility), "Could not decode the thumbnail image for cropping.");
                    return null;
                }

                var sourceWidth = decoded.width;
                var sourceHeight = decoded.height;
                if (sourceWidth <= 0 || sourceHeight <= 0)
                {
                    Utils.LogWarning(nameof(AvatarUploadThumbnailUtility), "The thumbnail image has an invalid size.");
                    return null;
                }

                var sourcePixels = decoded.GetPixels32();
                var outputPixels = new Color32[width * height];
                var targetAspect = (float)width / height;
                var sourceAspect = (float)sourceWidth / sourceHeight;
                float cropWidth;
                float cropHeight;
                if (sourceAspect > targetAspect)
                {
                    cropHeight = sourceHeight;
                    cropWidth = sourceHeight * targetAspect;
                }
                else
                {
                    cropWidth = sourceWidth;
                    cropHeight = sourceWidth / targetAspect;
                }

                var cropX0 = (sourceWidth - cropWidth) * 0.5f;
                var cropY0 = (sourceHeight - cropHeight) * 0.5f;

                for (var y = 0; y < height; y++)
                {
                    var v = cropY0 + (y + 0.5f) * cropHeight / height - 0.5f;
                    var y0 = Mathf.Clamp(Mathf.FloorToInt(v), 0, sourceHeight - 1);
                    var y1 = Mathf.Clamp(y0 + 1, 0, sourceHeight - 1);
                    var fy = Mathf.Clamp01(v - Mathf.Floor(v));
                    var rowBase = y * width;
                    var srcRow0 = y0 * sourceWidth;
                    var srcRow1 = y1 * sourceWidth;

                    for (var x = 0; x < width; x++)
                    {
                        var u = cropX0 + (x + 0.5f) * cropWidth / width - 0.5f;
                        var x0 = Mathf.Clamp(Mathf.FloorToInt(u), 0, sourceWidth - 1);
                        var x1 = Mathf.Clamp(x0 + 1, 0, sourceWidth - 1);
                        var fx = Mathf.Clamp01(u - Mathf.Floor(u));

                        var c00 = sourcePixels[srcRow0 + x0];
                        var c10 = sourcePixels[srcRow0 + x1];
                        var c01 = sourcePixels[srcRow1 + x0];
                        var c11 = sourcePixels[srcRow1 + x1];

                        outputPixels[rowBase + x] = new Color32(
                            (byte)Mathf.Clamp(Mathf.RoundToInt(Mathf.Lerp(Mathf.Lerp(c00.r, c10.r, fx), Mathf.Lerp(c01.r, c11.r, fx), fy)), 0, 255),
                            (byte)Mathf.Clamp(Mathf.RoundToInt(Mathf.Lerp(Mathf.Lerp(c00.g, c10.g, fx), Mathf.Lerp(c01.g, c11.g, fx), fy)), 0, 255),
                            (byte)Mathf.Clamp(Mathf.RoundToInt(Mathf.Lerp(Mathf.Lerp(c00.b, c10.b, fx), Mathf.Lerp(c01.b, c11.b, fx), fy)), 0, 255),
                            (byte)Mathf.Clamp(Mathf.RoundToInt(Mathf.Lerp(Mathf.Lerp(c00.a, c10.a, fx), Mathf.Lerp(c01.a, c11.a, fx), fy)), 0, 255));
                    }
                }

                output = new Texture2D(width, height, TextureFormat.RGBA32, false);
                output.SetPixels32(outputPixels);
                output.Apply(false, false);
                var png = output.EncodeToPNG();
                if (png == null || png.Length == 0)
                {
                    Utils.LogWarning(nameof(AvatarUploadThumbnailUtility), "Could not encode the cropped thumbnail as PNG.");
                    return null;
                }

                var tempPath = Path.Combine(Path.GetTempPath(), $"yky-avatar-thumb-{Guid.NewGuid():N}.png");
                File.WriteAllBytes(tempPath, png);
                return tempPath;
            }
            catch (Exception exception)
            {
                Utils.LogWarning(nameof(AvatarUploadThumbnailUtility), $"Failed to prepare the cropped thumbnail: {exception.Message}");
                return null;
            }
            finally
            {
                if (decoded != null) UnityEngine.Object.DestroyImmediate(decoded);
                if (output != null) UnityEngine.Object.DestroyImmediate(output);
            }
        }

    }
}
#endif
