using System;
using System.Collections.Generic;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;

namespace io.github.ykysnk.ykyToolkit.Editor
{
    /// <summary>Shared VRChat metadata helpers used by the avatar upload settings Inspector and batch uploader.</summary>
    internal static class AvatarUploaderMetadata
    {
        internal const string AuthorTagPrefix = "author_tag_";
        internal const int ProjectTagHashLength = 64;
        internal const string ContentSex = "content_sex";
        internal const string ContentAdult = "content_adult";
        internal const string ContentViolence = "content_violence";
        internal const string ContentGore = "content_gore";
        internal const string ContentHorror = "content_horror";

        internal static readonly (AvatarContentWarning Warning, string Tag, string Label)[] ContentWarnings =
        {
            (AvatarContentWarning.SexuallySuggestive, ContentSex, "Sexually Suggestive"),
            (AvatarContentWarning.AdultLanguageAndThemes, ContentAdult, "Adult Language and Themes"),
            (AvatarContentWarning.GraphicViolence, ContentViolence, "Graphic Violence"),
            (AvatarContentWarning.ExcessiveGore, ContentGore, "Excessive Gore"),
            (AvatarContentWarning.ExtremeHorror, ContentHorror, "Extreme Horror")
        };

        internal static string GetReleaseStatus(AvatarUploadVisibility visibility) =>
            visibility == AvatarUploadVisibility.Public ? "public" : "private";

        internal static string NormalizeAuthorTag(string? raw)
        {
            var trimmed = (raw ?? string.Empty).Trim();
            if (trimmed.StartsWith(AuthorTagPrefix, StringComparison.OrdinalIgnoreCase))
                trimmed = trimmed.Substring(AuthorTagPrefix.Length);
            var normalized = trimmed.ToLowerInvariant().Replace(' ', '_');
            return normalized.Length == 0 ? string.Empty : AuthorTagPrefix + normalized;
        }

        internal static string DisplayAuthorTag(string raw)
        {
            if (string.IsNullOrEmpty(raw)) return string.Empty;
            return raw.StartsWith(AuthorTagPrefix, StringComparison.OrdinalIgnoreCase)
                ? raw.Substring(AuthorTagPrefix.Length)
                : raw;
        }

        internal static List<string> BuildVrchatTags(AvatarUploadSettings settings)
        {
            var tags = new List<string>();
            foreach (var entry in ContentWarnings)
            {
                if ((settings.contentWarnings & entry.Warning) == 0) continue;
                if (!tags.Contains(entry.Tag)) tags.Add(entry.Tag);
            }

            if (settings.vrchatTags != null)
            {
                foreach (var raw in settings.vrchatTags)
                {
                    var normalized = NormalizeAuthorTag(raw);
                    if (normalized.Length == 0) continue;
                    if (!tags.Contains(normalized)) tags.Add(normalized);
                }
            }

            return tags;
        }

        internal static string NormalizeProjectTag(string? raw)
        {
            var trimmed = (raw ?? string.Empty).Trim();
            if (trimmed.Length == 0) return string.Empty;

            // Drop control characters so odd pasted text cannot break serialized data or UI rows.
            StringBuilder? builder = null;
            for (var i = 0; i < trimmed.Length; i++)
            {
                var c = trimmed[i];
                if (!char.IsControl(c))
                {
                    builder?.Append(c);
                    continue;
                }

                if (builder == null)
                {
                    builder = new StringBuilder(trimmed.Length);
                    builder.Append(trimmed, 0, i);
                }
            }

            var result = builder != null ? builder.ToString() : trimmed;
            return result.Trim();
        }

        internal static bool IsProjectTagHash(string? value)
        {
            if (string.IsNullOrEmpty(value) || value!.Length != ProjectTagHashLength) return false;
            for (var i = 0; i < value.Length; i++)
            {
                var c = value[i];
                if ((c >= '0' && c <= '9') || (c >= 'a' && c <= 'f') || (c >= 'A' && c <= 'F')) continue;
                return false;
            }

            return true;
        }

        /// <summary>Hashes the normalized, case-folded tag name into a stable lowercase SHA-256 hex string.</summary>
        internal static string HashProjectTag(string? rawTag)
        {
            var normalized = NormalizeProjectTag(rawTag);
            if (normalized.Length == 0) return string.Empty;

            var bytes = Encoding.UTF8.GetBytes(normalized.ToLowerInvariant());
            using var sha = SHA256.Create();
            var hash = sha.ComputeHash(bytes);
            var builder = new StringBuilder(hash.Length * 2);
            foreach (var b in hash) builder.Append(b.ToString("x2", CultureInfo.InvariantCulture));
            return builder.ToString();
        }

        /// <summary>Returns an existing hash unchanged (lowercased) or hashes a legacy display name.</summary>
        internal static string ToProjectTagHash(string? rawValueOrName)
        {
            if (IsProjectTagHash(rawValueOrName)) return rawValueOrName!.Trim().ToLowerInvariant();
            return HashProjectTag(rawValueOrName);
        }
    }
}
