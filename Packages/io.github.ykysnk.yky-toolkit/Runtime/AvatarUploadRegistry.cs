using System;
using System.Collections.Generic;
using UnityEngine;

namespace io.github.ykysnk.ykyToolkit
{
    public enum AvatarUploadSourceKind
    {
        PrefabAsset = 0,
        SceneObject = 1
    }

    /// <summary>
    ///     One registered avatar root with <see cref="AvatarUploadSettings" />. Prefab assets are resolved by asset path;
    ///     scene objects are resolved by the stored scene path and GlobalObjectId after the scene is opened. The cached
    ///     fields let the batch window list and filter entries without opening every scene.
    /// </summary>
    [Serializable]
    public sealed class AvatarUploadRegistryEntry
    {
        public string id = "";
        public AvatarUploadSourceKind sourceKind;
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

        public List<string> projectTags = new();
        public List<AvatarUploadRegistryEntry> entries = new();
    }
}
