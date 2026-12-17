using System;
using System.Globalization;
using io.github.ykysnk.Localization.Editor;

namespace io.github.ykysnk.ykyToolkit.Editor
{
    /// <summary>
    ///     Localization lookup with an English fallback for the avatar uploader component, Inspector and batch window.
    /// </summary>
    internal static class AvatarUploaderText
    {
        internal static string L(string key, string fallback) =>
            LocalizationHelper.For(typeof(AvatarUploaderText).Assembly).S(key, fallback);

        internal static string Lf(string key, string fallback, params object?[] args)
        {
            var format = L(key, fallback);
            try
            {
                return string.Format(CultureInfo.InvariantCulture, format, args);
            }
            catch (FormatException)
            {
                return string.Format(CultureInfo.InvariantCulture, fallback, args);
            }
        }
    }
}
