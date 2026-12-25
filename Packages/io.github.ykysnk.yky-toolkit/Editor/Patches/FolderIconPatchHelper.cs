using UnityEngine;

namespace io.github.ykysnk.ykyToolkit.Editor.Patches
{
    /// <summary>Shared icon resolution for the project window icon patches.</summary>
    internal static class FolderIconPatchHelper
    {
        internal static Texture2D? Resolve(string? guid, int instanceId)
        {
            if (!string.IsNullOrEmpty(guid))
            {
                if (FolderIconStore.GetIcon(guid!) is { } folderIcon) return folderIcon;
                if (ProjectAssetPreviews.GetPreview(guid!) is { } preview) return preview;
            }

            if (instanceId == 0) return null;
            if (FolderIconStore.GetIconForInstance(instanceId) is { } instanceFolderIcon) return instanceFolderIcon;
            return ProjectAssetPreviews.GetPreviewForInstance(instanceId);
        }
    }
}
