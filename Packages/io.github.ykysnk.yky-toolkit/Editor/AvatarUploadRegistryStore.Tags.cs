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
        internal static string EnsureProjectTag(string? rawTag)
        {
            var normalized = AvatarUploaderMetadata.NormalizeProjectTag(rawTag);
            if (normalized.Length == 0) return string.Empty;

            try
            {
                var registry = EnsureRegistry();
                var canonical = EnsureProjectTagCore(registry, normalized, out var changed);
                if (changed) SaveRegistryInternal(registry);
                return canonical;
            }
            catch (Exception exception)
            {
                Utils.LogError(nameof(AvatarUploadRegistryStore),
                    $"Failed to register project tag '{normalized}': {exception.Message}");
                return normalized;
            }
        }

        internal static bool ImportProjectTags(IEnumerable<string>? rawTags, out int totalCount, out int addedCount, out string error)
        {
            totalCount = 0;
            addedCount = 0;
            error = string.Empty;
            try
            {
                var registry = EnsureRegistry();
                var changed = EnsureRegistryCollections(registry);
                var normalized = new List<string>();
                if (rawTags != null)
                {
                    foreach (var rawTag in rawTags)
                    {
                        var tag = AvatarUploaderMetadata.NormalizeProjectTag(rawTag);
                        if (tag.Length == 0) continue;
                        if (ContainsIgnoreCase(normalized, tag)) continue;
                        normalized.Add(tag);
                    }
                }

                totalCount = normalized.Count;
                foreach (var tag in normalized)
                {
                    if (!ContainsIgnoreCase(registry.projectTags, tag)) addedCount++;
                    EnsureProjectTagCore(registry, tag, out var tagChanged);
                    if (tagChanged) changed = true;
                }

                if (changed) SaveRegistryInternal(registry);
                return true;
            }
            catch (Exception exception)
            {
                error = exception.Message;
                Utils.LogError(nameof(AvatarUploadRegistryStore),
                    $"Failed to import project tags: {exception.Message}");
                return false;
            }
        }

        internal static bool SetExcludedFilterTags(IEnumerable<string>? tags)
        {
            try
            {
                var registry = EnsureRegistry();
                var changed = EnsureRegistryCollections(registry);
                var normalized = new List<string>();
                if (tags != null)
                {
                    foreach (var rawTag in tags)
                    {
                        var tag = AvatarUploaderMetadata.NormalizeProjectTag(rawTag);
                        if (tag.Length == 0) continue;
                        if (ContainsIgnoreCase(normalized, tag)) continue;
                        normalized.Add(tag);
                    }
                }

                if (!StringListEquals(registry.excludedFilterTags, normalized))
                {
                    registry.excludedFilterTags.Clear();
                    registry.excludedFilterTags.AddRange(normalized);
                    changed = true;
                }

                if (changed) SaveRegistryInternal(registry);
                return changed;
            }
            catch (Exception exception)
            {
                Utils.LogError(nameof(AvatarUploadRegistryStore),
                    $"Failed to save excluded avatar filter tags: {exception.Message}");
                return false;
            }
        }

        internal static bool RemoveProjectTag(string tag)
        {
            var normalized = AvatarUploaderMetadata.NormalizeProjectTag(tag);
            if (normalized.Length == 0) return false;

            try
            {
                var registry = EnsureRegistry();
                var changed = EnsureRegistryCollections(registry);
                for (var i = registry.projectTags.Count - 1; i >= 0; i--)
                {
                    var existing = AvatarUploaderMetadata.NormalizeProjectTag(registry.projectTags[i]);
                    if (!string.Equals(existing, normalized, StringComparison.OrdinalIgnoreCase)) continue;
                    registry.projectTags.RemoveAt(i);
                    changed = true;
                }

                if (RemoveProjectTagFromList(registry.excludedFilterTags, normalized)) changed = true;

                foreach (var entry in registry.entries)
                {
                    if (entry == null || entry.cachedProjectTags == null) continue;
                    for (var i = entry.cachedProjectTags.Count - 1; i >= 0; i--)
                    {
                        var cached = AvatarUploaderMetadata.NormalizeProjectTag(entry.cachedProjectTags[i]);
                        if (!string.Equals(cached, normalized, StringComparison.OrdinalIgnoreCase)) continue;
                        entry.cachedProjectTags.RemoveAt(i);
                        changed = true;
                    }
                }

                if (changed) SaveRegistryInternal(registry);
                return changed;
            }
            catch (Exception exception)
            {
                Utils.LogError(nameof(AvatarUploadRegistryStore),
                    $"Failed to remove project tag '{normalized}': {exception.Message}");
                return false;
            }
        }

        internal static bool RemoveProjectTagEverywhere(string tag)
        {
            var normalized = AvatarUploaderMetadata.NormalizeProjectTag(tag);
            if (normalized.Length == 0) return false;
            if (EditorApplication.isCompiling || EditorApplication.isUpdating || EditorApplication.isPlayingOrWillChangePlaymode) return false;
            if (_inRegistration) return false;

            _inRegistration = true;
            try
            {
                var registry = EnsureRegistry();
                var changed = EnsureRegistryCollections(registry);
                if (RemoveProjectTagFromList(registry.projectTags, normalized)) changed = true;
                if (RemoveProjectTagFromList(registry.excludedFilterTags, normalized)) changed = true;
                if (RemoveProjectTagFromCachedEntries(registry, normalized)) changed = true;

                string[] allPaths;
                try
                {
                    allPaths = AssetDatabase.GetAllAssetPaths();
                }
                catch (Exception exception)
                {
                    Utils.LogWarning(nameof(AvatarUploadRegistryStore),
                        $"Failed to enumerate project assets while removing project tag '{normalized}': {exception.Message}");
                    allPaths = Array.Empty<string>();
                }

                var loadedScenePaths = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                var sceneCount = SceneManager.sceneCount;
                for (var i = 0; i < sceneCount; i++)
                {
                    var scene = SceneManager.GetSceneAt(i);
                    if (!scene.IsValid() || !scene.isLoaded) continue;
                    if (EditorSceneManager.IsPreviewScene(scene)) continue;

                    var scenePath = scene.path ?? string.Empty;
                    var sceneTrackable = scenePath.Length > 0;
                    if (sceneTrackable) loadedScenePaths.Add(scenePath);

                    // Preserve the user's pending edit before changing component tag lists.
                    SaveSceneIfDirty(scene, "before removing project tag");
                    var sceneChanged = false;
                    GameObject[] roots;
                    try
                    {
                        roots = scene.GetRootGameObjects();
                    }
                    catch (Exception exception)
                    {
                        Utils.LogWarning(nameof(AvatarUploadRegistryStore), $"Could not inspect open scene '{scenePath}': {exception.Message}");
                        continue;
                    }

                    foreach (var root in roots)
                    {
                        if (root == null) continue;
                        var components = root.GetComponentsInChildren<AvatarUploadSettings>(true);
                        foreach (var component in components)
                        {
                            if (!RemoveProjectTagFromComponent(component, normalized)) continue;
                            sceneChanged = true;
                            changed = true;
                        }
                    }

                    if (sceneTrackable && sceneChanged) SaveSceneIfDirty(scene, "after removing project tag");
                }

                // Scan the remaining saved scenes additively one at a time so project tags are removed from
                // components that live in scenes which are not currently open.
                foreach (var path in allPaths)
                {
                    if (string.IsNullOrEmpty(path)) continue;
                    if (!path.StartsWith("Assets/", StringComparison.OrdinalIgnoreCase)) continue;
                    if (!path.EndsWith(".unity", StringComparison.OrdinalIgnoreCase)) continue;
                    if (loadedScenePaths.Contains(path)) continue;

                    Scene openedScene = default;
                    var openedHere = false;
                    try
                    {
                        openedScene = EditorSceneManager.OpenScene(path, OpenSceneMode.Additive);
                        if (!openedScene.IsValid() || !openedScene.isLoaded) continue;
                        openedHere = true;

                        var sceneChanged = false;
                        foreach (var root in openedScene.GetRootGameObjects())
                        {
                            if (root == null) continue;
                            var components = root.GetComponentsInChildren<AvatarUploadSettings>(true);
                            foreach (var component in components)
                            {
                                if (!RemoveProjectTagFromComponent(component, normalized)) continue;
                                sceneChanged = true;
                                changed = true;
                            }
                        }

                        if (sceneChanged)
                        {
                            EditorSceneManager.MarkSceneDirty(openedScene);
                            SaveSceneIfDirty(openedScene, "after removing project tag");
                        }
                    }
                    catch (Exception exception)
                    {
                        Utils.LogWarning(nameof(AvatarUploadRegistryStore),
                            $"Could not scan closed scene '{path}' while removing project tag: {exception.Message}");
                    }
                    finally
                    {
                        if (openedHere && openedScene.IsValid() && openedScene.isLoaded)
                        {
                            try
                            {
                                EditorSceneManager.CloseScene(openedScene, true);
                            }
                            catch (Exception exception)
                            {
                                Utils.LogWarning(nameof(AvatarUploadRegistryStore),
                                    $"Could not close scene '{path}' after removing project tag: {exception.Message}");
                            }
                            ReleaseMemoryAfterSceneChange();
                        }
                    }
                }

                // Never re-register the removed tag while scanning; clean the registry collections directly once more
                // in case a pending editor callback touched them during this operation.
                if (RemoveProjectTagFromList(registry.projectTags, normalized)) changed = true;
                if (RemoveProjectTagFromList(registry.excludedFilterTags, normalized)) changed = true;
                if (RemoveProjectTagFromCachedEntries(registry, normalized)) changed = true;

                if (changed) SaveRegistryInternal(registry);
                return changed;
            }
            catch (Exception exception)
            {
                Utils.LogError(nameof(AvatarUploadRegistryStore),
                    $"Failed to remove project tag '{normalized}' everywhere: {exception.Message}");
                return false;
            }
            finally
            {
                _inRegistration = false;
            }
        }

        private static bool RemoveProjectTagFromComponent(AvatarUploadSettings? component, string normalizedTag)
        {
            if (component == null || component.projectTags == null) return false;
            var removed = false;
            for (var i = component.projectTags.Count - 1; i >= 0; i--)
            {
                var existing = AvatarUploaderMetadata.NormalizeProjectTag(component.projectTags[i]);
                if (!string.Equals(existing, normalizedTag, StringComparison.OrdinalIgnoreCase)) continue;
                component.projectTags.RemoveAt(i);
                removed = true;
            }

            if (!removed) return false;
            MarkSettingsDirty(component);
            Scene scene = component.gameObject != null ? component.gameObject.scene : default;
            if (scene.IsValid()) EditorSceneManager.MarkSceneDirty(scene);
            return true;
        }

        private static bool RemoveProjectTagFromList(List<string>? tags, string normalizedTag)
        {
            if (tags == null) return false;
            var removed = false;
            for (var i = tags.Count - 1; i >= 0; i--)
            {
                var existing = AvatarUploaderMetadata.NormalizeProjectTag(tags[i]);
                if (!string.Equals(existing, normalizedTag, StringComparison.OrdinalIgnoreCase)) continue;
                tags.RemoveAt(i);
                removed = true;
            }

            return removed;
        }

        private static bool RemoveProjectTagFromCachedEntries(AvatarUploadRegistry registry, string normalizedTag)
        {
            var removed = false;
            if (registry.entries == null) return false;
            foreach (var entry in registry.entries)
            {
                if (entry == null) continue;
                if (RemoveProjectTagFromList(entry.cachedProjectTags, normalizedTag)) removed = true;
            }

            return removed;
        }

    }
}
#endif
