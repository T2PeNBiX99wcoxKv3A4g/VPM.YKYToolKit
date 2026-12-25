#if YKYTOOLKIT_VRC_AVATARS
using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using io.github.ykysnk.utils;
using io.github.ykysnk.utils.NonUdon;
using io.github.ykysnk.utils.NonUdon.Reflection;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace io.github.ykysnk.ykyToolkit.Editor
{
    internal static partial class AvatarUploadThumbnailUtility
    {
        private sealed class CaptureIsolationScope : IDisposable
        {
            private static bool _warnedReactiveVisibilityFailure;

            private readonly List<(Renderer renderer, bool forceRenderingOff)> _hiddenRenderers = new();
            private readonly HashSet<Renderer> _hiddenRendererSet = new();
            private readonly List<(Behaviour behaviour, bool enabled)> _disabledBehaviours = new();
            private readonly HashSet<Behaviour> _disabledBehaviourSet = new();
            private readonly List<GameObject> _activatedObjects = new();
            private PropertyAccess? _ndmfPreviewDepthProperty;
            private int _originalNdmfPreviewDepth;
            private bool _restoreNdmfPreview;
            private bool _disposed;

            public static CaptureIsolationScope Apply(
                AvatarUploadSettings settings,
                Camera camera,
                Transform? avatarRootOverride,
                bool isolateSceneOutsideAvatar)
            {
                var scope = new CaptureIsolationScope();
                try
                {
                    scope.Initialize(settings, camera, avatarRootOverride, isolateSceneOutsideAvatar);
                    return scope;
                }
                catch (Exception exception)
                {
                    Utils.LogWarning(nameof(AvatarUploadThumbnailUtility),
                        $"Failed to isolate the avatar for thumbnail capture: {exception.Message}");
                    scope.Dispose();
                    return scope;
                }
            }

            private void Initialize(
                AvatarUploadSettings settings,
                Camera camera,
                Transform? avatarRootOverride,
                bool isolateSceneOutsideAvatar)
            {
                DisableNdmfPreview();

                var avatarRoot = avatarRootOverride != null ? avatarRootOverride : ResolveAvatarRoot(settings);
                if (avatarRoot != null) ActivateAvatarHierarchy(avatarRoot);
                var whitelist = new HashSet<Transform>();
                if (settings != null)
                {
                    foreach (var go in settings.ResolveCaptureWhitelistObjects())
                    {
                        if (go == null || EditorUtility.IsPersistent(go)) continue;
                        var scene = go.scene;
                        if (!scene.IsValid() || !scene.isLoaded) continue;
                        whitelist.Add(go.transform);
                    }
                }

                if (isolateSceneOutsideAvatar) IsolateSceneOutsideAvatar(avatarRoot, camera.transform, whitelist);
                if (avatarRoot != null) ApplyAvatarVisibility(avatarRoot, whitelist);
            }

            private void DisableNdmfPreview()
            {
                try
                {
                    var previewType = ReflectionUtils.FindType("nadena.dev.ndmf.preview.NDMFPreview");
                    if (previewType == null) return;
                    var property = Reflect.For(previewType).Property("DisablePreviewDepth");
                    if (!property.Exists || property.MemberType != typeof(int) || !property.CanWrite) return;
                    if (!property.TryGet<int>(out var original)) return;
                    if (!property.Set(original + 1)) return;
                    _originalNdmfPreviewDepth = original;
                    _ndmfPreviewDepthProperty = property;
                    _restoreNdmfPreview = true;
                }
                catch (Exception)
                {
                    _ndmfPreviewDepthProperty = null;
                    _restoreNdmfPreview = false;
                }
            }

            private static void AddAncestors(Transform? transform, HashSet<Transform> result)
            {
                var current = transform;
                while (current != null)
                {
                    result.Add(current);
                    current = current.parent;
                }
            }

            private void IsolateSceneOutsideAvatar(Transform? avatarRoot, Transform cameraTransform, HashSet<Transform> whitelist)
            {
                var fullyKept = new HashSet<Transform>();
                var neededAncestors = new HashSet<Transform>();

                if (avatarRoot != null)
                {
                    fullyKept.Add(avatarRoot);
                    AddAncestors(avatarRoot.parent, neededAncestors);
                }

                foreach (var whitelistTransform in whitelist)
                {
                    if (whitelistTransform == null) continue;
                    fullyKept.Add(whitelistTransform);
                    AddAncestors(whitelistTransform.parent, neededAncestors);
                }

                if (cameraTransform != null)
                {
                    fullyKept.Add(cameraTransform);
                    AddAncestors(cameraTransform.parent, neededAncestors);
                }

                for (var i = 0; i < SceneManager.sceneCount; i++)
                {
                    Scene scene;
                    try { scene = SceneManager.GetSceneAt(i); }
                    catch (Exception) { continue; }
                    if (!scene.IsValid() || !scene.isLoaded) continue;
                    try
                    {
                        if (EditorSceneManager.IsPreviewScene(scene)) continue;
                    }
                    catch (Exception)
                    {
                        continue;
                    }

                    GameObject[] roots;
                    try { roots = scene.GetRootGameObjects(); }
                    catch (Exception) { continue; }
                    foreach (var root in roots)
                    {
                        if (root == null) continue;
                        IsolateSceneNode(root, fullyKept, neededAncestors);
                    }
                }
            }

            private void IsolateSceneNode(GameObject go, HashSet<Transform> fullyKept, HashSet<Transform> neededAncestors)
            {
                var transform = go.transform;
                if (fullyKept.Contains(transform)) return;
                if (!neededAncestors.Contains(transform))
                {
                    HideVisualsInSubtree(go);
                    return;
                }

                // The object itself is only a container for a kept child (avatar, whitelist or camera). Hide its
                // own visuals but keep it active so the child can render.
                HideVisualsOnObject(go);
                foreach (Transform child in transform)
                {
                    if (child != null) IsolateSceneNode(child.gameObject, fullyKept, neededAncestors);
                }
            }

            private void ApplyAvatarVisibility(Transform avatarRoot, HashSet<Transform> whitelist)
            {
                var actions = EvaluateReactiveVisibility(avatarRoot.gameObject, out var analyzed);
                if (!analyzed)
                    actions = EvaluateReactiveTogglesFallback(avatarRoot.gameObject);
                ApplyAvatarNode(avatarRoot, true, avatarRoot, actions, whitelist, true);
            }

            private void ApplyAvatarNode(
                Transform node,
                bool parentEffective,
                Transform avatarRoot,
                Dictionary<GameObject, bool> actions,
                HashSet<Transform> whitelist,
                bool isRoot)
            {
                if (whitelist.Contains(node)) return;

                var activeSelf = node.gameObject.activeSelf;
                var hasAction = actions.TryGetValue(node.gameObject, out var actionActive);
                var effective = parentEffective && (hasAction ? actionActive : activeSelf);

                if (!isRoot && hasAction && actionActive && parentEffective && !node.gameObject.activeInHierarchy)
                    ActivateInactiveChain(node, avatarRoot);

                if (!isRoot && !effective)
                {
                    HideVisualsInSubtree(node.gameObject);
                    return;
                }

                if (!isRoot && SafeCompareTag(node.gameObject, "EditorOnly"))
                {
                    HideVisualsInSubtree(node.gameObject);
                    return;
                }

                foreach (Transform child in node)
                {
                    if (child != null)
                        ApplyAvatarNode(child, effective, avatarRoot, actions, whitelist, false);
                }
            }

            private void ActivateAvatarHierarchy(Transform avatarRoot)
            {
                if (avatarRoot == null || avatarRoot.gameObject.activeInHierarchy) return;
                var chain = new List<GameObject>();
                var current = avatarRoot;
                while (current != null)
                {
                    if (!current.gameObject.activeSelf) chain.Add(current.gameObject);
                    current = current.parent;
                }

                for (var i = chain.Count - 1; i >= 0; i--)
                {
                    try
                    {
                        if (chain[i] == null || chain[i].activeSelf) continue;
                        chain[i].SetActive(true);
                        _activatedObjects.Add(chain[i]);
                    }
                    catch (Exception exception)
                    {
                        Utils.LogWarning(nameof(AvatarUploadThumbnailUtility),
                            $"Could not temporarily activate the avatar for thumbnail capture: {exception.Message}");
                    }
                }
            }

            private void ActivateInactiveChain(Transform node, Transform avatarRoot)
            {
                var chain = new List<GameObject>();
                var current = node;
                while (current != null)
                {
                    if (!current.gameObject.activeSelf) chain.Add(current.gameObject);
                    if (current == avatarRoot) break;
                    current = current.parent;
                }

                for (var i = chain.Count - 1; i >= 0; i--)
                {
                    try
                    {
                        if (chain[i] == null || chain[i].activeSelf) continue;
                        chain[i].SetActive(true);
                        _activatedObjects.Add(chain[i]);
                    }
                    catch (Exception exception)
                    {
                        Utils.LogWarning(nameof(AvatarUploadThumbnailUtility),
                            $"Could not temporarily activate '{chain[i]?.name}' for thumbnail capture: {exception.Message}");
                    }
                }
            }

            private void HideVisualsOnObject(GameObject go)
            {
                if (go == null) return;
                foreach (var renderer in go.GetComponents<Renderer>())
                    HideRenderer(renderer);
                foreach (var behaviour in go.GetComponents<Behaviour>())
                    if (IsVisualBehaviour(behaviour)) HideBehaviour(behaviour);
            }

            private void HideVisualsInSubtree(GameObject root)
            {
                if (root == null) return;
                foreach (var renderer in root.GetComponentsInChildren<Renderer>(true))
                    HideRenderer(renderer);
                foreach (var behaviour in root.GetComponentsInChildren<Behaviour>(true))
                    if (IsVisualBehaviour(behaviour)) HideBehaviour(behaviour);
            }

            private void HideRenderer(Renderer renderer)
            {
                if (renderer == null) return;
                if (!_hiddenRendererSet.Add(renderer)) return;
                _hiddenRenderers.Add((renderer, renderer.forceRenderingOff));
                renderer.forceRenderingOff = true;
            }

            private void HideBehaviour(Behaviour behaviour)
            {
                if (behaviour == null) return;
                if (!_disabledBehaviourSet.Add(behaviour)) return;
                _disabledBehaviours.Add((behaviour, behaviour.enabled));
                if (behaviour.enabled) behaviour.enabled = false;
            }

            private static bool IsVisualBehaviour(Behaviour behaviour)
            {
                return behaviour is Light ||
                       behaviour is Canvas ||
                       behaviour is Projector ||
                       behaviour is ReflectionProbe ||
                       behaviour is Terrain;
            }

            private static bool SafeCompareTag(GameObject go, string tag)
            {
                try { return go.CompareTag(tag); }
                catch (Exception) { return false; }
            }

            private static Dictionary<GameObject, bool> EvaluateReactiveVisibility(GameObject avatarRoot, out bool analyzed)
            {
                analyzed = false;
                var result = new Dictionary<GameObject, bool>();
                try
                {
                    var analyzerType = ReflectionUtils.FindType(
                        "nadena.dev.modular_avatar.core.editor.ReactiveObjectAnalyzer");
                    var computeContextType =
                        ReflectionUtils.FindType("nadena.dev.ndmf.preview.ComputeContext");
                    if (analyzerType == null || computeContextType == null) return result;

                    if (!Reflect.For(computeContextType).Property("NullContext")
                            .TryGet<object>(out var computeContext) || computeContext == null)
                        return result;

                    if (!ReflectionUtils.TryInstantiate(analyzerType, new object?[] { computeContext },
                            out object? analyzer) || analyzer == null)
                        return result;

                    var analyzeAccess = Reflect.For(analyzer).Method("Analyze", avatarRoot);
                    if (!analyzeAccess.Exists) return result;
                    var analysis = analyzeAccess.Invoke();
                    if (analysis == null) return result;

                    if (!Reflect.For(analysis).Field("InitialActions")
                            .TryGet<object>(out var actionsObject) || actionsObject == null)
                        return result;

                    var actionValues = new List<object>();
                    if (actionsObject is System.Collections.IDictionary dictionary)
                    {
                        foreach (System.Collections.DictionaryEntry entry in dictionary)
                            if (entry.Value != null) actionValues.Add(entry.Value);
                    }
                    else if (actionsObject is System.Collections.IEnumerable enumerable)
                    {
                        foreach (var entry in enumerable)
                        {
                            if (entry == null) continue;
                            if (Reflect.For(entry).Property("Value").TryGet<object>(out var value) && value != null)
                                actionValues.Add(value);
                        }
                    }

                    foreach (var action in actionValues)
                    {
                        var actionType = action.GetType();
                        if (actionType.FullName?.EndsWith(".DriveActiveState", StringComparison.Ordinal) != true)
                            continue;
                        var actionAccess = Reflect.For(action);
                        if (!actionAccess.Property("Target").TryGet<object>(out var targetObject) ||
                            targetObject is not GameObject target)
                            continue;
                        if (!actionAccess.Property("Active").TryGet<bool>(out var active)) continue;
                        if (!target.transform.IsChildOf(avatarRoot.transform)) continue;
                        result[target] = active;
                    }

                    analyzed = true;
                }
                catch (Exception exception)
                {
                    if (!_warnedReactiveVisibilityFailure)
                    {
                        _warnedReactiveVisibilityFailure = true;
                        Utils.LogWarning(nameof(AvatarUploadThumbnailUtility),
                            $"Could not evaluate Modular Avatar reactive visibility for thumbnail capture: {exception.Message}");
                    }
                }
                return result;
            }

            private static Dictionary<GameObject, bool> EvaluateReactiveTogglesFallback(GameObject avatarRoot)
            {
                var result = new Dictionary<GameObject, bool>();
                try
                {
                    foreach (var component in avatarRoot.GetComponentsInChildren<MonoBehaviour>(true))
                    {
                        if (component == null || !component.enabled || !component.gameObject.activeInHierarchy) continue;
                        var type = component.GetType();
                        if (!string.Equals(type.FullName, "nadena.dev.modular_avatar.core.ModularAvatarObjectToggle",
                                StringComparison.Ordinal)) continue;
                        var componentAccess = Reflect.For(component);
                        if (componentAccess.Property("Inverted").TryGet<bool>(out var inverted) && inverted) continue;
                        if (!componentAccess.Property("Objects").TryGet<object>(out var objectsObject) ||
                            objectsObject is not System.Collections.IEnumerable entries) continue;
                        foreach (var entry in entries)
                        {
                            if (entry == null) continue;
                            var entryAccess = Reflect.For(entry);
                            if (!entryAccess.Field("Object").TryGet<object>(out var reference) || reference == null)
                                continue;
                            var active = entryAccess.Field("Active").TryGet<bool>(out var activeValue) && activeValue;
                            if (!Reflect.For(reference).Method("Get", component)
                                    .TryInvoke<GameObject>(out var target) || target == null)
                                continue;
                            if (!target.transform.IsChildOf(avatarRoot.transform)) continue;
                            result[target] = active;
                        }
                    }
                }
                catch (Exception)
                {
                    // Fallback is best-effort when Modular Avatar is not installed or its API changed.
                }
                return result;
            }

            public void Dispose()
            {
                if (_disposed) return;
                _disposed = true;

                for (var i = _disabledBehaviours.Count - 1; i >= 0; i--)
                {
                    var (behaviour, enabled) = _disabledBehaviours[i];
                    try
                    {
                        if (behaviour != null && behaviour.enabled != enabled) behaviour.enabled = enabled;
                    }
                    catch (Exception exception)
                    {
                        Utils.LogWarning(nameof(AvatarUploadThumbnailUtility),
                            $"Could not restore a hidden component after capture: {exception.Message}");
                    }
                }

                for (var i = _hiddenRenderers.Count - 1; i >= 0; i--)
                {
                    var (renderer, forceRenderingOff) = _hiddenRenderers[i];
                    try
                    {
                        if (renderer != null && renderer.forceRenderingOff != forceRenderingOff)
                            renderer.forceRenderingOff = forceRenderingOff;
                    }
                    catch (Exception exception)
                    {
                        Utils.LogWarning(nameof(AvatarUploadThumbnailUtility),
                            $"Could not restore a hidden renderer after capture: {exception.Message}");
                    }
                }

                for (var i = _activatedObjects.Count - 1; i >= 0; i--)
                {
                    var go = _activatedObjects[i];
                    try
                    {
                        if (go != null && go.activeSelf) go.SetActive(false);
                    }
                    catch (Exception exception)
                    {
                        Utils.LogWarning(nameof(AvatarUploadThumbnailUtility),
                            $"Could not restore a temporarily activated object after capture: {exception.Message}");
                    }
                }

                if (_restoreNdmfPreview && _ndmfPreviewDepthProperty is { } property)
                {
                    try { property.Set(_originalNdmfPreviewDepth); }
                    catch (Exception) { }
                }
                _restoreNdmfPreview = false;
                _ndmfPreviewDepthProperty = null;
            }
        }

    }
}
#endif
