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
    /// <summary>
    ///     Maintains the project-wide <see cref="AvatarUploadRegistry" /> asset and keeps each component's cached entry in
    ///     sync with the avatar root's <see cref="AvatarUploadSettings" /> values.
    /// </summary>
    internal static class AvatarUploadRegistryStore
    {
        private static AvatarUploadRegistry? _cachedRegistry;
        private static AvatarUploadRegistry? _fallbackRegistry;
        private static bool _fallbackLogged;
        private static int _suppressDepth;
        private static bool _inRegistration;

        internal static AvatarUploadRegistry EnsureRegistry()
        {
            if (_cachedRegistry != null)
            {
                if (string.Equals(AssetDatabase.GetAssetPath(_cachedRegistry), AvatarUploadRegistry.AssetPath, StringComparison.OrdinalIgnoreCase))
                    return _cachedRegistry;
                _cachedRegistry = null;
            }

            try
            {
                var loaded = AssetDatabase.LoadAssetAtPath<AvatarUploadRegistry>(AvatarUploadRegistry.AssetPath);
                if (loaded != null)
                {
                    EnsureFolders();
                    _cachedRegistry = loaded;
                    return loaded;
                }

                EnsureFolders();
                var existing = AssetDatabase.LoadMainAssetAtPath(AvatarUploadRegistry.AssetPath);
                if (existing != null)
                {
                    if (!_fallbackLogged)
                    {
                        _fallbackLogged = true;
                        Utils.LogError(nameof(AvatarUploadRegistryStore),
                            $"An asset that is not an AvatarUploadRegistry already exists at '{AvatarUploadRegistry.AssetPath}'. " +
                            "The registry cannot be saved until that asset is moved or removed.");
                    }

                    return GetFallbackRegistry();
                }

                var registry = ScriptableObject.CreateInstance<AvatarUploadRegistry>();
                registry.name = "AvatarUploadRegistry";
                AssetDatabase.CreateAsset(registry, AvatarUploadRegistry.AssetPath);
                EditorUtility.SetDirty(registry);
                AssetDatabase.SaveAssetIfDirty(registry);
                _cachedRegistry = registry;
                return registry;
            }
            catch (Exception exception)
            {
                Utils.LogError(nameof(AvatarUploadRegistryStore),
                    $"Failed to create or load the avatar upload registry: {exception.Message}");
                return GetFallbackRegistry();
            }
        }

        internal static void Register(AvatarUploadSettings settings)
        {
            if (settings == null || settings.gameObject == null) return;
            if (_suppressDepth > 0 || _inRegistration) return;
            if (EditorApplication.isCompiling || EditorApplication.isUpdating || EditorApplication.isPlayingOrWillChangePlaymode) return;

            if (!EditorUtility.IsPersistent(settings))
            {
                var stage = PrefabStageUtility.GetPrefabStage(settings.gameObject);
                if (stage == null && IsTemporaryPreviewScene(settings))
                {
                    // Temporary preview/prefab-contents objects never enter the registry, but still get a stable id so
                    // saving prefab contents keeps the same id when the prefab is registered later.
                    EnsureIdForTemporaryObject(settings);
                    return;
                }
            }

            _inRegistration = true;
            try
            {
                var registry = EnsureRegistry();
                var registryChanged = RegisterCore(settings, registry, out _);
                if (registryChanged) SaveRegistryInternal(registry);
            }
            catch (Exception exception)
            {
                Utils.LogError(nameof(AvatarUploadRegistryStore),
                    $"Failed to register avatar upload settings: {exception.Message}");
            }
            finally
            {
                _inRegistration = false;
            }
        }

        internal static IDisposable SuppressRegistration()
        {
            _suppressDepth++;
            return new SuppressionScope();
        }

        internal static AvatarUploadSettings? ResolveEntry(AvatarUploadRegistryEntry entry)
        {
            if (entry == null) return null;

            if (entry.sourceKind == AvatarUploadSourceKind.PrefabAsset)
            {
                if (string.IsNullOrEmpty(entry.assetPath)) return null;
                GameObject? prefab = null;
                try
                {
                    prefab = AssetDatabase.LoadAssetAtPath<GameObject>(entry.assetPath);
                }
                catch (Exception)
                {
                    prefab = null;
                }

                if (prefab == null) return null;
                var components = prefab.GetComponentsInChildren<AvatarUploadSettings>(true);
                if (components == null || components.Length == 0) return null;
                if (!string.IsNullOrEmpty(entry.id))
                {
                    foreach (var component in components)
                    {
                        if (component != null && string.Equals(component.uploaderId, entry.id, StringComparison.Ordinal))
                            return component;
                    }
                }

                return components.Length == 1 ? components[0] : null;
            }

            if (entry.sourceKind == AvatarUploadSourceKind.SceneObject)
            {
                if (!string.IsNullOrEmpty(entry.globalObjectId))
                {
                    try
                    {
                        if (GlobalObjectId.TryParse(entry.globalObjectId, out var globalObjectId))
                        {
                            var resolved = GlobalObjectId.GlobalObjectIdentifierToObjectSlow(globalObjectId) as AvatarUploadSettings;
                            if (resolved != null && IsMatchingSceneObject(resolved, entry)) return resolved;
                        }
                    }
                    catch (Exception)
                    {
                        // Fall back to searching loaded scene objects below.
                    }
                }

                if (TryFindLoadedSceneObject(entry, out var fallback)) return fallback;
            }

            return null;
        }

        internal static void RefreshFromProject()
        {
            if (EditorApplication.isCompiling || EditorApplication.isUpdating || EditorApplication.isPlayingOrWillChangePlaymode) return;
            if (_inRegistration) return;

            _inRegistration = true;
            try
            {
                var registry = EnsureRegistry();
                var registryChanged = EnsureRegistryCollections(registry);
                if (DedupeEntries(registry)) registryChanged = true;

                // Scan every prefab asset under Assets so prefab avatars, including nested prefabs, are indexed.
                var prefabIds = new Dictionary<string, HashSet<string>>(StringComparer.OrdinalIgnoreCase);
                var changedPrefabPaths = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                string[] allPaths;
                try
                {
                    allPaths = AssetDatabase.GetAllAssetPaths();
                }
                catch (Exception exception)
                {
                    Utils.LogWarning(nameof(AvatarUploadRegistryStore),
                        $"Failed to enumerate project assets while refreshing the avatar upload registry: {exception.Message}");
                    allPaths = Array.Empty<string>();
                }

                foreach (var path in allPaths)
                {
                    if (string.IsNullOrEmpty(path)) continue;
                    if (!path.StartsWith("Assets/", StringComparison.OrdinalIgnoreCase)) continue;
                    if (!path.EndsWith(".prefab", StringComparison.OrdinalIgnoreCase)) continue;
                    // VRChat SDK generates prefab-id-v1_* prefabs when building avatars; they are derived copies and
                    // must not take over the registry entry of the source avatar prefab.
                    if (Path.GetFileName(path).StartsWith("prefab-id-v1_", StringComparison.OrdinalIgnoreCase)) continue;

                    GameObject? prefab;
                    try
                    {
                        prefab = AssetDatabase.LoadAssetAtPath<GameObject>(path);
                    }
                    catch (Exception exception)
                    {
                        Utils.LogWarning(nameof(AvatarUploadRegistryStore), $"Could not load prefab '{path}': {exception.Message}");
                        continue;
                    }

                    if (prefab == null) continue;
                    AvatarUploadSettings[] components;
                    try
                    {
                        components = prefab.GetComponentsInChildren<AvatarUploadSettings>(true);
                    }
                    catch (Exception exception)
                    {
                        Utils.LogWarning(nameof(AvatarUploadRegistryStore), $"Could not inspect prefab '{path}': {exception.Message}");
                        continue;
                    }

                    if (components == null || components.Length == 0) continue;
                    if (!prefabIds.TryGetValue(path, out var ids))
                    {
                        ids = new HashSet<string>(StringComparer.Ordinal);
                        prefabIds[path] = ids;
                    }

                    var prefabSettingsChanged = false;
                    foreach (var component in components)
                    {
                        if (component == null) continue;
                        // Components inherited from a base prefab live in their source asset; skip them so scanning a
                        // prefab variant does not overwrite the source entry with the variant's asset path.
                        if (IsInheritedPrefabComponent(component)) continue;
                        if (RegisterCore(component, registry, out var settingsChanged)) registryChanged = true;
                        if (settingsChanged) prefabSettingsChanged = true;
                        if (!string.IsNullOrEmpty(component.uploaderId)) ids.Add(component.uploaderId);
                    }

                    if (prefabSettingsChanged) changedPrefabPaths.Add(path);
                }

                foreach (var path in changedPrefabPaths)
                {
                    GameObject? prefab = null;
                    try
                    {
                        prefab = AssetDatabase.LoadAssetAtPath<GameObject>(path);
                        if (prefab == null) continue;
                        EditorUtility.SetDirty(prefab);
                        AssetDatabase.SaveAssetIfDirty(prefab);
                    }
                    catch (Exception exception)
                    {
                        Utils.LogWarning(nameof(AvatarUploadRegistryStore), $"Could not save updated prefab '{path}': {exception.Message}");
                    }
                }

                // Scan open scenes.
                var scannedSceneIds = new Dictionary<string, HashSet<string>>(StringComparer.OrdinalIgnoreCase);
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
                    var sceneIds = new HashSet<string>(StringComparer.Ordinal);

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
                            if (component == null) continue;
                            // Prefab instances placed in a scene inherit the component from their prefab asset; skip
                            // them so the registry keeps pointing at the prefab rather than the scene path.
                            if (IsInheritedPrefabComponent(component)) continue;
                            if (RegisterCore(component, registry, out var settingsChanged)) registryChanged = true;
                            if (settingsChanged)
                            {
                                EditorUtility.SetDirty(component);
                                if (component.gameObject.scene.IsValid())
                                    EditorSceneManager.MarkSceneDirty(component.gameObject.scene);
                            }

                            if (!string.IsNullOrEmpty(component.uploaderId)) sceneIds.Add(component.uploaderId);
                        }
                    }

                    if (sceneTrackable)
                    {
                        if (scannedSceneIds.TryGetValue(scenePath, out var knownIds)) knownIds.UnionWith(sceneIds);
                        else scannedSceneIds[scenePath] = sceneIds;
                    }
                }

                // Scan the remaining saved scene assets under Assets so avatars in closed scenes are discovered too.
                // Scenes are opened additively one at a time and closed without being saved (unless registration had to
                // assign a missing uploader id or normalize tags).
                foreach (var path in allPaths)
                {
                    if (string.IsNullOrEmpty(path)) continue;
                    if (!path.StartsWith("Assets/", StringComparison.OrdinalIgnoreCase)) continue;
                    if (!path.EndsWith(".unity", StringComparison.OrdinalIgnoreCase)) continue;
                    if (loadedScenePaths.Contains(path)) continue;
                    if (scannedSceneIds.ContainsKey(path)) continue;

                    Scene openedScene = default;
                    var openedHere = false;
                    try
                    {
                        openedScene = EditorSceneManager.OpenScene(path, OpenSceneMode.Additive);
                        if (!openedScene.IsValid() || !openedScene.isLoaded) continue;
                        openedHere = true;

                        var sceneIds = new HashSet<string>(StringComparer.Ordinal);
                        var sceneSettingsChanged = false;
                        foreach (var root in openedScene.GetRootGameObjects())
                        {
                            if (root == null) continue;
                            var components = root.GetComponentsInChildren<AvatarUploadSettings>(true);
                            foreach (var component in components)
                            {
                                if (component == null) continue;
                                if (IsInheritedPrefabComponent(component)) continue;
                                if (RegisterCore(component, registry, out var settingsChanged)) registryChanged = true;
                                if (settingsChanged)
                                {
                                    EditorUtility.SetDirty(component);
                                    sceneSettingsChanged = true;
                                }

                                if (!string.IsNullOrEmpty(component.uploaderId)) sceneIds.Add(component.uploaderId);
                            }
                        }

                        scannedSceneIds[path] = sceneIds;
                        if (sceneSettingsChanged)
                        {
                            EditorSceneManager.MarkSceneDirty(openedScene);
                            EditorSceneManager.SaveScene(openedScene);
                        }
                    }
                    catch (Exception exception)
                    {
                        Utils.LogWarning(nameof(AvatarUploadRegistryStore),
                            $"Could not scan closed scene '{path}': {exception.Message}");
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
                                    $"Could not close scene '{path}' after scanning it: {exception.Message}");
                            }
                        }
                    }
                }

                // Prune stale prefab entries and scene entries that no longer exist in their source asset.
                for (var i = registry.entries.Count - 1; i >= 0; i--)
                {
                    var entry = registry.entries[i];
                    if (entry == null)
                    {
                        registry.entries.RemoveAt(i);
                        registryChanged = true;
                        continue;
                    }

                    if (entry.sourceKind == AvatarUploadSourceKind.PrefabAsset)
                    {
                        var path = entry.assetPath ?? string.Empty;
                        if (path.Length == 0 ||
                            string.IsNullOrEmpty(entry.id) ||
                            !prefabIds.TryGetValue(path, out var ids) ||
                            !ids.Contains(entry.id))
                        {
                            registry.entries.RemoveAt(i);
                            registryChanged = true;
                        }

                        continue;
                    }

                    if (entry.sourceKind != AvatarUploadSourceKind.SceneObject) continue;
                    var sceneAssetPath = entry.assetPath ?? string.Empty;
                    if (sceneAssetPath.Length == 0)
                    {
                        // Entries from an unsaved scene can only stay while the scene object still resolves.
                        if (ResolveEntry(entry) == null)
                        {
                            registry.entries.RemoveAt(i);
                            registryChanged = true;
                        }

                        continue;
                    }

                    if (scannedSceneIds.TryGetValue(sceneAssetPath, out var scannedIds))
                    {
                        if (!string.IsNullOrEmpty(entry.id) && scannedIds.Contains(entry.id)) continue;
                        registry.entries.RemoveAt(i);
                        registryChanged = true;
                        continue;
                    }

                    // The scene could not be opened or scanned (or lives outside Assets); keep the entry while the
                    // scene asset still exists so it is not lost because of a transient load failure.
                    SceneAsset? sceneAsset = null;
                    try
                    {
                        sceneAsset = AssetDatabase.LoadAssetAtPath<SceneAsset>(sceneAssetPath);
                    }
                    catch (Exception)
                    {
                        sceneAsset = null;
                    }

                    if (sceneAsset == null)
                    {
                        registry.entries.RemoveAt(i);
                        registryChanged = true;
                    }
                }

                if (registryChanged) SaveRegistryInternal(registry);
            }
            catch (Exception exception)
            {
                Utils.LogError(nameof(AvatarUploadRegistryStore),
                    $"Failed to refresh the avatar upload registry: {exception}");
            }
            finally
            {
                _inRegistration = false;
            }
        }

        internal static void RemoveEntry(string entryId)
        {
            if (string.IsNullOrEmpty(entryId)) return;
            try
            {
                var registry = EnsureRegistry();
                if (EnsureRegistryCollections(registry)) SaveRegistryInternal(registry);
                var removed = false;
                for (var i = registry.entries.Count - 1; i >= 0; i--)
                {
                    var entry = registry.entries[i];
                    if (entry == null)
                    {
                        registry.entries.RemoveAt(i);
                        removed = true;
                        continue;
                    }

                    if (!string.Equals(entry.id, entryId, StringComparison.Ordinal)) continue;
                    registry.entries.RemoveAt(i);
                    removed = true;
                }

                if (removed) SaveRegistryInternal(registry);
            }
            catch (Exception exception)
            {
                Utils.LogError(nameof(AvatarUploadRegistryStore), $"Failed to remove registry entry: {exception.Message}");
            }
        }

        internal static void SaveRegistry()
        {
            try
            {
                var registry = EnsureRegistry();
                SaveRegistryInternal(registry);
            }
            catch (Exception exception)
            {
                Utils.LogError(nameof(AvatarUploadRegistryStore), $"Failed to save the avatar upload registry: {exception.Message}");
            }
        }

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

        private static bool RegisterCore(AvatarUploadSettings settings, AvatarUploadRegistry registry, out bool settingsChanged)
        {
            settingsChanged = false;
            var registryChanged = EnsureRegistryCollections(registry);

            var prefabStage = EditorUtility.IsPersistent(settings) ? null : PrefabStageUtility.GetPrefabStage(settings.gameObject);
            AvatarUploadSourceKind sourceKind;
            string assetPath;
            string globalObjectId;
            string hierarchyPath = BuildTransformPath(settings.transform);

            if (EditorUtility.IsPersistent(settings))
            {
                sourceKind = AvatarUploadSourceKind.PrefabAsset;
                assetPath = AssetDatabase.GetAssetPath(settings) ?? string.Empty;
                globalObjectId = GetGlobalObjectIdString(settings);
            }
            else if (prefabStage != null)
            {
                sourceKind = AvatarUploadSourceKind.PrefabAsset;
                assetPath = prefabStage.assetPath ?? string.Empty;
                globalObjectId = GetGlobalObjectIdString(settings);
            }
            else
            {
                sourceKind = AvatarUploadSourceKind.SceneObject;
                var scene = settings.gameObject.scene;
                assetPath = scene.IsValid() ? scene.path ?? string.Empty : string.Empty;
                globalObjectId = GetGlobalObjectIdString(settings);
            }

            var id = settings.uploaderId ?? string.Empty;
            if (string.IsNullOrWhiteSpace(id))
            {
                id = Guid.NewGuid().ToString("N");
                settings.uploaderId = id;
                settingsChanged = true;
            }

            var canonicalTags = new List<string>();
            if (settings.projectTags != null)
            {
                foreach (var rawTag in settings.projectTags)
                {
                    var canonical = EnsureProjectTagCore(registry, rawTag, out var tagChanged);
                    if (tagChanged) registryChanged = true;
                    if (canonical.Length == 0) continue;
                    if (ContainsIgnoreCase(canonicalTags, canonical)) continue;
                    canonicalTags.Add(canonical);
                }

                if (!StringListEquals(settings.projectTags, canonicalTags))
                {
                    settings.projectTags.Clear();
                    settings.projectTags.AddRange(canonicalTags);
                    settingsChanged = true;
                }
            }
            else
            {
                settings.projectTags = canonicalTags;
                settingsChanged = true;
            }

            if (settingsChanged) MarkSettingsDirty(settings);

            var effectiveName = string.IsNullOrWhiteSpace(settings.avatarName)
                ? settings.gameObject.name
                : settings.avatarName.Trim();
            var thumbnailPath = settings.thumbnail != null ? AssetDatabase.GetAssetPath(settings.thumbnail) ?? string.Empty : string.Empty;

            AvatarUploadRegistryEntry? entry = null;
            for (var i = 0; i < registry.entries.Count; i++)
            {
                var candidate = registry.entries[i];
                if (candidate == null) continue;
                if (!string.Equals(candidate.id, id, StringComparison.Ordinal)) continue;
                entry = candidate;
                break;
            }

            if (entry == null)
            {
                entry = new AvatarUploadRegistryEntry { id = id };
                registry.entries.Add(entry);
                registryChanged = true;
            }

            if (entry.sourceKind != sourceKind)
            {
                entry.sourceKind = sourceKind;
                registryChanged = true;
            }

            if (!string.Equals(entry.assetPath ?? string.Empty, assetPath, StringComparison.Ordinal))
            {
                entry.assetPath = assetPath;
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
            if (!EditorUtility.IsPersistent(settings) && PrefabUtility.IsPartOfPrefabInstance(settings))
                PrefabUtility.RecordPrefabInstancePropertyModifications(settings);
        }

        private static void EnsureIdForTemporaryObject(AvatarUploadSettings settings)
        {
            if (!string.IsNullOrWhiteSpace(settings.uploaderId)) return;
            settings.uploaderId = Guid.NewGuid().ToString("N");
            EditorUtility.SetDirty(settings);
        }

        private static string EnsureProjectTagCore(AvatarUploadRegistry registry, string? rawTag, out bool changed)
        {
            changed = EnsureRegistryCollections(registry);
            var normalized = AvatarUploaderMetadata.NormalizeProjectTag(rawTag);
            if (normalized.Length == 0) return string.Empty;

            for (var i = 0; i < registry.projectTags.Count; i++)
            {
                var existing = AvatarUploaderMetadata.NormalizeProjectTag(registry.projectTags[i]);
                if (existing.Length == 0) continue;
                if (!string.Equals(existing, normalized, StringComparison.OrdinalIgnoreCase)) continue;
                if (!string.Equals(registry.projectTags[i], existing, StringComparison.Ordinal))
                {
                    registry.projectTags[i] = existing;
                    changed = true;
                }

                return existing;
            }

            registry.projectTags.Add(normalized);
            changed = true;
            return normalized;
        }

        private static bool EnsureRegistryCollections(AvatarUploadRegistry registry)
        {
            var changed = false;
            if (registry.projectTags == null)
            {
                registry.projectTags = new List<string>();
                changed = true;
            }

            if (registry.entries == null)
            {
                registry.entries = new List<AvatarUploadRegistryEntry>();
                changed = true;
            }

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
        }

        private static bool IsTemporaryPreviewScene(AvatarUploadSettings settings)
        {
            var scene = settings.gameObject.scene;
            if (scene.IsValid() && EditorSceneManager.IsPreviewScene(scene)) return true;
            return EditorSceneManager.IsPreviewSceneObject(settings);
        }

        private static bool IsMatchingSceneObject(AvatarUploadSettings component, AvatarUploadRegistryEntry entry)
        {
            if (component == null || component.gameObject == null) return false;
            if (EditorUtility.IsPersistent(component)) return false;
            var scene = component.gameObject.scene;
            if (!scene.IsValid() || !scene.isLoaded) return false;
            if (EditorSceneManager.IsPreviewScene(scene)) return false;
            if (!string.IsNullOrEmpty(entry.id) &&
                !string.Equals(component.uploaderId, entry.id, StringComparison.Ordinal)) return false;
            return true;
        }

        private static bool TryFindLoadedSceneObject(AvatarUploadRegistryEntry entry, out AvatarUploadSettings? result)
        {
            result = null;
            AvatarUploadSettings[] all;
            try
            {
                all = Resources.FindObjectsOfTypeAll<AvatarUploadSettings>();
            }
            catch (Exception)
            {
                return false;
            }

            AvatarUploadSettings? hierarchyMatch = null;
            foreach (var component in all)
            {
                if (component == null || component.gameObject == null) continue;
                if (EditorUtility.IsPersistent(component)) continue;
                var scene = component.gameObject.scene;
                if (!scene.IsValid() || !scene.isLoaded) continue;
                if (EditorSceneManager.IsPreviewScene(scene)) continue;
                if (!string.IsNullOrEmpty(entry.assetPath) &&
                    !string.Equals(scene.path ?? string.Empty, entry.assetPath, StringComparison.OrdinalIgnoreCase)) continue;
                if (!string.IsNullOrEmpty(entry.id))
                {
                    if (!string.Equals(component.uploaderId, entry.id, StringComparison.Ordinal)) continue;
                    result = component;
                    return true;
                }

                if (hierarchyMatch == null &&
                    !string.IsNullOrEmpty(entry.hierarchyPath) &&
                    string.Equals(BuildTransformPath(component.transform), entry.hierarchyPath, StringComparison.Ordinal))
                    hierarchyMatch = component;
            }

            result = hierarchyMatch;
            return result != null;
        }

        private static bool IsInheritedPrefabComponent(AvatarUploadSettings component)
        {
            if (component == null) return false;
            try
            {
                if (PrefabUtility.GetCorrespondingObjectFromSource(component) != null) return true;
                return PrefabUtility.IsPartOfPrefabInstance(component);
            }
            catch (Exception)
            {
                return false;
            }
        }

        private static string GetGlobalObjectIdString(UnityEngine.Object target)
        {
            if (target == null) return string.Empty;
            try
            {
                return GlobalObjectId.GetGlobalObjectIdSlow(target).ToString();
            }
            catch (Exception)
            {
                return string.Empty;
            }
        }

        private static string BuildTransformPath(Transform? transform)
        {
            if (transform == null) return string.Empty;
            var names = new Stack<string>();
            var current = transform;
            while (current != null)
            {
                names.Push(current.name);
                current = current.parent;
            }

            return string.Join("/", names);
        }

        private static bool DedupeEntries(AvatarUploadRegistry registry)
        {
            var changed = false;
            for (var i = registry.entries.Count - 1; i >= 0; i--)
            {
                if (registry.entries[i] != null) continue;
                registry.entries.RemoveAt(i);
                changed = true;
            }

            // Walk from the end so the last registered entry of each id is kept and earlier duplicates are removed.
            var seen = new HashSet<string>(StringComparer.Ordinal);
            for (var i = registry.entries.Count - 1; i >= 0; i--)
            {
                var entry = registry.entries[i];
                if (entry == null || string.IsNullOrEmpty(entry.id)) continue;
                if (seen.Add(entry.id)) continue;
                registry.entries.RemoveAt(i);
                changed = true;
            }

            return changed;
        }

        private static bool StringListEquals(IList<string>? left, IList<string>? right)
        {
            if (ReferenceEquals(left, right)) return true;
            if (left == null || right == null) return false;
            if (left.Count != right.Count) return false;
            for (var i = 0; i < left.Count; i++)
            {
                if (!string.Equals(left[i] ?? string.Empty, right[i] ?? string.Empty, StringComparison.Ordinal)) return false;
            }

            return true;
        }

        private static bool ContainsIgnoreCase(IList<string> list, string value)
        {
            for (var i = 0; i < list.Count; i++)
            {
                if (string.Equals(list[i], value, StringComparison.OrdinalIgnoreCase)) return true;
            }

            return false;
        }

        private sealed class SuppressionScope : IDisposable
        {
            private bool _disposed;

            public void Dispose()
            {
                if (_disposed) return;
                _disposed = true;
                if (_suppressDepth > 0) _suppressDepth--;
            }
        }
    }
}
#endif
