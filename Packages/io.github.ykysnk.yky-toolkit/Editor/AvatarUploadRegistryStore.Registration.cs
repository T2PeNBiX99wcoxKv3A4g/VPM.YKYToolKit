#if YKYTOOLKIT_VRC_AVATARS
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using io.github.ykysnk.utils;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace io.github.ykysnk.ykyToolkit.Editor
{
    internal static partial class AvatarUploadRegistryStore
    {
        private static bool RegisterCore(AvatarUploadSettings settings, AvatarUploadRegistry registry, out bool settingsChanged)
        {
            settingsChanged = false;
            var registryChanged = EnsureRegistryCollections(registry);

            // Prefab assets and Prefab Mode edits are not avatars. Only GameObjects placed in scenes are indexed.
            if (EditorUtility.IsPersistent(settings)) return registryChanged;
            if (PrefabStageUtility.GetPrefabStage(settings.gameObject) != null) return registryChanged;
            var componentScene = settings.gameObject.scene;
            if (!componentScene.IsValid() || !componentScene.isLoaded || EditorSceneManager.IsPreviewScene(componentScene))
                return registryChanged;

            var scenePath = componentScene.path ?? string.Empty;
            var globalObjectId = GetGlobalObjectIdString(settings);
            var hierarchyPath = BuildTransformPath(settings.transform);

            // Inherited prefab components share the prefab's uploader id, and one scene can hold several instances
            // of the same prefab. Match existing entries by scene path + hierarchy path instead of trusting the
            // component's id, then make sure each scene instance has its own unique id override.
            AvatarUploadRegistryEntry? entry = null;
            for (var i = 0; i < registry.entries.Count; i++)
            {
                var candidate = registry.entries[i];
                if (candidate == null) continue;
                if (!string.Equals(candidate.assetPath ?? string.Empty, scenePath, StringComparison.OrdinalIgnoreCase)) continue;
                if (!string.Equals(candidate.hierarchyPath ?? string.Empty, hierarchyPath, StringComparison.Ordinal)) continue;
                if (string.Equals(candidate.id, settings.uploaderId, StringComparison.Ordinal))
                {
                    entry = candidate;
                    break;
                }

                if (entry == null) entry = candidate;
            }

            // A component added to a new scene registers while the scene still has no asset path; when the scene is
            // saved, carry that entry over to the saved scene path instead of creating a duplicate entry.
            if (entry == null && !string.IsNullOrEmpty(settings.uploaderId))
            {
                for (var i = 0; i < registry.entries.Count; i++)
                {
                    var candidate = registry.entries[i];
                    if (candidate == null) continue;
                    if (!string.IsNullOrEmpty(candidate.assetPath)) continue;
                    if (!string.Equals(candidate.id, settings.uploaderId, StringComparison.Ordinal)) continue;
                    entry = candidate;
                    break;
                }
            }

            if (entry != null)
            {
                if (!string.Equals(settings.uploaderId, entry.id, StringComparison.Ordinal))
                {
                    settings.uploaderId = entry.id;
                    settingsChanged = true;
                }
            }
            else
            {
                var candidateId = settings.uploaderId ?? string.Empty;
                if (string.IsNullOrWhiteSpace(candidateId) || IsSceneIdUsed(registry, candidateId))
                {
                    candidateId = Guid.NewGuid().ToString("N");
                    settings.uploaderId = candidateId;
                    settingsChanged = true;
                }
            }

            // Loaded components only keep project tags that still exist in the registry. Legacy display names are
            // migrated to hashes here, and stale hashes from deleted tags are dropped without opening other scenes.
            var canonicalTags = NormalizeProjectTagReferences(registry, settings.projectTags);
            if (settings.projectTags == null || !StringListEquals(settings.projectTags, canonicalTags))
            {
                settings.projectTags ??= new List<string>();
                settings.projectTags.Clear();
                settings.projectTags.AddRange(canonicalTags);
                settingsChanged = true;
            }

            if (settingsChanged) MarkSettingsDirty(settings);

            var effectiveName = string.IsNullOrWhiteSpace(settings.avatarName)
                ? settings.gameObject.name
                : settings.avatarName.Trim();
            var thumbnailPath = settings.thumbnail != null ? AssetDatabase.GetAssetPath(settings.thumbnail) ?? string.Empty : string.Empty;

            if (entry == null)
            {
                entry = new AvatarUploadRegistryEntry { id = settings.uploaderId ?? string.Empty };
                registry.entries.Add(entry);
                registryChanged = true;
            }

            if (!string.Equals(entry.assetPath ?? string.Empty, scenePath, StringComparison.OrdinalIgnoreCase))
            {
                entry.assetPath = scenePath;
                registryChanged = true;
            }

            if (!string.Equals(entry.globalObjectId ?? string.Empty, globalObjectId, StringComparison.Ordinal))
            {
                entry.globalObjectId = globalObjectId;
                registryChanged = true;
            }

            if (!string.Equals(entry.hierarchyPath ?? string.Empty, hierarchyPath, StringComparison.Ordinal))
            {
                entry.hierarchyPath = hierarchyPath;
                registryChanged = true;
            }

            if (!string.Equals(entry.cachedAvatarName ?? string.Empty, effectiveName, StringComparison.Ordinal))
            {
                entry.cachedAvatarName = effectiveName;
                registryChanged = true;
            }

            if (entry.cachedProjectTags == null)
            {
                entry.cachedProjectTags = new List<string>();
                registryChanged = true;
            }

            if (!StringListEquals(entry.cachedProjectTags, canonicalTags))
            {
                entry.cachedProjectTags.Clear();
                entry.cachedProjectTags.AddRange(canonicalTags);
                registryChanged = true;
            }

            if (!string.Equals(entry.cachedThumbnailPath ?? string.Empty, thumbnailPath, StringComparison.Ordinal))
            {
                entry.cachedThumbnailPath = thumbnailPath;
                registryChanged = true;
            }

            entry.lastRegisteredUtc = DateTime.UtcNow.ToString("o", CultureInfo.InvariantCulture);
            return registryChanged;
        }

        private static void MarkSettingsDirty(AvatarUploadSettings settings)
        {
            EditorUtility.SetDirty(settings);
            if (EditorUtility.IsPersistent(settings)) return;
            if (PrefabUtility.IsPartOfPrefabInstance(settings))
                PrefabUtility.RecordPrefabInstancePropertyModifications(settings);

            // Tag hashes are normalized when a component loads, so make sure the loaded scene shows as dirty and the
            // updated hashes are saved with it.
            if (settings.gameObject != null)
            {
                var scene = settings.gameObject.scene;
                if (scene.IsValid() && scene.isLoaded && !EditorSceneManager.IsPreviewScene(scene))
                    EditorSceneManager.MarkSceneDirty(scene);
            }
        }

        private static void EnsureIdForTemporaryObject(AvatarUploadSettings settings)
        {
            if (!string.IsNullOrWhiteSpace(settings.uploaderId)) return;
            settings.uploaderId = Guid.NewGuid().ToString("N");
            EditorUtility.SetDirty(settings);
        }

        private static bool EnsureRegistryCollections(AvatarUploadRegistry registry)
        {
            var changed = false;
            if (registry.projectTags == null)
            {
                registry.projectTags = new List<string>();
                changed = true;
            }

            if (registry.projectTagNames == null)
            {
                registry.projectTagNames = new List<string>();
                changed = true;
            }

            if (registry.excludedFilterTags == null)
            {
                registry.excludedFilterTags = new List<string>();
                changed = true;
            }

            if (registry.entries == null)
            {
                registry.entries = new List<AvatarUploadRegistryEntry>();
                changed = true;
            }

            if (EnsureProjectTagStorage(registry)) changed = true;
            return changed;
        }

        private static void EnsureFolders()
        {
            EnsureFolderPath(AvatarUploadRegistry.FolderPath);
            EnsureFolderPath(AvatarUploadRegistry.ThumbnailsFolderPath);
        }

        private static void EnsureFolderPath(string assetFolderPath)
        {
            if (string.IsNullOrEmpty(assetFolderPath)) return;
            if (AssetDatabase.IsValidFolder(assetFolderPath)) return;

            var parent = Path.GetDirectoryName(assetFolderPath)?.Replace('\\', '/') ?? string.Empty;
            if (parent.Length > 0 && !string.Equals(parent, assetFolderPath, StringComparison.OrdinalIgnoreCase))
                EnsureFolderPath(parent);

            if (parent.Length == 0) return;
            var folderName = Path.GetFileName(assetFolderPath);
            if (string.IsNullOrEmpty(folderName)) return;

            var guid = AssetDatabase.CreateFolder(parent, folderName);
            if (string.IsNullOrEmpty(guid) && !AssetDatabase.IsValidFolder(assetFolderPath))
            {
                try
                {
                    Directory.CreateDirectory(Path.GetFullPath(assetFolderPath));
                    AssetDatabase.Refresh();
                }
                catch (Exception exception)
                {
                    Utils.LogWarning(nameof(AvatarUploadRegistryStore),
                        $"Could not create folder '{assetFolderPath}': {exception.Message}");
                }
            }
        }

        private static AvatarUploadRegistry GetFallbackRegistry()
        {
            if (_fallbackRegistry != null) return _fallbackRegistry;
            var fallback = ScriptableObject.CreateInstance<AvatarUploadRegistry>();
            fallback.name = "AvatarUploadRegistry";
            fallback.hideFlags = HideFlags.HideAndDontSave;
            _fallbackRegistry = fallback;
            return fallback;
        }

        private static void SaveRegistryInternal(AvatarUploadRegistry registry)
        {
            if (registry == null || !EditorUtility.IsPersistent(registry)) return;
            EditorUtility.SetDirty(registry);
            AssetDatabase.SaveAssetIfDirty(registry);
            NotifyChanged();
        }

        private static void NotifyChanged()
        {
            if (EditorApplication.isCompiling || EditorApplication.isUpdating) return;
            if (_changeNotificationScheduled) return;
            _changeNotificationScheduled = true;
            EditorApplication.delayCall += FireChanged;
        }

        private static void FireChanged()
        {
            _changeNotificationScheduled = false;
            try
            {
                Changed?.Invoke();
            }
            catch (Exception exception)
            {
                Utils.LogWarning(nameof(AvatarUploadRegistryStore),
                    $"Failed to notify avatar upload registry listeners: {exception.Message}");
            }
        }

    }
}
#endif
