using System;
using System.Collections.Generic;

namespace io.github.ykysnk.ykyToolkit.Editor
{
    /// <summary>Shared VRChat metadata helpers used by the avatar upload settings Inspector and batch uploader.</summary>
    internal static class AvatarUploaderMetadata
    {
        internal const string AuthorTagPrefix = "author_tag_";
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
            return trimmed.Length == 0 ? string.Empty : trimmed;
        }
    }
}
