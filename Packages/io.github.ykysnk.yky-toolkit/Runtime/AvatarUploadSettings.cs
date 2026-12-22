using System;
using System.Collections.Generic;
using System.Reflection;
using io.github.ykysnk.utils;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace io.github.ykysnk.ykyToolkit
{
    public enum AvatarUploadVisibility
    {
        Private = 0,
        Public = 1
    }

    [Flags]
    public enum AvatarContentWarning
    {
        None = 0,
        SexuallySuggestive = 1 << 0,
        AdultLanguageAndThemes = 1 << 1,
        GraphicViolence = 1 << 2,
        ExcessiveGore = 1 << 3,
        ExtremeHorror = 1 << 4
    }

    /// <summary>
    ///     Upload metadata stored on an avatar root GameObject. The component keeps the values together with the avatar so
    ///     deleting the PipelineManager blueprint ID does not lose the settings; the batch uploader reads them to create
    ///     or update the VRChat avatar record. Project tags are local categories stored in the project registry, not
    ///     uploaded to VRChat.
    /// </summary>
    [DisallowMultipleComponent]
    [AddComponentMenu("YKY Toolkit/Avatar Upload Settings")]
    public sealed class AvatarUploadSettings : MonoBehaviour, IUtilsEditorOnly
    {
        [HideInInspector] public string uploaderId = "";

        public string avatarName = "";
        public string description = "";
        public AvatarUploadVisibility visibility = AvatarUploadVisibility.Private;
        public bool supportWindows = true;
        public bool supportAndroid;
        public bool supportIOS;
        public string primaryStyleId = "";
        public string secondaryStyleId = "";

        [Tooltip("VRChat content warning tags (content_sex, content_adult, content_violence, content_gore, content_horror).")]
        public AvatarContentWarning contentWarnings = AvatarContentWarning.None;

        [Tooltip("VRChat author tags. Entries are uploaded as author_tag_<lowercase_with_underscores>.")]
        public List<string> vrchatTags = new();

        public Texture2D? thumbnail;

        /// <summary>Legacy capture camera reference. Newer data is stored in <see cref="thumbnailCameraPath" />.</summary>
        [HideInInspector] public Camera? thumbnailCamera;

        /// <summary>
        ///     Capture camera stored as a scene hierarchy path (optionally with a scene path prefix separated by
        ///     <c>::</c>). Paths serialize into prefab assets and variants, while scene cameras themselves cannot.
        /// </summary>
        [Tooltip("Capture camera stored as a scene hierarchy path so prefab variants can keep it.")]
        public string thumbnailCameraPath = "";

        /// <summary>Legacy scene-object references. Newer data is stored in <see cref="captureWhitelistPaths" />.</summary>
        [HideInInspector] public List<GameObject> captureWhitelist = new();

        /// <summary>
        ///     Scene objects kept visible during capture, stored as scene hierarchy paths (optionally with a scene path
        ///     prefix separated by <c>::</c>). Paths serialize into prefab assets and variants, while scene objects
        ///     themselves cannot.
        /// </summary>
        [Tooltip("Scene objects to keep visible during capture, stored as scene hierarchy paths.")]
        public List<string> captureWhitelistPaths = new();
        public bool fillBackground;
        public Color backgroundColor = Color.black;
        public bool usePostProcessing;

        [Tooltip("Project-local category tag hashes used only to filter the batch uploader. Stored in the project registry.")]
        public List<string> projectTags = new();

        private void Reset()
        {
            if (string.IsNullOrEmpty(avatarName) && gameObject != null) avatarName = gameObject.name;
            AddAutoDetectedCaptureWhitelistObjects();
            NotifyRegistry();
        }

        public static string BuildSceneObjectPath(GameObject? target, Scene relativeScene)
        {
            if (target == null) return string.Empty;
            var names = new List<string>();
            for (var current = target.transform; current != null; current = current.parent)
                names.Add(current.name);
            names.Reverse();
            var hierarchyPath = string.Join("/", names);
            if (hierarchyPath.Length == 0) return string.Empty;

            var targetScene = target.scene;
            if (!targetScene.IsValid() || !targetScene.isLoaded) return hierarchyPath;
            var targetScenePath = targetScene.path ?? string.Empty;
            var relativePath = relativeScene.IsValid() && relativeScene.isLoaded
                ? relativeScene.path ?? string.Empty
                : string.Empty;
            if (string.Equals(targetScenePath, relativePath, StringComparison.OrdinalIgnoreCase))
                return hierarchyPath;
            return targetScenePath.Length > 0 ? targetScenePath + "::" + hierarchyPath : hierarchyPath;
        }

        public static string BuildCaptureWhitelistPath(GameObject? target, Scene relativeScene) =>
            BuildSceneObjectPath(target, relativeScene);

        public GameObject? ResolveCaptureWhitelistPath(string? path) => ResolveObjectPath(path);

        public static GameObject? ResolveCaptureWhitelistPath(string? path, Scene primaryScene) =>
            ResolveSceneObjectPath(path, primaryScene);

        public static GameObject? ResolveSceneObjectPath(string? path, Scene primaryScene)
        {
            if (string.IsNullOrWhiteSpace(path)) return null;
            var raw = path!.Trim();
            var scenePath = string.Empty;
            var hierarchyPath = raw;
            var separator = raw.IndexOf("::", StringComparison.Ordinal);
            if (separator >= 0)
            {
                scenePath = raw.Substring(0, separator);
                hierarchyPath = raw.Substring(separator + 2);
            }

            if (string.IsNullOrEmpty(hierarchyPath)) return null;
            if (scenePath.Length > 0)
            {
                var exactScene = SceneManager.GetSceneByPath(scenePath);
                var exact = FindSceneObjectByPath(exactScene, hierarchyPath);
                if (exact != null) return exact;
            }

            if (primaryScene.IsValid() && primaryScene.isLoaded)
            {
                var primary = FindSceneObjectByPath(primaryScene, hierarchyPath);
                if (primary != null) return primary;
            }

            if (scenePath.Length == 0)
            {
                for (var i = 0; i < SceneManager.sceneCount; i++)
                {
                    var scene = SceneManager.GetSceneAt(i);
                    if (!scene.IsValid() || !scene.isLoaded) continue;
                    if (scene == primaryScene) continue;
                    var found = FindSceneObjectByPath(scene, hierarchyPath);
                    if (found != null) return found;
                }
            }

            return null;
        }

        /// <summary>Resolves a path against the loaded scenes, then against this prefab asset's root if needed.</summary>
        private GameObject? ResolveObjectPath(string? path)
        {
            var primaryScene = gameObject != null ? gameObject.scene : default;
            var resolved = ResolveSceneObjectPath(path, primaryScene);
            if (resolved != null || gameObject == null || string.IsNullOrWhiteSpace(path)) return resolved;

            var raw = path!.Trim();
            var hierarchyPath = raw;
            var separator = raw.IndexOf("::", StringComparison.Ordinal);
            if (separator >= 0) hierarchyPath = raw.Substring(separator + 2);
            return FindTransformObjectByPath(transform.root, hierarchyPath);
        }

        public Camera? ResolveThumbnailCamera()
        {
            if (!string.IsNullOrWhiteSpace(thumbnailCameraPath))
            {
                var go = ResolveObjectPath(thumbnailCameraPath);
                return go != null ? go.GetComponent<Camera>() : null;
            }

            return thumbnailCamera;
        }

        private static GameObject? FindTransformObjectByPath(Transform? root, string hierarchyPath)
        {
            if (root == null) return null;
            var parts = hierarchyPath.Split('/');
            if (parts.Length == 0) return null;

            var current = root;
            var start = 0;
            if (string.Equals(root.name, parts[0], StringComparison.Ordinal)) start = 1;
            for (var i = start; i < parts.Length; i++)
            {
                if (string.IsNullOrEmpty(parts[i])) return null;
                current = current.Find(parts[i]);
                if (current == null) return null;
            }

            return current.gameObject;
        }

        /// <summary>Resolves the current whitelist paths and any legacy object references to scene GameObjects.</summary>
        public List<GameObject> ResolveCaptureWhitelistObjects()
        {
            var result = new List<GameObject>();
            var seen = new HashSet<int>();

            void TryAdd(GameObject? target)
            {
                if (target == null) return;
                if (seen.Add(target.GetInstanceID())) result.Add(target);
            }

            if (captureWhitelistPaths != null)
            {
                foreach (var path in captureWhitelistPaths)
                    TryAdd(ResolveObjectPath(path));
            }

            if (captureWhitelist != null)
            {
                foreach (var legacy in captureWhitelist)
                    TryAdd(legacy);
            }

            return result;
        }

        private static GameObject? FindSceneObjectByPath(Scene scene, string hierarchyPath)
        {
            if (!scene.IsValid() || !scene.isLoaded) return null;
            var parts = hierarchyPath.Split('/');
            if (parts.Length == 0 || string.IsNullOrEmpty(parts[0])) return null;

            GameObject[] roots;
            try { roots = scene.GetRootGameObjects(); }
            catch (Exception) { return null; }

            foreach (var root in roots)
            {
                if (root == null || !string.Equals(root.name, parts[0], StringComparison.Ordinal)) continue;
                var current = root.transform;
                for (var i = 1; i < parts.Length; i++)
                {
                    if (string.IsNullOrEmpty(parts[i])) return null;
                    current = current.Find(parts[i]);
                    if (current == null) return null;
                }

                return current.gameObject;
            }

            return null;
        }

        public bool HasDuplicateCaptureWhitelistEntries()
        {
            if (captureWhitelist == null || captureWhitelist.Count <= 1) return false;
            var seen = new HashSet<int>();
            foreach (var item in captureWhitelist)
            {
                if (item == null) continue;
                if (!seen.Add(item.GetInstanceID())) return true;
            }

            return false;
        }

        /// <summary>
        ///     Removes duplicate references from the capture whitelist while keeping the first occurrence of each
        ///     object (and null/missing entries). Returns the number of duplicate entries removed.
        /// </summary>
        public int DeduplicateCaptureWhitelist()
        {
            if (captureWhitelist == null || captureWhitelist.Count <= 1) return 0;

            var seen = new HashSet<int>();
            var unique = new List<GameObject>(captureWhitelist.Count);
            foreach (var item in captureWhitelist)
            {
                if (item == null)
                {
                    unique.Add(item);
                    continue;
                }

                if (seen.Add(item.GetInstanceID())) unique.Add(item);
            }

            var removed = captureWhitelist.Count - unique.Count;
            if (removed <= 0) return 0;
            captureWhitelist.Clear();
            captureWhitelist.AddRange(unique);
            return removed;
        }

        /// <summary>
        ///     Finds scene lighting objects (all Light types and ReflectionProbes) outside this avatar that can be added
        ///     to the capture whitelist.
        /// </summary>
        public List<GameObject> FindAutoDetectedCaptureWhitelistObjects()
        {
            var candidates = new List<GameObject>();
#if UNITY_EDITOR
            if (gameObject == null) return candidates;
            var scene = gameObject.scene;
            if (!scene.IsValid() || !scene.isLoaded) return candidates;

            GameObject[] roots;
            try { roots = scene.GetRootGameObjects(); }
            catch (Exception) { return candidates; }

            var seen = new HashSet<int>();
            void TryAdd(GameObject? candidate)
            {
                if (candidate == null) return;
                if (candidate == gameObject || candidate.transform.IsChildOf(transform)) return;
                if (!seen.Add(candidate.GetInstanceID())) return;
                candidates.Add(candidate);
            }

            foreach (var root in roots)
            {
                if (root == null) continue;

                Light[] lights;
                try { lights = root.GetComponentsInChildren<Light>(true); }
                catch (Exception) { lights = Array.Empty<Light>(); }
                foreach (var light in lights)
                {
                    if (light == null) continue;
                    TryAdd(light.gameObject);
                }

                ReflectionProbe[] probes;
                try { probes = root.GetComponentsInChildren<ReflectionProbe>(true); }
                catch (Exception) { probes = Array.Empty<ReflectionProbe>(); }
                foreach (var probe in probes)
                {
                    if (probe == null) continue;
                    TryAdd(probe.gameObject);
                }
            }
#endif
            return candidates;
        }

        /// <summary>
        ///     Adds scene lighting objects (all Light types and ReflectionProbes) outside this avatar to the capture
        ///     whitelist. Safe to call repeatedly; already whitelisted objects are kept, duplicates are removed and
        ///     duplicates of new additions are skipped. Returns the number of newly added objects.
        /// </summary>
        public int AddAutoDetectedCaptureWhitelistObjects()
        {
            var added = 0;
#if UNITY_EDITOR
            if (gameObject == null) return 0;
            var scene = gameObject.scene;
            if (!scene.IsValid() || !scene.isLoaded) return 0;
            captureWhitelistPaths ??= new List<string>();

            foreach (var candidate in FindAutoDetectedCaptureWhitelistObjects())
            {
                if (candidate == null) continue;
                var path = BuildSceneObjectPath(candidate, scene);
                if (path.Length == 0 || captureWhitelistPaths.Contains(path)) continue;
                captureWhitelistPaths.Add(path);
                added++;
            }
#endif
            return added;
        }

        private void OnEnable() => NotifyRegistry();

        private void OnValidate() => NotifyRegistry();

        private void NotifyRegistry()
        {
#if UNITY_EDITOR
            try
            {
                var type = Type.GetType(
                    "io.github.ykysnk.ykyToolkit.Editor.AvatarUploadRegistryStore, io.github.ykysnk.yky-toolkit.Editor");
                type?.GetMethod("Register", BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic)
                    ?.Invoke(null, new object[] { this });
            }
            catch (Exception)
            {
                // The editor store is optional at runtime or during shutdown.
            }
#endif
        }
    }
}
