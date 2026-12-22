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
                    var loadedChanged = EnsureRegistryCollections(loaded);
                    if (RemoveLegacyPrefabEntries(loaded)) loadedChanged = true;
                    if (loadedChanged)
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
                registry.projectTagFormatVersion = AvatarUploadRegistry.CurrentProjectTagFormatVersion;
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

    }
}
#endif
