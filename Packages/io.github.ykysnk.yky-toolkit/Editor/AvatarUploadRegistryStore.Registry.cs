#if YKYTOOLKIT_VRC_AVATARS
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading;
using Cysharp.Threading.Tasks;
using io.github.ykysnk.utils;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using Progress = UnityEditor.Progress;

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

        private static bool _refreshInProgress;

        /// <summary>True while a rescan of the registered scenes is running.</summary>
        internal static bool IsRefreshing => _refreshInProgress;

        internal static void RefreshFromProject()
        {
            RefreshFromProjectAsync().Forget();
        }

        /// <summary>
        ///     Refreshes registered scenes only: rescans scenes already present in the registry, registers avatars in
        ///     those scenes (including new components), and removes entries whose scene or avatar no longer exists.
        ///     Scenes that were never registered are never enumerated or opened.
        /// </summary>
        internal static async UniTask RefreshFromProjectAsync(CancellationToken cancellationToken = default)
        {
            if (_refreshInProgress) return;
            if (EditorApplication.isCompiling || EditorApplication.isUpdating || EditorApplication.isPlayingOrWillChangePlaymode) return;
            if (_inRegistration) return;

            _refreshInProgress = true;
            _inRegistration = true;
            using var cancelSource = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            var token = cancelSource.Token;
            var progressId = -1;
            var cancelled = false;
            var failed = false;
            try
            {
                var registry = EnsureRegistry();
                var registryChanged = EnsureRegistryCollections(registry);
                if (RemoveLegacyPrefabEntries(registry)) registryChanged = true;
                if (DedupeEntries(registry)) registryChanged = true;

                // Only look at scene paths already present in the registry. Never enumerate or open unseen scenes.
                var registeredScenePaths = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                foreach (var entry in registry.entries)
                {
                    if (entry == null) continue;
                    var sceneAssetPath = entry.assetPath ?? string.Empty;
                    if (sceneAssetPath.Length == 0) continue;
                    if (!sceneAssetPath.EndsWith(".unity", StringComparison.OrdinalIgnoreCase)) continue;
                    registeredScenePaths.Add(sceneAssetPath);
                }

                var sceneTargets = registeredScenePaths.OrderBy(path => path, StringComparer.OrdinalIgnoreCase).ToArray();
                var totalScenes = sceneTargets.Length;
                var processedScenes = 0;
                var closedScenesScanned = 0;
                var scannedSceneIds = new Dictionary<string, HashSet<string>>(StringComparer.OrdinalIgnoreCase);

                progressId = Progress.Start("Avatar Upload Registry", "Validating registered scenes...", Progress.Options.Managed);
                if (progressId >= 0)
                {
                    Progress.RegisterCancelCallback(progressId, () =>
                    {
                        if (EditorApplication.isCompiling || EditorApplication.isUpdating) return false;
                        cancelSource.Cancel();
                        return true;
                    });
                }

                void ReportProgress(string message)
                {
                    if (progressId < 0) return;
                    var progress = totalScenes <= 0 ? 1f : Mathf.Clamp01((float)processedScenes / totalScenes);
                    Progress.Report(progressId, progress, message);
                }

                try
                {
                    foreach (var path in sceneTargets)
                    {
                        token.ThrowIfCancellationRequested();
                        ReportProgress($"Validating registered scene: {path} ({processedScenes + 1}/{totalScenes})");
                        await UniTask.Yield(PlayerLoopTiming.Update, token);

                        SceneAsset? sceneAsset = null;
                        try
                        {
                            sceneAsset = AssetDatabase.LoadAssetAtPath<SceneAsset>(path);
                        }
                        catch (Exception exception)
                        {
                            Utils.LogWarning(nameof(AvatarUploadRegistryStore),
                                $"Could not check registered scene '{path}': {exception.Message}");
                        }

                        if (sceneAsset == null)
                        {
                            // The scene was moved, renamed or deleted. Remove its stale entries; scanning a renamed
                            // scene would require opening unseen scenes, which this pass deliberately does not do.
                            scannedSceneIds[path] = new HashSet<string>(StringComparer.Ordinal);
                            processedScenes++;
                            await UniTask.Yield(PlayerLoopTiming.Update, token);
                            continue;
                        }

                        Scene loadedScene = default;
                        for (var i = 0; i < SceneManager.sceneCount; i++)
                        {
                            var candidate = SceneManager.GetSceneAt(i);
                            if (!candidate.IsValid() || !candidate.isLoaded) continue;
                            if (EditorSceneManager.IsPreviewScene(candidate)) continue;
                            if (!string.Equals(candidate.path ?? string.Empty, path, StringComparison.OrdinalIgnoreCase)) continue;
                            loadedScene = candidate;
                            break;
                        }

                        if (loadedScene.IsValid() && loadedScene.isLoaded)
                        {
                            var scan = await ScanExistingUploaderIdsAsync(loadedScene, registry, token);
                            if (scan.RegistryChanged) registryChanged = true;
                            if (scan.Success) scannedSceneIds[path] = scan.SceneIds;
                            if (scan.SceneSettingsChanged) EditorSceneManager.MarkSceneDirty(loadedScene);
                            processedScenes++;
                            await UniTask.Yield(PlayerLoopTiming.Update, token);
                            continue;
                        }

                        Scene openedScene = default;
                        var openedHere = false;
                        try
                        {
                            token.ThrowIfCancellationRequested();
                            openedScene = EditorSceneManager.OpenScene(path, OpenSceneMode.Additive);
                            if (!openedScene.IsValid() || !openedScene.isLoaded)
                            {
                                processedScenes++;
                                continue;
                            }
                            openedHere = true;
                            await UniTask.Yield(PlayerLoopTiming.Update, token);

                            var scan = await ScanExistingUploaderIdsAsync(openedScene, registry, token);
                            if (scan.RegistryChanged) registryChanged = true;
                            if (scan.Success)
                            {
                                scannedSceneIds[path] = scan.SceneIds;
                                closedScenesScanned++;
                                if (scan.SceneSettingsChanged)
                                {
                                    EditorSceneManager.MarkSceneDirty(openedScene);
                                    SaveSceneIfDirty(openedScene, "after registering scene avatars");
                                }
                            }
                        }
                        catch (Exception exception)
                        {
                            if (exception is OperationCanceledException) throw;
                            Utils.LogWarning(nameof(AvatarUploadRegistryStore),
                                $"Could not validate registered scene '{path}': {exception.Message}");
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
                                        $"Could not close scene '{path}' after validating it: {exception.Message}");
                                }
                                await UnloadClosedSceneAssetsAsync();
                            }
                        }
                        processedScenes++;
                        await UniTask.Yield(PlayerLoopTiming.Update, token);
                    }
                }
                catch (OperationCanceledException)
                {
                    cancelled = true;
                }

                if (closedScenesScanned > 0)
                    await Util.RunOnBackgroundThread(() =>
                    {
                        GC.Collect();
                        GC.WaitForPendingFinalizers();
                        GC.Collect();
                        return 0;
                    }, CancellationToken.None);

                if (!cancelled)
                {
                    // Remove entries whose scene no longer exists or whose avatar id is gone from a validated scene.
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

                        // Not scanned (cancelled or couldn't open). Only remove it if the scene asset is gone.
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
            }
            catch (Exception exception)
            {
                if (exception is OperationCanceledException)
                {
                    cancelled = true;
                }
                else
                {
                    failed = true;
                    Utils.LogError(nameof(AvatarUploadRegistryStore),
                        $"Failed to refresh the avatar upload registry: {exception}");
                }
            }
            finally
            {
                if (progressId >= 0)
                {
                    Progress.UnregisterCancelCallback(progressId);
                    Progress.Finish(progressId, failed
                        ? Progress.Status.Failed
                        : cancelled
                            ? Progress.Status.Canceled
                            : Progress.Status.Succeeded);
                }

                _inRegistration = false;
                _refreshInProgress = false;
            }
        }

        private static async UniTask<(bool Success, bool RegistryChanged, bool SceneSettingsChanged, HashSet<string> SceneIds)>
            ScanExistingUploaderIdsAsync(Scene scene, AvatarUploadRegistry registry, CancellationToken cancellationToken)
        {
            var registryChanged = false;
            var sceneSettingsChanged = false;
            var sceneIds = new HashSet<string>(StringComparer.Ordinal);
            GameObject[] roots;
            try
            {
                roots = scene.GetRootGameObjects();
            }
            catch (Exception exception)
            {
                Utils.LogWarning(nameof(AvatarUploadRegistryStore),
                    $"Could not inspect registered scene '{scene.path}': {exception.Message}");
                return (false, registryChanged, sceneSettingsChanged, sceneIds);
            }

            var componentCounter = 0;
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
                    componentCounter++;
                    if ((componentCounter & 63) == 0)
                        await UniTask.Yield(PlayerLoopTiming.Update, cancellationToken);
                }
                await UniTask.Yield(PlayerLoopTiming.Update, cancellationToken);
            }
            return (true, registryChanged, sceneSettingsChanged, sceneIds);
        }

        private static async UniTask UnloadClosedSceneAssetsAsync()
        {
            await UniTask.Yield(PlayerLoopTiming.Update, CancellationToken.None);
            var op = Resources.UnloadUnusedAssets();
            while (op != null && !op.isDone)
                await UniTask.Yield(PlayerLoopTiming.Update, CancellationToken.None);
            await UniTask.Yield(PlayerLoopTiming.Update, CancellationToken.None);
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
