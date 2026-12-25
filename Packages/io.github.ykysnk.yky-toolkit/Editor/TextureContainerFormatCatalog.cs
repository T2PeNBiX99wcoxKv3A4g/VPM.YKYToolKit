using System;
using System.Reflection;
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
        private static readonly Type? ValidFormatsType =
            ReflectionUtils.FindType("UnityEditor.TextureImportValidFormats");

        private static readonly MethodInfo? DefaultFormatsMethod =
            ReflectionUtils.FindMethod(ValidFormatsType, "GetDefaultTextureFormatValuesAndStrings");

        private static readonly MethodInfo? PlatformFormatsMethod =
            ReflectionUtils.FindMethod(ValidFormatsType, "GetPlatformTextureFormatValuesAndStrings");

        private static readonly MethodInfo? IsCompressedTextureFormatMethod =
            ReflectionUtils.FindMethod(ReflectionUtils.FindType("UnityEditor.TextureUtil"),
                "IsCompressedTextureFormat");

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
            TryGetFormats(DefaultFormatsMethod, new object[] { type, null!, null! }, 1, 2, out formats, out labels);

        internal static bool TryGetPlatformFormats(TextureImporterType type, BuildTarget target,
            out TextureImporterFormat[] formats, out string[] labels) =>
            TryGetFormats(PlatformFormatsMethod, new object[] { type, target, null!, null! }, 2, 3, out formats,
                out labels);

        private static bool TryGetFormats(MethodInfo? method, object[] arguments, int valuesIndex, int labelsIndex,
            out TextureImporterFormat[] formats, out string[] labels)
        {
            formats = Array.Empty<TextureImporterFormat>();
            labels = Array.Empty<string>();
            if (method == null) return false;

            try
            {
                method.Invoke(null, arguments);
                if (arguments[valuesIndex] is not int[] values || arguments[labelsIndex] is not string[] names ||
                    values.Length != names.Length)
                    return false;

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
                return IsCompressedTextureFormatMethod?.Invoke(null, new object[] { format }) is true;
            }
            catch (Exception)
            {
                return false;
            }
        }
    }
}
