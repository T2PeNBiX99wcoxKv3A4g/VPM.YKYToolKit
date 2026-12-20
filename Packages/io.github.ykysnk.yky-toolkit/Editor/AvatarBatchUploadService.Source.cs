#if YKYTOOLKIT_VRC_AVATARS
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;
using io.github.ykysnk.utils;
using io.github.ykysnk.utils.Editor;
using UnityEditor;
using UnityEditor.Build;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using VRC.Core;
using VRC.SDK3.Avatars.Components;
using VRC.SDK3A.Editor;
using VRC.SDKBase;
using VRC.SDKBase.Editor;
using VRC.SDKBase.Editor.Api;

namespace io.github.ykysnk.ykyToolkit.Editor
{
    internal static partial class AvatarBatchUploadService
    {
        #region Source loading and cleanup

        private sealed class UploadScope : IDisposable
        {
            private readonly AvatarUploadRegistryEntry _entry;
            private readonly List<(GameObject go, bool active)> _previousActiveStates = new();
            private Scene _previousActiveScene;
            private Scene _openedScene;
            private bool _openedSceneByUs;
            private Scene _targetScene;
            private bool _targetSceneNeedsSave;
            private bool _disposed;
            private string _persistedSourceBlueprintId = "";

            public AvatarUploadSettings Settings { get; private set; } = null!;
            public AvatarUploadSettings SourceSettings { get; private set; } = null!;
            public GameObject AvatarObject { get; private set; } = null!;
            public PipelineManager AvatarPipelineManager { get; private set; } = null!;

            private UploadScope(AvatarUploadRegistryEntry entry)
            {
                _entry = entry;
            }

            public static UploadScope Create(AvatarUploadRegistryEntry entry)
            {
                var scope = new UploadScope(entry);
                try
                {
                    scope.Initialize();
                    return scope;
                }
                catch
                {
                    try { scope.Dispose(); }
                    catch (Exception) { }
                    throw;
                }
            }

            private void Initialize()
            {
                if (_entry == null) throw new InvalidOperationException("Avatar registry entry is missing.");
                InitializeScene();
            }

            private void InitializeScene()
            {
                // Never lose unsaved scene edits when the upload target is loaded, activated or modified.
                SaveDirtyLoadedScenesBeforeModification();

                var scenePath = _entry.assetPath ?? "";
                _previousActiveScene = SceneManager.GetActiveScene();

                var sourceSettings = ResolveSourceSettings(_entry);
                if (sourceSettings == null)
                {
                    if (string.IsNullOrWhiteSpace(scenePath))
                        throw new InvalidOperationException("Avatar registry entry has no scene path.");

                    var loadedScene = FindLoadedScene(scenePath);
                    if (!loadedScene.IsValid())
                    {
                        if (!SceneAssetExists(scenePath))
                            throw new InvalidOperationException($"Avatar scene was not found at '{scenePath}'.");

                        _openedScene = EditorSceneManager.OpenScene(scenePath, OpenSceneMode.Additive);
                        if (!_openedScene.IsValid())
                            throw new InvalidOperationException($"Failed to open avatar scene '{scenePath}'.");
                        _openedSceneByUs = true;
                    }

                    sourceSettings = ResolveSourceSettings(_entry);
                    if (sourceSettings == null && !string.IsNullOrEmpty(_entry.globalObjectId) &&
                        GlobalObjectId.TryParse(_entry.globalObjectId, out var globalObjectId))
                    {
                        try
                        {
                            sourceSettings = GlobalObjectId.GlobalObjectIdentifierToObjectSlow(globalObjectId) as AvatarUploadSettings;
                        }
                        catch (Exception)
                        {
                            sourceSettings = null;
                        }
                    }

                    if (sourceSettings == null)
                    {
                        var scene = _openedSceneByUs ? _openedScene : FindLoadedScene(scenePath);
                        if (scene.IsValid() && scene.isLoaded)
                        {
                            foreach (var rootObject in scene.GetRootGameObjects())
                            {
                                sourceSettings = FindSettingsComponent(rootObject, _entry.id);
                                if (sourceSettings != null) break;
                            }
                        }
                    }

                    if (sourceSettings == null)
                        throw new InvalidOperationException($"Avatar upload settings were not found in scene '{scenePath}'.");
                }

                SourceSettings = sourceSettings;
                Settings = sourceSettings;

                // Scene objects are built in place (AvatarUploadSettings implements IEditorOnly and is stripped by
                // the SDK build). Never destroy components on the user's scene object.
                var descriptor = sourceSettings.GetComponentInParent<VRCAvatarDescriptor>(true);
                var avatarRoot = descriptor != null ? descriptor.gameObject : sourceSettings.gameObject;
                AvatarObject = avatarRoot;
                ActivateHierarchyForUpload();

                var pm = avatarRoot.GetComponent<PipelineManager>();
                if (pm == null) pm = sourceSettings.GetComponent<PipelineManager>();
                if (pm == null)
                {
                    pm = avatarRoot.AddComponent<PipelineManager>();
                    EditorUtility.SetDirty(pm);
                    PrefabUtility.RecordPrefabInstancePropertyModifications(pm);
                    _targetScene = avatarRoot.scene;
                    MarkTargetSceneNeedsSave();
                }

                AvatarPipelineManager = pm;
                _targetScene = avatarRoot.scene.IsValid() ? avatarRoot.scene : pm.gameObject.scene;
                _persistedSourceBlueprintId = pm.blueprintId ?? "";
            }

            private void ActivateHierarchyForUpload()
            {
                if (AvatarObject == null) return;
                var chain = new List<Transform>();
                for (var t = AvatarObject.transform; t != null; t = t.parent) chain.Add(t);
                var changedActiveState = false;
                for (var i = chain.Count - 1; i >= 0; i--)
                {
                    var go = chain[i].gameObject;
                    var wasActive = go.activeSelf;
                    _previousActiveStates.Add((go, wasActive));
                    if (!wasActive)
                    {
                        go.SetActive(true);
                        changedActiveState = true;
                    }
                }

                // SetActive marks the scene dirty; save it again after the original active states are restored in
                // Dispose so the temporary activation is never left as a pending unsaved change.
                if (changedActiveState)
                {
                    _targetScene = AvatarObject.scene;
                    MarkTargetSceneNeedsSave();
                }
            }

            public void MarkTargetSceneNeedsSave()
            {
                _targetSceneNeedsSave = true;
                try
                {
                    var scene = AvatarPipelineManager != null
                        ? AvatarPipelineManager.gameObject.scene
                        : _targetScene;
                    if (scene.IsValid()) EditorSceneManager.MarkSceneDirty(scene);
                }
                catch (Exception) { }
            }

            /// <summary>
            ///     Scene avatars are built in place. AvatarUploadSettings implements IEditorOnly and is stripped by the
            ///     VRChat SDK build, so nothing is removed from the user's scene object here.
            /// </summary>
            public void RemoveUploadSettingsFromBuildTarget()
            {
            }

            public void PersistBlueprintId(string blueprintId)
            {
                if (string.IsNullOrEmpty(blueprintId)) return;

                if (AvatarPipelineManager == null)
                    throw new InvalidOperationException("PipelineManager is not available for the scene avatar.");

                var changed = AvatarPipelineManager.blueprintId != blueprintId ||
                              _persistedSourceBlueprintId != blueprintId;
                if (!changed)
                {
                    _persistedSourceBlueprintId = blueprintId;
                    return;
                }

                AvatarPipelineManager.blueprintId = blueprintId;
                EditorUtility.SetDirty(AvatarPipelineManager);
                PrefabUtility.RecordPrefabInstancePropertyModifications(AvatarPipelineManager);
                MarkTargetSceneNeedsSave();

                // The scene is saved in Dispose after temporary active states are restored, so a temporary
                // active-state change can never be written instead of the user's real hierarchy state.
                _persistedSourceBlueprintId = blueprintId;
            }

            public void RefreshSourceRegistry()
            {
                try
                {
                    var fresh = ResolveSourceSettings(_entry);
                    if (fresh == null && SourceSettings != null) fresh = SourceSettings;
                    if (fresh != null) AvatarUploadRegistryStore.Register(fresh);
                }
                catch (Exception ex)
                {
                    Utils.LogWarning(LogPrefix, "Failed to update the avatar registry after upload: " + ex.Message);
                }
            }

            private void SaveTargetSceneIfNeeded()
            {
                if (!_targetSceneNeedsSave) return;

                var scene = _targetScene;
                if (AvatarPipelineManager != null)
                {
                    var pmScene = AvatarPipelineManager.gameObject.scene;
                    if (pmScene.IsValid()) scene = pmScene;
                }
                if (!scene.IsValid() || !scene.isLoaded) return;
                if (string.IsNullOrEmpty(scene.path))
                {
                    Utils.LogWarning(LogPrefix,
                        "Avatar scene has no asset path; the updated blueprint ID could not be saved.");
                    return;
                }

                try
                {
                    EditorSceneManager.MarkSceneDirty(scene);
                    if (!EditorSceneManager.SaveScene(scene))
                        Utils.LogWarning(LogPrefix,
                            $"Failed to save scene '{scene.path}' after modifying the avatar upload target.");
                    else
                        _targetSceneNeedsSave = false;
                }
                catch (Exception ex)
                {
                    Utils.LogWarning(LogPrefix,
                        $"Failed to save scene '{scene.path}' after modifying the avatar upload target: {ex.Message}");
                }
            }

            public void Dispose()
            {
                if (_disposed) return;
                _disposed = true;

                var closedOpenedScene = false;
                using (AvatarUploadRegistryStore.SuppressRegistration())
                {
                    // Restore temporary active states first so the final scene write contains the user's real state.
                    for (var i = _previousActiveStates.Count - 1; i >= 0; i--)
                    {
                        var (go, active) = _previousActiveStates[i];
                        try
                        {
                            if (go != null && go.activeSelf != active) go.SetActive(active);
                        }
                        catch (Exception) { }
                    }
                    _previousActiveStates.Clear();

                    SaveTargetSceneIfNeeded();

                    if (_openedSceneByUs && _openedScene.IsValid() && _openedScene.isLoaded)
                    {
                        try
                        {
                            if (SceneManager.GetActiveScene() == _openedScene &&
                                _previousActiveScene.IsValid() && _previousActiveScene.isLoaded &&
                                _previousActiveScene != _openedScene)
                            {
                                SceneManager.SetActiveScene(_previousActiveScene);
                            }
                            if (SceneManager.sceneCount > 1)
                            {
                                EditorSceneManager.CloseScene(_openedScene, true);
                                closedOpenedScene = true;
                            }
                        }
                        catch (Exception ex)
                        {
                            Utils.LogWarning(LogPrefix, "Failed to close the temporarily opened avatar scene: " + ex.Message);
                        }
                    }
                }

                if (closedOpenedScene) ReleaseMemoryAfterSceneChange();
            }

            private static AvatarUploadSettings? ResolveSourceSettings(AvatarUploadRegistryEntry entry)
            {
                try
                {
                    return AvatarUploadRegistryStore.ResolveEntry(entry);
                }
                catch (Exception ex)
                {
                    Utils.LogWarning(LogPrefix, "Failed to resolve avatar registry entry: " + ex.Message);
                    return null;
                }
            }

            private static AvatarUploadSettings? FindSettingsComponent(GameObject root, string uploaderId)
            {
                if (root == null) return null;
                var all = root.GetComponentsInChildren<AvatarUploadSettings>(true);
                if (all == null || all.Length == 0) return null;
                if (!string.IsNullOrEmpty(uploaderId))
                {
                    foreach (var settings in all)
                    {
                        if (settings != null && settings.uploaderId == uploaderId) return settings;
                    }
                }
                return all[0];
            }

            private static Scene FindLoadedScene(string scenePath)
            {
                var normalized = NormalizePath(scenePath);
                for (var i = 0; i < SceneManager.sceneCount; i++)
                {
                    var scene = SceneManager.GetSceneAt(i);
                    if (!scene.IsValid() || !scene.isLoaded) continue;
                    if (string.Equals(NormalizePath(scene.path), normalized, StringComparison.OrdinalIgnoreCase))
                        return scene;
                }
                return default;
            }

            private static bool SceneAssetExists(string scenePath)
            {
                if (string.IsNullOrEmpty(scenePath)) return false;
                try
                {
                    if (AssetDatabase.LoadAssetAtPath<SceneAsset>(scenePath) != null) return true;
                }
                catch (Exception) { }

                if (File.Exists(scenePath)) return true;
                try
                {
                    var projectRoot = Path.GetDirectoryName(Application.dataPath);
                    return !string.IsNullOrEmpty(projectRoot) && File.Exists(Path.Combine(projectRoot!, scenePath));
                }
                catch (Exception)
                {
                    return false;
                }
            }

            private static string NormalizePath(string? path)
            {
                return (path ?? string.Empty).Replace('\\', '/');
            }
        }

        private sealed class SetBlueprintIdEveryFrame : IDisposable
        {
            private readonly PipelineManager? _pipelineManager;
            private readonly string _blueprintId;
            private readonly Action? _onModified;

            public SetBlueprintIdEveryFrame(PipelineManager pipelineManager, string blueprintId, Action? onModified = null)
            {
                _pipelineManager = pipelineManager;
                _blueprintId = blueprintId ?? "";
                _onModified = onModified;
                EditorApplication.update += OnUpdate;
            }

            private void OnUpdate()
            {
                if (_pipelineManager == null) return;
                if (_pipelineManager.blueprintId == _blueprintId) return;
                _pipelineManager.blueprintId = _blueprintId;
                EditorUtility.SetDirty(_pipelineManager);
                PrefabUtility.RecordPrefabInstancePropertyModifications(_pipelineManager);
                try
                {
                    var scene = _pipelineManager.gameObject.scene;
                    if (scene.IsValid()) EditorSceneManager.MarkSceneDirty(scene);
                }
                catch (Exception) { }
                _onModified?.Invoke();
            }

            public void Dispose()
            {
                EditorApplication.update -= OnUpdate;
            }
        }

        #endregion
    }
}
#endif
