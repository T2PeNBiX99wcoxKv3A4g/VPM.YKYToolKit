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
    [InitializeOnLoad]
    internal static class AvatarUploadRegistryStore
    {
        private static AvatarUploadRegistry? _cachedRegistry;
        private static AvatarUploadRegistry? _fallbackRegistry;
        private static bool _fallbackLogged;
        private static int _suppressDepth;
        private static bool _inRegistration;
        private static bool _changeNotificationScheduled;

        /// <summary>Raised on the editor tick after registry tags or cached entry data change.</summary>
        internal static event Action? Changed;

        static AvatarUploadRegistryStore()
        {
            EditorSceneManager.sceneSaved += OnSceneSaved;
            EditorSceneManager.sceneOpened += OnSceneOpened;
            EditorApplication.delayCall += SyncLoadedScenesAfterLoad;
        }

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
                    if (RemoveLegacyPrefabEntries(loaded))
                    {
                        EditorUtility.SetDirty(loaded);
                        AssetDatabase.SaveAssetIfDirty(loaded);
                    }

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

            return TryFindLoadedSceneObject(entry, out var fallback) ? fallback : null;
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

                // A normal component add/edit already registers its scene entry. Refresh is the exhaustive scan:
                // it scans open scenes and opens every other saved scene additively one at a time, then closes it.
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

                    // Preserve the user's pending edit before registration may add per-instance uploader ids or
                    // normalize project tags on scene components.
                    SaveSceneIfDirty(scene, "before scanning");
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

                    var sceneSettingsChanged = false;
                    foreach (var root in roots)
                    {
                        if (root == null) continue;
                        var components = root.GetComponentsInChildren<AvatarUploadSettings>(true);
                        foreach (var component in components)
                        {
                            if (component == null) continue;
                            // Scene instances are the source of truth, even when the component is inherited from
                            // a prefab asset with per-instance overrides.
                            if (RegisterCore(component, registry, out var settingsChanged)) registryChanged = true;
                            if (settingsChanged)
                            {
                                EditorUtility.SetDirty(component);
                                if (component.gameObject.scene.IsValid())
                                    EditorSceneManager.MarkSceneDirty(component.gameObject.scene);
                                sceneSettingsChanged = true;
                            }

                            if (!string.IsNullOrEmpty(component.uploaderId)) sceneIds.Add(component.uploaderId);
                        }
                    }

                    if (sceneTrackable)
                    {
                        if (sceneSettingsChanged) SaveSceneIfDirty(scene, "after registering scene avatars");
                        if (scannedSceneIds.TryGetValue(scenePath, out var knownIds)) knownIds.UnionWith(sceneIds);
                        else scannedSceneIds[scenePath] = sceneIds;
                    }
                }

                // Scan the remaining saved scenes additively so Refresh is exhaustive even for scenes or components
                // that were never registered automatically.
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
                            SaveSceneIfDirty(openedScene, "after registering scene avatars");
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
                            ReleaseMemoryAfterSceneChange();
                        }
                    }
                }

                // Prune stale scene entries that no longer exist in their source asset.
                for (var i = registry.entries.Count - 1; i >= 0; i--)
                {
                    var entry = registry.entries[i];
                    if (entry == null)
                    {
                        registry.entries.RemoveAt(i);
                        registryChanged = true;
                        continue;
                    }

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

                    // The scene could not be opened or scanned; keep the entry while the scene asset still exists
                    // so it is not lost because of a transient load failure.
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
            if (!string.IsNullOrEmpty(entry.assetPath) &&
                !string.Equals(scene.path ?? string.Empty, entry.assetPath, StringComparison.OrdinalIgnoreCase)) return false;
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

        private static bool RemoveLegacyPrefabEntries(AvatarUploadRegistry registry)
        {
            if (registry == null || registry.entries == null) return false;
            var changed = false;
            for (var i = registry.entries.Count - 1; i >= 0; i--)
            {
                var entry = registry.entries[i];
                if (entry != null)
                {
                    var path = entry.assetPath ?? string.Empty;
                    if (!path.EndsWith(".prefab", StringComparison.OrdinalIgnoreCase)) continue;
                }

                registry.entries.RemoveAt(i);
                changed = true;
            }

            return changed;
        }

        private static bool IsSceneIdUsed(AvatarUploadRegistry registry, string id)
        {
            if (registry == null || registry.entries == null || string.IsNullOrEmpty(id)) return false;
            foreach (var entry in registry.entries)
            {
                if (entry == null) continue;
                if (string.Equals(entry.id, id, StringComparison.Ordinal)) return true;
            }

            return false;
        }

        private static void OnSceneSaved(Scene scene)
        {
            EditorApplication.delayCall += () => SyncOpenScene(scene);
        }

        private static void OnSceneOpened(Scene scene, OpenSceneMode mode)
        {
            EditorApplication.delayCall += () => SyncOpenScene(scene);
        }

        private static void SyncLoadedScenesAfterLoad()
        {
            if (EditorApplication.isCompiling || EditorApplication.isUpdating || EditorApplication.isPlayingOrWillChangePlaymode) return;
            for (var i = 0; i < SceneManager.sceneCount; i++)
                SyncOpenScene(SceneManager.GetSceneAt(i));
        }

        private static void SyncOpenScene(Scene scene)
        {
            if (EditorApplication.isCompiling || EditorApplication.isUpdating || EditorApplication.isPlayingOrWillChangePlaymode) return;
            if (_inRegistration || _suppressDepth > 0) return;
            if (!scene.IsValid() || !scene.isLoaded) return;
            if (EditorSceneManager.IsPreviewScene(scene)) return;

            _inRegistration = true;
            try
            {
                var registry = EnsureRegistry();
                var registryChanged = false;
                var componentIds = new HashSet<string>(StringComparer.Ordinal);
                foreach (var root in scene.GetRootGameObjects())
                {
                    if (root == null) continue;
                    var components = root.GetComponentsInChildren<AvatarUploadSettings>(true);
                    foreach (var component in components)
                    {
                        if (component == null) continue;
                        if (RegisterCore(component, registry, out _)) registryChanged = true;
                        if (!string.IsNullOrEmpty(component.uploaderId)) componentIds.Add(component.uploaderId);
                    }
                }

                // Entries exist only while their scene GameObject still has the component.
                var scenePath = scene.path ?? string.Empty;
                if (scenePath.Length > 0)
                {
                    for (var i = registry.entries.Count - 1; i >= 0; i--)
                    {
                        var entry = registry.entries[i];
                        if (entry == null)
                        {
                            registry.entries.RemoveAt(i);
                            registryChanged = true;
                            continue;
                        }

                        if (!string.Equals(entry.assetPath ?? string.Empty, scenePath, StringComparison.OrdinalIgnoreCase))
                            continue;
                        if (!string.IsNullOrEmpty(entry.id) && componentIds.Contains(entry.id)) continue;
                        registry.entries.RemoveAt(i);
                        registryChanged = true;
                    }
                }

                if (registryChanged) SaveRegistryInternal(registry);
            }
            catch (Exception exception)
            {
                Utils.LogWarning(nameof(AvatarUploadRegistryStore),
                    $"Failed to sync avatar entries for saved scene '{scene.path}': {exception.Message}");
            }
            finally
            {
                _inRegistration = false;
            }
        }

        private static void SaveSceneIfDirty(Scene scene, string context)
        {
            if (!scene.IsValid() || !scene.isLoaded) return;
            if (string.IsNullOrEmpty(scene.path) || !scene.isDirty) return;
            try
            {
                if (!EditorSceneManager.SaveScene(scene))
                    Utils.LogWarning(nameof(AvatarUploadRegistryStore),
                        $"Failed to save scene '{scene.path}' {context}.");
            }
            catch (Exception exception)
            {
                Utils.LogWarning(nameof(AvatarUploadRegistryStore),
                    $"Failed to save scene '{scene.path}' {context}: {exception.Message}");
            }
        }

        private static void ReleaseMemoryAfterSceneChange()
        {
            try { EditorUtility.UnloadUnusedAssetsImmediate(); }
            catch (Exception) { }
            try
            {
                GC.Collect();
                GC.WaitForPendingFinalizers();
                GC.Collect();
            }
            catch (Exception) { }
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
