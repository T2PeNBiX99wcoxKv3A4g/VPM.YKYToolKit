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
        public Camera? thumbnailCamera;
        public List<GameObject> captureWhitelist = new();
        public bool fillBackground;
        public Color backgroundColor = Color.black;
        public bool usePostProcessing;

        [Tooltip("Project-local category tags used only to filter the batch uploader. Stored in the project registry.")]
        public List<string> projectTags = new();

        private void Reset()
        {
            if (string.IsNullOrEmpty(avatarName) && gameObject != null) avatarName = gameObject.name;
            AddAutoDetectedCaptureWhitelistObjects();
            NotifyRegistry();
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
            captureWhitelist ??= new List<GameObject>();
            DeduplicateCaptureWhitelist();

            foreach (var candidate in FindAutoDetectedCaptureWhitelistObjects())
            {
                if (candidate == null || captureWhitelist.Contains(candidate)) continue;
                captureWhitelist.Add(candidate);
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
