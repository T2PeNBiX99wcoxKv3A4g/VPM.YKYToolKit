#if YKYTOOLKIT_VRC_AVATARS
using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Text;
using io.github.ykysnk.utils;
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
            private PropertyInfo? _ndmfPreviewDepthProperty;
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
                if (settings != null && settings.captureWhitelist != null)
                {
                    foreach (var go in settings.captureWhitelist)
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
                    var previewType = FindLoadedType("nadena.dev.ndmf.preview.NDMFPreview");
                    var property = previewType?.GetProperty("DisablePreviewDepth",
                        BindingFlags.Static | BindingFlags.Public);
                    if (property == null || property.PropertyType != typeof(int) || !property.CanRead || !property.CanWrite)
                        return;
                    _originalNdmfPreviewDepth = (int)property.GetValue(null, null);
                    property.SetValue(null, _originalNdmfPreviewDepth + 1, null);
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

            private static Type? FindLoadedType(string fullName)
            {
                foreach (var assembly in AppDomain.CurrentDomain.GetAssemblies())
                {
                    try
                    {
                        var type = assembly.GetType(fullName, false);
                        if (type != null) return type;
                    }
                    catch (Exception)
                    {
                        // Skip assemblies that cannot be inspected.
                    }
                }
                return null;
            }

            private static Dictionary<GameObject, bool> EvaluateReactiveVisibility(GameObject avatarRoot, out bool analyzed)
            {
                analyzed = false;
                var result = new Dictionary<GameObject, bool>();
                try
                {
                    var analyzerType = FindLoadedType("nadena.dev.modular_avatar.core.editor.ReactiveObjectAnalyzer");
                    var computeContextType = FindLoadedType("nadena.dev.ndmf.preview.ComputeContext");
                    if (analyzerType == null || computeContextType == null) return result;

                    var nullContextProperty = computeContextType.GetProperty("NullContext",
                        BindingFlags.Static | BindingFlags.Public);
                    var computeContext = nullContextProperty?.GetValue(null, null);
                    if (computeContext == null) return result;

                    ConstructorInfo? constructor = null;
                    foreach (var candidate in analyzerType.GetConstructors(
                                 BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic))
                    {
                        var parameters = candidate.GetParameters();
                        if (parameters.Length == 1 && parameters[0].ParameterType == computeContextType)
                        {
                            constructor = candidate;
                            break;
                        }
                    }
                    if (constructor == null) return result;

                    var analyzer = constructor.Invoke(new[] { computeContext });
                    MethodInfo? analyzeMethod = null;
                    foreach (var candidate in analyzerType.GetMethods(
                                 BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic))
                    {
                        if (!string.Equals(candidate.Name, "Analyze", StringComparison.Ordinal)) continue;
                        var parameters = candidate.GetParameters();
                        if (parameters.Length == 1 && parameters[0].ParameterType == typeof(GameObject))
                        {
                            analyzeMethod = candidate;
                            break;
                        }
                    }
                    if (analyzeMethod == null) return result;

                    var analysis = analyzeMethod.Invoke(analyzer, new object[] { avatarRoot });
                    if (analysis == null) return result;

                    var initialActionsField = analysis.GetType().GetField("InitialActions",
                        BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
                    var actionsObject = initialActionsField?.GetValue(analysis);
                    if (actionsObject == null) return result;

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
                            var valueProperty = entry.GetType().GetProperty("Value");
                            var value = valueProperty != null ? valueProperty.GetValue(entry, null) : null;
                            if (value != null) actionValues.Add(value);
                        }
                    }

                    foreach (var action in actionValues)
                    {
                        var actionType = action.GetType();
                        if (!actionType.FullName.EndsWith(".DriveActiveState", StringComparison.Ordinal)) continue;
                        var target = actionType.GetProperty("Target",
                            BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)?.GetValue(action, null) as GameObject;
                        var activeProperty = actionType.GetProperty("Active",
                            BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
                        if (target == null || activeProperty == null) continue;
                        var active = (bool)activeProperty.GetValue(action, null);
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
                        var invertedProperty = type.GetProperty("Inverted", BindingFlags.Instance | BindingFlags.Public);
                        if (invertedProperty != null && (bool)invertedProperty.GetValue(component, null)) continue;
                        var objectsProperty = type.GetProperty("Objects", BindingFlags.Instance | BindingFlags.Public);
                        if (objectsProperty?.GetValue(component, null) is not System.Collections.IEnumerable entries) continue;
                        foreach (var entry in entries)
                        {
                            if (entry == null) continue;
                            var entryType = entry.GetType();
                            var reference = entryType.GetField("Object", BindingFlags.Instance | BindingFlags.Public)?.GetValue(entry);
                            var active = entryType.GetField("Active", BindingFlags.Instance | BindingFlags.Public) != null &&
                                         (bool)entryType.GetField("Active", BindingFlags.Instance | BindingFlags.Public)!.GetValue(entry);
                            if (reference == null) continue;
                            var getMethod = reference.GetType().GetMethod("Get", new[] { typeof(Component) });
                            var target = getMethod?.Invoke(reference, new object[] { component }) as GameObject;
                            if (target == null || !target.transform.IsChildOf(avatarRoot.transform)) continue;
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

                if (_restoreNdmfPreview && _ndmfPreviewDepthProperty != null)
                {
                    try { _ndmfPreviewDepthProperty.SetValue(null, _originalNdmfPreviewDepth, null); }
                    catch (Exception) { }
                }
                _restoreNdmfPreview = false;
                _ndmfPreviewDepthProperty = null;
            }
        }

    }
}
#endif
