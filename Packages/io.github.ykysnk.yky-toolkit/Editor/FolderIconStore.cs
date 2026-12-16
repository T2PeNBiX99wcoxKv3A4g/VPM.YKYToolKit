using System;
using System.Collections.Generic;
using io.github.ykysnk.utils;
using UnityEditor;
using UnityEngine;

namespace io.github.ykysnk.ykyToolkit.Editor
{
    /// <summary>
    ///     Persists folder-to-icon assignments in <c>UserSettings/YKYToolkit/folder-icons.json</c> and resolves the
    ///     texture to show for a folder GUID. Folders without an explicit entry fall back to a <c>foldericon.png</c>
    ///     inside the folder.
    /// </summary>
    [InitializeOnLoad]
    internal static class FolderIconStore
    {
        private const string FileName = "folder-icons.json";
        internal const string ConventionFileName = "foldericon.png";

        private static Dictionary<string, string>? _mappings;
        private static readonly Dictionary<string, Texture2D?> IconsByFolderGuid = new();
        private static readonly Dictionary<int, string> FolderGuidByInstanceId = new();

        static FolderIconStore()
        {
            EditorApplication.projectChanged += Invalidate;
        }

        internal static string? GetExplicitIconGuid(string folderGuid)
        {
            if (string.IsNullOrEmpty(folderGuid)) return null;
            return Load().TryGetValue(folderGuid, out var iconGuid) ? iconGuid : null;
        }

        internal static bool HasConventionIcon(string folderGuid)
        {
            var folderPath = AssetDatabase.GUIDToAssetPath(folderGuid);
            return AssetDatabase.IsValidFolder(folderPath) &&
                   AssetDatabase.LoadAssetAtPath<Texture2D>(folderPath + "/" + ConventionFileName) != null;
        }

        internal static Texture2D? GetIcon(string folderGuid)
        {
            if (string.IsNullOrEmpty(folderGuid)) return null;
            if (IconsByFolderGuid.TryGetValue(folderGuid, out var cached)) return cached;

            Texture2D? icon = null;
            if (Load().TryGetValue(folderGuid, out var iconGuid))
            {
                var iconPath = AssetDatabase.GUIDToAssetPath(iconGuid);
                if (!string.IsNullOrEmpty(iconPath))
                    icon = AssetDatabase.LoadAssetAtPath<Texture2D>(iconPath);
            }

            if (icon == null)
            {
                var folderPath = AssetDatabase.GUIDToAssetPath(folderGuid);
                if (AssetDatabase.IsValidFolder(folderPath))
                    icon = AssetDatabase.LoadAssetAtPath<Texture2D>(folderPath + "/" + ConventionFileName);
            }

            IconsByFolderGuid[folderGuid] = icon;
            return icon;
        }

        internal static Texture2D? GetIconForInstance(int instanceId)
        {
            if (instanceId <= 0) return null;
            if (!FolderGuidByInstanceId.TryGetValue(instanceId, out var guid))
            {
                var path = AssetDatabase.GetAssetPath(instanceId);
                guid = string.IsNullOrEmpty(path) ? "" : AssetDatabase.AssetPathToGUID(path);
                FolderGuidByInstanceId[instanceId] = guid;
            }

            return string.IsNullOrEmpty(guid) ? null : GetIcon(guid);
        }

        internal static void SetIcon(string folderPath, Texture2D? icon)
        {
            if (string.IsNullOrEmpty(folderPath) || !AssetDatabase.IsValidFolder(folderPath)) return;

            var folderGuid = AssetDatabase.AssetPathToGUID(folderPath);
            if (string.IsNullOrEmpty(folderGuid)) return;

            var mappings = Load();
            if (icon == null)
            {
                mappings.Remove(folderGuid);
            }
            else
            {
                var iconGuid = AssetDatabase.AssetPathToGUID(AssetDatabase.GetAssetPath(icon));
                if (!string.IsNullOrEmpty(iconGuid)) mappings[folderGuid] = iconGuid;
            }

            Save();
            Invalidate();
        }

        internal static void ClearIcon(string folderPath)
        {
            if (string.IsNullOrEmpty(folderPath)) return;
            var folderGuid = AssetDatabase.AssetPathToGUID(folderPath);
            if (string.IsNullOrEmpty(folderGuid)) return;
            if (Load().Remove(folderGuid))
            {
                Save();
                Invalidate();
            }
        }

        internal static IReadOnlyDictionary<string, string> AssignedIcons =>
            new Dictionary<string, string>(Load());

        internal static void Invalidate()
        {
            IconsByFolderGuid.Clear();
            FolderGuidByInstanceId.Clear();
            EditorApplication.RepaintProjectWindow();
        }

        private static Dictionary<string, string> Load()
        {
            if (_mappings != null) return _mappings;

            _mappings = new Dictionary<string, string>();
            var json = ProjectHistoryStore.Read(FileName);
            if (string.IsNullOrEmpty(json)) return _mappings;

            try
            {
                var data = JsonUtility.FromJson<FolderIconData>(json);
                if (data?.entries == null) return _mappings;
                foreach (var entry in data.entries)
                {
                    if (string.IsNullOrEmpty(entry.folderGuid) || string.IsNullOrEmpty(entry.iconGuid)) continue;
                    _mappings[entry.folderGuid] = entry.iconGuid;
                }
            }
            catch (Exception e)
            {
                Utils.LogWarning(nameof(FolderIconStore), $"Failed to read {FileName}: {e.Message}");
            }

            return _mappings;
        }

        private static void Save()
        {
            var data = new FolderIconData();
            foreach (var pair in Load())
                data.entries.Add(new FolderIconEntry { folderGuid = pair.Key, iconGuid = pair.Value });
            ProjectHistoryStore.Write(FileName, JsonUtility.ToJson(data, true));
        }

        [Serializable]
        private sealed class FolderIconData
        {
            public List<FolderIconEntry> entries = new();
        }

        [Serializable]
        private sealed class FolderIconEntry
        {
            public string folderGuid = "";
            public string iconGuid = "";
        }
    }
}
