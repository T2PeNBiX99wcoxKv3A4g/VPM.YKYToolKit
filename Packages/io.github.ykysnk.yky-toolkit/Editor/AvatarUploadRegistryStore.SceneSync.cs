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

    }
}
#endif
