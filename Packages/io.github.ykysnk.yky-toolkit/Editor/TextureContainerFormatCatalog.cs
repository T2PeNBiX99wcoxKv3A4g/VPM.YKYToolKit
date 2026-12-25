using System;
using io.github.ykysnk.utils.NonUdon;
using UnityEditor;
using UnityEngine;

namespace io.github.ykysnk.ykyToolkit.Editor
{
    /// <summary>
    ///     Reads Unity's own TextureImporter platform format lists through reflection so the texture container exposes the
    ///     same choices and display names as the native TextureImporter inspector.
    /// </summary>
    internal static class TextureContainerFormatCatalog
    {
        private delegate void DefaultFormatsDelegate(TextureImporterType type, out int[] values, out string[] labels);

        private delegate void PlatformFormatsDelegate(TextureImporterType type, BuildTarget target, out int[] values,
            out string[] labels);

        private delegate bool TextureFormatPredicate(TextureFormat format);

        private delegate bool ImporterFormatPredicate(TextureImporterFormat format);

        private static readonly Type? ValidFormatsType =
            ReflectionUtils.FindType("UnityEditor.TextureImportValidFormats");

        private static readonly DefaultFormatsDelegate? DefaultFormats = TryGetDelegate<DefaultFormatsDelegate>(
            ValidFormatsType, "GetDefaultTextureFormatValuesAndStrings", typeof(TextureImporterType),
            typeof(int[]).MakeByRefType(), typeof(string[]).MakeByRefType());

        private static readonly PlatformFormatsDelegate? PlatformFormats =
            TryGetDelegate<PlatformFormatsDelegate>(ValidFormatsType,
                "GetPlatformTextureFormatValuesAndStrings", typeof(TextureImporterType), typeof(BuildTarget),
                typeof(int[]).MakeByRefType(), typeof(string[]).MakeByRefType());

        private static readonly TextureFormatPredicate? IsCompressedTextureFormat =
            TryGetDelegate<TextureFormatPredicate>(ReflectionUtils.FindType("UnityEditor.TextureUtil"),
                "IsCompressedTextureFormat", typeof(TextureFormat));

        private static readonly ImporterFormatPredicate? RequiresCompressionQualityFormat =
            TryGetDelegate<ImporterFormatPredicate>(ReflectionUtils.FindType("UnityEditor.TextureImporterInspector"),
                "IsFormatRequireCompressionSetting", typeof(TextureImporterFormat));

        private static TDelegate? TryGetDelegate<TDelegate>(Type? type, string methodName,
            params Type[] parameterTypes) where TDelegate : Delegate
        {
            if (type == null) return null;
            try
            {
                return ReflectionWrapper.GetDelegate<TDelegate>(type, methodName, parameterTypes);
            }
            catch (Exception)
            {
                return null;
            }
        }

        internal static TextureImporterType ToImporterType(TextureContainerTextureType type) => type switch
        {
            TextureContainerTextureType.NormalMap => TextureImporterType.NormalMap,
            TextureContainerTextureType.GUI => TextureImporterType.GUI,
            TextureContainerTextureType.Sprite => TextureImporterType.Sprite,
            TextureContainerTextureType.Cursor => TextureImporterType.Cursor,
            TextureContainerTextureType.Cookie => TextureImporterType.Cookie,
            TextureContainerTextureType.Lightmap => TextureImporterType.Lightmap,
            TextureContainerTextureType.SingleChannel => TextureImporterType.SingleChannel,
            _ => TextureImporterType.Default
        };

        internal static bool IsAutomatic(TextureImporterFormat format) => (int)format < 0;

        internal static bool TryGetDefaultFormats(TextureImporterType type, out TextureImporterFormat[] formats,
            out string[] labels) =>
            TryGetFormats(false, type, default, out formats, out labels);

        internal static bool TryGetPlatformFormats(TextureImporterType type, BuildTarget target,
            out TextureImporterFormat[] formats, out string[] labels) =>
            TryGetFormats(true, type, target, out formats, out labels);

        private static bool TryGetFormats(bool platform, TextureImporterType type, BuildTarget target,
            out TextureImporterFormat[] formats, out string[] labels)
        {
            formats = Array.Empty<TextureImporterFormat>();
            labels = Array.Empty<string>();
            try
            {
                int[] values;
                string[] names;
                if (platform)
                {
                    if (PlatformFormats == null) return false;
                    PlatformFormats(type, target, out values, out names);
                }
                else
                {
                    if (DefaultFormats == null) return false;
                    DefaultFormats(type, out values, out names);
                }

                if (values.Length != names.Length) return false;

                formats = new TextureImporterFormat[values.Length];
                for (var i = 0; i < values.Length; i++)
                    formats[i] = (TextureImporterFormat)values[i];
                labels = names;
                return true;
            }
            catch (Exception)
            {
                return false;
            }
        }

        internal static bool TryGetTextureFormat(TextureImporterFormat format, out TextureFormat textureFormat)
        {
            textureFormat = default;
            if (IsAutomatic(format)) return false;
            var value = (int)format;
            if (value < 0 || !Enum.IsDefined(typeof(TextureFormat), value)) return false;
            textureFormat = (TextureFormat)value;
            return true;
        }

        internal static bool IsCompressed(TextureImporterFormat format)
        {
            if (!TryGetTextureFormat(format, out var textureFormat)) return false;
            return IsCompressed(textureFormat);
        }

        internal static bool IsCompressed(TextureFormat format)
        {
            try
            {
                return IsCompressedTextureFormat?.Invoke(format) is true;
            }
            catch (Exception)
            {
                return false;
            }
        }

        internal static bool RequiresCompressionQuality(TextureImporterFormat format)
        {
            try
            {
                if (RequiresCompressionQualityFormat?.Invoke(format) is bool value) return value;
            }
            catch (Exception)
            {
                // Fall through to the known native list below.
            }

            return format is TextureImporterFormat.DXT1Crunched or TextureImporterFormat.DXT5Crunched
                or TextureImporterFormat.ETC_RGB4Crunched or TextureImporterFormat.ETC2_RGBA8Crunched
                or TextureImporterFormat.PVRTC_RGB2 or TextureImporterFormat.PVRTC_RGB4
                or TextureImporterFormat.PVRTC_RGBA2 or TextureImporterFormat.PVRTC_RGBA4
                or TextureImporterFormat.ETC_RGB4 or TextureImporterFormat.ETC2_RGB4
                or TextureImporterFormat.ETC2_RGB4_PUNCHTHROUGH_ALPHA or TextureImporterFormat.ETC2_RGBA8
                or TextureImporterFormat.ASTC_4x4 or TextureImporterFormat.ASTC_5x5
                or TextureImporterFormat.ASTC_6x6 or TextureImporterFormat.ASTC_8x8
                or TextureImporterFormat.ASTC_10x10 or TextureImporterFormat.ASTC_12x12
                or TextureImporterFormat.ASTC_HDR_4x4 or TextureImporterFormat.ASTC_HDR_5x5
                or TextureImporterFormat.ASTC_HDR_6x6 or TextureImporterFormat.ASTC_HDR_8x8
                or TextureImporterFormat.ASTC_HDR_10x10 or TextureImporterFormat.ASTC_HDR_12x12
                or TextureImporterFormat.BC6H or TextureImporterFormat.BC7;
        }
    }
}
