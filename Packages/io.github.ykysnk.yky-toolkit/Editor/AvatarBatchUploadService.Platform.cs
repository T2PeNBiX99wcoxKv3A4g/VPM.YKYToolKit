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
        #region Platform support and helpers

        private static int PlatformBit(AvatarUploadPlatform platform) => 1 << (int)platform;

        private static bool IsPlatformEnabledInState(int entryIndex, AvatarUploadPlatform platform)
        {
            if (_state?.entryPlatformMasks == null) return true;
            if (entryIndex < 0 || entryIndex >= _state.entryPlatformMasks.Count) return true;
            return (_state.entryPlatformMasks[entryIndex] & PlatformBit(platform)) != 0;
        }

        private static int CountSupportedJobs(List<int>? entryPlatformMasks)
        {
            if (entryPlatformMasks == null) return 0;
            var count = 0;
            foreach (var mask in entryPlatformMasks)
            {
                var value = mask;
                while (value != 0)
                {
                    value &= value - 1;
                    count++;
                }
            }
            return count;
        }

        private static int CountSupportedJobs(PendingState? state)
        {
            if (state?.entryIds == null || state.platforms == null) return 0;
            if (state.entryPlatformMasks == null || state.entryPlatformMasks.Count != state.entryIds.Count)
                return state.entryIds.Count * state.platforms.Count;
            var selectedMask = 0;
            foreach (var raw in state.platforms) selectedMask |= 1 << raw;
            var count = 0;
            foreach (var rawMask in state.entryPlatformMasks)
            {
                var value = rawMask & selectedMask;
                while (value != 0)
                {
                    value &= value - 1;
                    count++;
                }
            }
            return count;
        }

        private static bool SupportsPlatform(AvatarUploadSettings? settings, AvatarUploadPlatform platform)
        {
            return AvatarUploadPlatformSupport.FromSettings(settings).Supports(platform);
        }

        private static AvatarUploadPlatformSupport GetPlatformSupport(string entryId)
        {
            if (PlatformSupportCache.TryGetValue(entryId, out var cached)) return cached;

            var support = AvatarUploadPlatformSupport.All;
            try
            {
                var registry = AvatarUploadRegistryStore.EnsureRegistry();
                var entry = registry?.entries?.FirstOrDefault(e => e != null && e.id == entryId);
                if (entry != null)
                {
                    var settings = ResolveSettingsForPlatformSupportCheck(entry);
                    if (settings != null) support = AvatarUploadPlatformSupport.FromSettings(settings);
                }
            }
            catch (Exception ex)
            {
                Utils.LogWarning(LogPrefix, "Failed to read avatar platform support: " + ex.Message);
            }

            PlatformSupportCache[entryId] = support;
            return support;
        }

        private static AvatarUploadSettings? ResolveSettingsForPlatformSupportCheck(AvatarUploadRegistryEntry entry)
        {
            var settings = AvatarUploadRegistryStore.ResolveEntry(entry);
            if (settings != null) return settings;

            var scenePath = (entry.assetPath ?? string.Empty).Replace('\\', '/');
            if (string.IsNullOrWhiteSpace(scenePath)) return null;

            var scene = FindLoadedSceneByPath(scenePath);
            if (scene.IsValid() && scene.isLoaded)
            {
                settings = AvatarUploadRegistryStore.ResolveEntry(entry);
                return settings ?? FindSettingsInScene(scene, entry.id);
            }

            if (!SceneAssetExists(scenePath)) return null;

            var previousActiveScene = SceneManager.GetActiveScene();
            Scene openedScene;
            try
            {
                openedScene = EditorSceneManager.OpenScene(scenePath, OpenSceneMode.Additive);
            }
            catch (Exception)
            {
                return null;
            }
            if (!openedScene.IsValid() || !openedScene.isLoaded) return null;

            try
            {
                settings = AvatarUploadRegistryStore.ResolveEntry(entry);
                if (settings == null) settings = FindSettingsInScene(openedScene, entry.id);
                return settings;
            }
            finally
            {
                try
                {
                    if (previousActiveScene.IsValid() && previousActiveScene.isLoaded &&
                        SceneManager.GetActiveScene() == openedScene)
                        SceneManager.SetActiveScene(previousActiveScene);
                }
                catch (Exception) { }
                try
                {
                    if (SceneManager.sceneCount > 1 && openedScene.isLoaded)
                        EditorSceneManager.CloseScene(openedScene, true);
                }
                catch (Exception) { }
                ReleaseMemoryAfterSceneChange();
            }
        }

        private static Scene FindLoadedSceneByPath(string scenePath)
        {
            var normalized = (scenePath ?? string.Empty).Replace('\\', '/');
            for (var i = 0; i < SceneManager.sceneCount; i++)
            {
                var scene = SceneManager.GetSceneAt(i);
                if (!scene.IsValid() || !scene.isLoaded) continue;
                if (string.Equals((scene.path ?? string.Empty).Replace('\\', '/'), normalized,
                        StringComparison.OrdinalIgnoreCase))
                    return scene;
            }
            return default;
        }

        private static AvatarUploadSettings? FindSettingsInScene(Scene scene, string uploaderId)
        {
            if (!scene.IsValid() || !scene.isLoaded) return null;
            foreach (var root in scene.GetRootGameObjects())
            {
                if (root == null) continue;
                var all = root.GetComponentsInChildren<AvatarUploadSettings>(true);
                if (all == null || all.Length == 0) continue;
                if (!string.IsNullOrEmpty(uploaderId))
                {
                    foreach (var settings in all)
                        if (settings != null && settings.uploaderId == uploaderId) return settings;
                }
                return all[0];
            }
            return null;
        }

        private static bool SceneAssetExists(string scenePath)
        {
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

        private static string PlatformNotSupportedMessage(string platformName)
        {
            return $"Skipped: {platformName} is not enabled in Avatar Upload Settings.";
        }



        /// <summary>
        ///     Clears the cached platform string inside VRC.Tools (VRCCore-Editor). VRC.Tools.Platform computes the
        ///     platform string once from EditorUserBuildSettings.activeBuildTarget and keeps it in a private static field,
        ///     so after a build target switch without a domain reload the VRChat API would otherwise keep uploading as
        ///     the previous platform.
        /// </summary>
        private static void RefreshVrcPlatformCache()
        {
            try
            {
                var field = _vrcPlatformField;
                if (field == null)
                {
                    Type? toolsType = null;
                    try
                    {
                        var assemblies = AppDomain.CurrentDomain.GetAssemblies();
                        foreach (var assembly in assemblies)
                        {
                            if (assembly == null) continue;
                            try
                            {
                                toolsType = assembly.GetType("VRC.Tools", false);
                            }
                            catch (Exception)
                            {
                                toolsType = null;
                            }
                            if (toolsType != null) break;
                        }
                    }
                    catch (Exception)
                    {
                        toolsType = null;
                    }

                    if (toolsType == null)
                    {
                        try { toolsType = Type.GetType("VRC.Tools, VRCCore-Editor", false); }
                        catch (Exception) { toolsType = null; }
                    }

                    if (toolsType == null)
                    {
                        WarnVrcPlatformCacheOnce("Could not find VRC.Tools to refresh the cached VRChat platform.");
                        return;
                    }

                    field = toolsType.GetField("_platform", BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public);
                    if (field == null || field.FieldType.IsValueType)
                    {
                        WarnVrcPlatformCacheOnce("Could not find VRC.Tools._platform to refresh the cached VRChat platform.");
                        return;
                    }

                    _vrcPlatformField = field;
                }

                field.SetValue(null, null);
            }
            catch (Exception ex)
            {
                WarnVrcPlatformCacheOnce("Failed to refresh the cached VRChat platform: " + ex.Message);
            }
        }

        private static void WarnVrcPlatformCacheOnce(string message)
        {
            if (_vrcPlatformWarningLogged) return;
            _vrcPlatformWarningLogged = true;
            Utils.LogWarning(LogPrefix, message);
        }

        private static AvatarUploadPlatform? GetActivePlatform()
        {
            switch (EditorUserBuildSettings.activeBuildTarget)
            {
                case BuildTarget.StandaloneWindows:
                case BuildTarget.StandaloneWindows64:
                    return AvatarUploadPlatform.Windows;
                case BuildTarget.Android:
                    return AvatarUploadPlatform.Android;
                case BuildTarget.iOS:
                    return AvatarUploadPlatform.iOS;
                default:
                    return null;
            }
        }

        private static BuildTarget GetBuildTarget(AvatarUploadPlatform platform)
        {
            switch (platform)
            {
                case AvatarUploadPlatform.Windows: return BuildTarget.StandaloneWindows64;
                case AvatarUploadPlatform.Android: return BuildTarget.Android;
                case AvatarUploadPlatform.iOS: return BuildTarget.iOS;
                default: throw new ArgumentOutOfRangeException(nameof(platform), platform, null);
            }
        }

        private static BuildTargetGroup GetBuildTargetGroup(AvatarUploadPlatform platform)
        {
            switch (platform)
            {
                case AvatarUploadPlatform.Windows: return BuildTargetGroup.Standalone;
                case AvatarUploadPlatform.Android: return BuildTargetGroup.Android;
                case AvatarUploadPlatform.iOS: return BuildTargetGroup.iOS;
                default: throw new ArgumentOutOfRangeException(nameof(platform), platform, null);
            }
        }

        private static string GetPlatformDisplayName(AvatarUploadPlatform platform)
        {
            switch (platform)
            {
                case AvatarUploadPlatform.Windows: return "Windows";
                case AvatarUploadPlatform.Android: return "Android";
                case AvatarUploadPlatform.iOS: return "iOS";
                default: return platform.ToString();
            }
        }

        private static string GetPlatformDisplayNameFromTarget(BuildTarget target)
        {
            switch (target)
            {
                case BuildTarget.StandaloneWindows:
                case BuildTarget.StandaloneWindows64:
                    return "Windows";
                case BuildTarget.Android:
                    return "Android";
                case BuildTarget.iOS:
                    return "iOS";
                default:
                    return "Other";
            }
        }

        private static bool TrySwitchActiveBuildTarget(AvatarUploadPlatform platform)
        {
            try
            {
                var group = GetBuildTargetGroup(platform);
                var target = GetBuildTarget(platform);
                EditorUserBuildSettings.selectedBuildTargetGroup = group;
                return EditorUserBuildSettings.SwitchActiveBuildTargetAsync(group, target);
            }
            catch (Exception ex)
            {
                Utils.LogError(LogPrefix, "Failed to switch build target to " +
                                          GetPlatformDisplayName(platform) + ": " + ex.Message);
                return false;
            }
        }

        #endregion
    }
}
#endif
