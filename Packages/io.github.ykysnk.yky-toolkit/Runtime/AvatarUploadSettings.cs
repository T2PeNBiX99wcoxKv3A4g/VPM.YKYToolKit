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
            AutoAddSceneDirectionalLights();
            NotifyRegistry();
        }

        private void AutoAddSceneDirectionalLights()
        {
#if UNITY_EDITOR
            if (gameObject == null) return;
            var scene = gameObject.scene;
            if (!scene.IsValid() || !scene.isLoaded) return;
            captureWhitelist ??= new List<GameObject>();

            GameObject[] roots;
            try { roots = scene.GetRootGameObjects(); }
            catch (Exception) { return; }
            foreach (var root in roots)
            {
                if (root == null) continue;
                Light[] lights;
                try { lights = root.GetComponentsInChildren<Light>(true); }
                catch (Exception) { continue; }
                foreach (var light in lights)
                {
                    if (light == null || light.type != LightType.Directional) continue;
                    var lightObject = light.gameObject;
                    if (lightObject == null || captureWhitelist.Contains(lightObject)) continue;
                    captureWhitelist.Add(lightObject);
                }
            }
#endif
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
