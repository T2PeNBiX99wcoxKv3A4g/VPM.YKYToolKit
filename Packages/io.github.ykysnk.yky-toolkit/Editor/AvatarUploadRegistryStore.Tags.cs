#if YKYTOOLKIT_VRC_AVATARS
using System;
using System.Collections.Generic;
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
        /// <summary>
        ///     Adds a project tag definition if needed and returns its stable hash. Project tag references stored on
        ///     avatars are hashes, while the registry keeps the display name alongside each hash.
        /// </summary>
        internal static string EnsureProjectTag(string? rawTag)
        {
            var normalized = AvatarUploaderMetadata.NormalizeProjectTag(rawTag);
            if (normalized.Length == 0) return string.Empty;

            var hash = AvatarUploaderMetadata.HashProjectTag(normalized);
            if (hash.Length == 0) return string.Empty;

            try
            {
                var registry = EnsureRegistry();
                var canonical = EnsureProjectTagDefinitionCore(registry, normalized, out var changed);
                if (changed) SaveRegistryInternal(registry);
                return canonical.Length > 0 ? canonical : hash;
            }
            catch (Exception exception)
            {
                Utils.LogError(nameof(AvatarUploadRegistryStore),
                    $"Failed to register project tag '{normalized}': {exception.Message}");
                return hash;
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
                var importedNames = new List<string>();
                var seenHashes = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                if (rawTags != null)
                {
                    foreach (var rawTag in rawTags)
                    {
                        var name = AvatarUploaderMetadata.NormalizeProjectTag(rawTag);
                        if (name.Length == 0) continue;
                        var hash = AvatarUploaderMetadata.HashProjectTag(name);
                        if (hash.Length == 0 || !seenHashes.Add(hash)) continue;
                        importedNames.Add(name);
                    }
                }

                totalCount = importedNames.Count;
                foreach (var name in importedNames)
                {
                    var hash = AvatarUploaderMetadata.HashProjectTag(name);
                    if (FindProjectTagIndex(registry, hash) < 0) addedCount++;
                    EnsureProjectTagDefinitionCore(registry, name, out var tagChanged);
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
                        if (!TryResolveKnownProjectTagHash(registry, rawTag, out var hash)) continue;
                        if (ContainsIgnoreCase(normalized, hash)) continue;
                        normalized.Add(hash);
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

        /// <summary>
        ///     Removes a project tag definition and cached references from the registry, and removes it from components in
        ///     currently loaded scenes. Closed scenes are not opened; their components drop the stale hash when loaded.
        /// </summary>
        internal static bool RemoveProjectTag(string tagOrHash)
        {
            var hash = AvatarUploaderMetadata.ToProjectTagHash(tagOrHash);
            if (hash.Length == 0) return false;

            try
            {
                var registry = EnsureRegistry();
                var changed = EnsureRegistryCollections(registry);
                var removedFromRegistry = false;
                for (var i = registry.projectTags.Count - 1; i >= 0; i--)
                {
                    if (!string.Equals(registry.projectTags[i], hash, StringComparison.OrdinalIgnoreCase)) continue;
                    registry.projectTags.RemoveAt(i);
                    if (i < registry.projectTagNames.Count) registry.projectTagNames.RemoveAt(i);
                    removedFromRegistry = true;
                }

                if (RemoveProjectTagFromList(registry.excludedFilterTags, hash)) changed = true;
                if (RemoveProjectTagFromCachedEntries(registry, hash)) changed = true;
                if (removedFromRegistry) changed = true;

                var removedFromLoadedScenes = RemoveProjectTagFromLoadedScenes(hash);
                if (changed) SaveRegistryInternal(registry);
                return changed || removedFromLoadedScenes;
            }
            catch (Exception exception)
            {
                Utils.LogError(nameof(AvatarUploadRegistryStore),
                    $"Failed to remove project tag '{hash}': {exception.Message}");
                return false;
            }
        }

        internal static string GetProjectTagName(AvatarUploadRegistry? registry, string? hash)
        {
            if (registry == null || string.IsNullOrWhiteSpace(hash)) return string.Empty;
            var index = FindProjectTagIndex(registry, hash);
            if (index < 0) return string.Empty;
            if (registry.projectTagNames != null && index < registry.projectTagNames.Count)
            {
                var name = AvatarUploaderMetadata.NormalizeProjectTag(registry.projectTagNames[index]);
                if (name.Length > 0) return name;
            }

            return registry.projectTags[index] ?? string.Empty;
        }

        internal static bool TryResolveKnownProjectTagHash(AvatarUploadRegistry? registry, string? rawValueOrHash,
            out string hash)
        {
            hash = string.Empty;
            if (registry == null || registry.projectTags == null || string.IsNullOrWhiteSpace(rawValueOrHash))
                return false;
            var candidate = AvatarUploaderMetadata.ToProjectTagHash(rawValueOrHash);
            if (candidate.Length == 0 || FindProjectTagIndex(registry, candidate) < 0) return false;
            hash = candidate;
            return true;
        }

        internal static int FindProjectTagIndex(AvatarUploadRegistry? registry, string? hash)
        {
            if (registry == null || registry.projectTags == null || string.IsNullOrWhiteSpace(hash)) return -1;
            var key = hash!.Trim();
            for (var i = 0; i < registry.projectTags.Count; i++)
            {
                if (string.Equals(registry.projectTags[i], key, StringComparison.OrdinalIgnoreCase)) return i;
            }

            return -1;
        }

        internal static List<string> NormalizeProjectTagReferences(AvatarUploadRegistry registry,
            IEnumerable<string>? rawTags)
        {
            var result = new List<string>();
            if (rawTags == null) return result;
            foreach (var rawTag in rawTags)
            {
                if (!TryResolveKnownProjectTagHash(registry, rawTag, out var hash)) continue;
                if (ContainsIgnoreCase(result, hash)) continue;
                result.Add(hash);
            }

            return result;
        }

        private static string EnsureProjectTagDefinitionCore(AvatarUploadRegistry registry, string? rawTag,
            out bool changed)
        {
            changed = false;
            var normalized = AvatarUploaderMetadata.NormalizeProjectTag(rawTag);
            if (normalized.Length == 0) return string.Empty;
            var hash = AvatarUploaderMetadata.HashProjectTag(normalized);
            if (hash.Length == 0) return string.Empty;

            var index = FindProjectTagIndex(registry, hash);
            if (index >= 0)
            {
                if (index >= registry.projectTagNames.Count) return registry.projectTags[index] ?? hash;
                return registry.projectTags[index] ?? hash;
            }

            registry.projectTags.Add(hash);
            registry.projectTagNames.Add(normalized);
            changed = true;
            return hash;
        }

        /// <summary>
        ///     Migrates legacy plain-text tag storage to hashes and keeps registry tag lists and cached entries aligned.
        /// </summary>
        private static bool EnsureProjectTagStorage(AvatarUploadRegistry registry)
        {
            var originalTags = registry.projectTags ?? new List<string>();
            var originalNames = registry.projectTagNames ?? new List<string>();
            var hashes = new List<string>();
            var names = new List<string>();
            var known = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

            for (var i = 0; i < originalTags.Count; i++)
            {
                var rawTag = originalTags[i];
                var rawName = i < originalNames.Count ? originalNames[i] : null;
                string hash;
                string name;
                if (AvatarUploaderMetadata.IsProjectTagHash(rawTag))
                {
                    hash = rawTag!.Trim().ToLowerInvariant();
                    name = AvatarUploaderMetadata.NormalizeProjectTag(rawName);
                    if (name.Length == 0) name = hash;
                }
                else
                {
                    name = AvatarUploaderMetadata.NormalizeProjectTag(rawName);
                    if (name.Length == 0) name = AvatarUploaderMetadata.NormalizeProjectTag(rawTag);
                    hash = AvatarUploaderMetadata.HashProjectTag(name);
                }

                if (hash.Length == 0 || name.Length == 0) continue;
                if (known.ContainsKey(hash)) continue;
                hashes.Add(hash);
                names.Add(name);
                known[hash] = name;
            }

            var changed = false;
            if (!StringListEquals(registry.projectTags, hashes) ||
                !StringListEquals(registry.projectTagNames, names))
            {
                registry.projectTags ??= new List<string>();
                registry.projectTags.Clear();
                registry.projectTags.AddRange(hashes);
                registry.projectTagNames ??= new List<string>();
                registry.projectTagNames.Clear();
                registry.projectTagNames.AddRange(names);
                changed = true;
            }

            var normalizedExcluded = new List<string>();
            if (registry.excludedFilterTags != null)
            {
                foreach (var rawTag in registry.excludedFilterTags)
                {
                    if (!TryResolveHashFromMap(known, rawTag, out var hash)) continue;
                    if (ContainsIgnoreCase(normalizedExcluded, hash)) continue;
                    normalizedExcluded.Add(hash);
                }
            }

            if (registry.excludedFilterTags == null ||
                !StringListEquals(registry.excludedFilterTags, normalizedExcluded))
            {
                registry.excludedFilterTags ??= new List<string>();
                registry.excludedFilterTags.Clear();
                registry.excludedFilterTags.AddRange(normalizedExcluded);
                changed = true;
            }

            if (registry.entries != null)
            {
                foreach (var entry in registry.entries)
                {
                    if (entry == null) continue;
                    var normalizedTags = new List<string>();
                    if (entry.cachedProjectTags != null)
                    {
                        foreach (var rawTag in entry.cachedProjectTags)
                        {
                            if (!TryResolveHashFromMap(known, rawTag, out var hash)) continue;
                            if (ContainsIgnoreCase(normalizedTags, hash)) continue;
                            normalizedTags.Add(hash);
                        }
                    }

                    if (entry.cachedProjectTags == null ||
                        !StringListEquals(entry.cachedProjectTags, normalizedTags))
                    {
                        entry.cachedProjectTags ??= new List<string>();
                        entry.cachedProjectTags.Clear();
                        entry.cachedProjectTags.AddRange(normalizedTags);
                        changed = true;
                    }
                }
            }

            if (registry.projectTagFormatVersion != AvatarUploadRegistry.CurrentProjectTagFormatVersion)
            {
                registry.projectTagFormatVersion = AvatarUploadRegistry.CurrentProjectTagFormatVersion;
                changed = true;
            }

            return changed;
        }

        private static bool TryResolveHashFromMap(Dictionary<string, string> known, string? rawValueOrHash,
            out string hash)
        {
            hash = string.Empty;
            if (string.IsNullOrWhiteSpace(rawValueOrHash)) return false;
            var candidate = AvatarUploaderMetadata.ToProjectTagHash(rawValueOrHash);
            if (candidate.Length == 0 || !known.ContainsKey(candidate)) return false;
            hash = candidate;
            return true;
        }

        private static bool RemoveProjectTagFromLoadedScenes(string hash)
        {
            var removed = false;
            for (var i = 0; i < SceneManager.sceneCount; i++)
            {
                var scene = SceneManager.GetSceneAt(i);
                if (!scene.IsValid() || !scene.isLoaded) continue;
                if (EditorSceneManager.IsPreviewScene(scene)) continue;

                GameObject[] roots;
                try
                {
                    roots = scene.GetRootGameObjects();
                }
                catch (Exception)
                {
                    continue;
                }

                foreach (var root in roots)
                {
                    if (root == null) continue;
                    var components = root.GetComponentsInChildren<AvatarUploadSettings>(true);
                    foreach (var component in components)
                    {
                        if (!RemoveProjectTagFromComponent(component, hash)) continue;
                        removed = true;
                    }
                }
            }

            return removed;
        }

        private static bool RemoveProjectTagFromComponent(AvatarUploadSettings? component, string hash)
        {
            if (component == null || component.projectTags == null) return false;
            var removed = false;
            for (var i = component.projectTags.Count - 1; i >= 0; i--)
            {
                var existing = AvatarUploaderMetadata.ToProjectTagHash(component.projectTags[i]);
                if (!string.Equals(existing, hash, StringComparison.OrdinalIgnoreCase)) continue;
                component.projectTags.RemoveAt(i);
                removed = true;
            }

            if (!removed) return false;
            MarkSettingsDirty(component);
            var scene = component.gameObject != null ? component.gameObject.scene : default;
            if (scene.IsValid()) EditorSceneManager.MarkSceneDirty(scene);
            return true;
        }

        private static bool RemoveProjectTagFromList(List<string>? tags, string hash)
        {
            var removed = false;
            if (tags == null) return false;
            for (var i = tags.Count - 1; i >= 0; i--)
            {
                var existing = AvatarUploaderMetadata.ToProjectTagHash(tags[i]);
                if (!string.Equals(existing, hash, StringComparison.OrdinalIgnoreCase)) continue;
                tags.RemoveAt(i);
                removed = true;
            }

            return removed;
        }

        private static bool RemoveProjectTagFromCachedEntries(AvatarUploadRegistry registry, string hash)
        {
            var removed = false;
            if (registry.entries == null) return false;
            foreach (var entry in registry.entries)
            {
                if (entry == null) continue;
                if (RemoveProjectTagFromList(entry.cachedProjectTags, hash)) removed = true;
            }

            return removed;
        }
    }
}
#endif
