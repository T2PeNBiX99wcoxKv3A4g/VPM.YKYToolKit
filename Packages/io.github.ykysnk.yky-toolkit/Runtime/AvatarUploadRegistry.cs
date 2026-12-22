using System;
using System.Collections.Generic;
using UnityEngine;

namespace io.github.ykysnk.ykyToolkit
{
    /// <summary>
    ///     One registered avatar GameObject with <see cref="AvatarUploadSettings" /> placed in a scene. Entries are
    ///     resolved by the stored scene path, per-instance uploader id / GlobalObjectId and hierarchy path after the
    ///     scene is opened. The cached fields let the batch window list and filter entries without opening every scene.
    /// </summary>
    [Serializable]
    public sealed class AvatarUploadRegistryEntry
    {
        public string id = "";
        public string assetPath = "";
        public string globalObjectId = "";
        public string hierarchyPath = "";
        public string cachedAvatarName = "";
        public List<string> cachedProjectTags = new();
        public string cachedThumbnailPath = "";
        public string lastRegisteredUtc = "";
    }

    /// <summary>
    ///     Project-wide registry asset for <see cref="AvatarUploadSettings" />. Kept inside the project's Assets folder so
    ///     project category tags and the cross-scene avatar index do not leak between projects.
    /// </summary>
    public sealed class AvatarUploadRegistry : ScriptableObject
    {
        public const string FolderPath = "Assets/YKYToolkit/AvatarUploader";
        public const string ThumbnailsFolderPath = FolderPath + "/Thumbnails";
        public const string AssetPath = FolderPath + "/AvatarUploadRegistry.asset";
        public const int CurrentProjectTagFormatVersion = 2;

        /// <summary>Stable SHA-256 hashes of the project tags, in the same order as <see cref="projectTagNames" />.</summary>
        public List<string> projectTags = new();

        /// <summary>Display names parallel to <see cref="projectTags" />.</summary>
        public List<string> projectTagNames = new();

        /// <summary>Hashes of project tags hidden by the batch uploader's exclude filter.</summary>
        public List<string> excludedFilterTags = new();

        /// <summary>0/1 in older assets whose tag fields still held plain display names.</summary>
        public int projectTagFormatVersion = 0;

        public List<AvatarUploadRegistryEntry> entries = new();
    }
}
