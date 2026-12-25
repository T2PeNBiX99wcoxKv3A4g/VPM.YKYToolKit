#if YKYTOOLKIT_VRC_AVATARS
using System;
using System.Collections.Generic;
using io.github.ykysnk.utils;
using io.github.ykysnk.utils.Editor;
using io.github.ykysnk.utils.NonUdon;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using VRC.SDK3.Avatars.Components;

namespace io.github.ykysnk.ykyToolkit.Editor
{
    internal sealed class AvatarUploadSettingsAddResult
    {
        internal bool hadSelection;
        internal int addedCount;
        internal int existingCount;
        internal int missingDescriptorCount;
        internal int skippedPersistentCount;
        internal AvatarUploadSettings? firstSettings;
    }

    /// <summary>Adds <see cref="AvatarUploadSettings" /> to the selected scene avatar roots.</summary>
    internal static class AvatarUploadSettingsMenu
    {
        private const string MenuPath = "GameObject/YKYToolkit/Add Avatar Upload Settings";

        [MenuItem(MenuPath, false, Util.Five)]
        private static void AddAvatarUploadSettings(MenuCommand menuCommand)
        {
            if (!Util.ShouldExecute(menuCommand)) return;
            AddToSelectedSceneObjects(false);
        }

        internal static AvatarUploadSettingsAddResult AddToSelectedSceneObjects(bool focusComponent)
        {
            var result = new AvatarUploadSettingsAddResult();
            var selectedObjects = Selection.gameObjects;
            if (selectedObjects == null || selectedObjects.Length == 0) return result;
            result.hadSelection = true;

            var missingDescriptor = new List<string>();
            foreach (var selected in selectedObjects)
            {
                if (selected == null) continue;
                if (EditorUtility.IsPersistent(selected))
                {
                    result.skippedPersistentCount++;
                    Utils.LogWarning(nameof(AvatarUploadSettingsMenu),
                        $"Skipped persistent asset '{selected.name}'. Add Avatar Upload Settings to a scene GameObject only.");
                    continue;
                }

                if (selected.GetComponent<VRCAvatarDescriptor>() == null)
                {
                    missingDescriptor.Add(selected.name);
                    continue;
                }

                var settings = selected.GetComponent<AvatarUploadSettings>();
                if (settings == null)
                {
                    settings = Undo.AddComponent<AvatarUploadSettings>(selected);
                    if (settings == null) continue;
                    EditorUtility.SetDirty(selected);
                    if (selected.scene.IsValid()) EditorSceneManager.MarkSceneDirty(selected.scene);
                    result.addedCount++;
                }
                else
                {
                    result.existingCount++;
                }

                if (result.firstSettings == null) result.firstSettings = settings;
            }

            result.missingDescriptorCount = missingDescriptor.Count;
            if (missingDescriptor.Count > 0) ShowMissingDescriptorDialog(missingDescriptor);

            if (focusComponent && result.firstSettings != null) FocusSettingsComponent(result.firstSettings);
            return result;
        }

        private static void FocusSettingsComponent(AvatarUploadSettings settings)
        {
            try
            {
                Selection.activeObject = settings;
                EditorGUIUtility.PingObject(settings);
                var inspectorType = ReflectionUtils.FindType("UnityEditor.InspectorWindow");
                if (inspectorType != null)
                {
                    var inspector = EditorWindow.GetWindow(inspectorType);
                    inspector?.Focus();
                }
            }
            catch (Exception exception)
            {
                Utils.LogWarning(nameof(AvatarUploadSettingsMenu),
                    $"Could not focus the Avatar Upload Settings component: {exception.Message}");
            }
        }

        private static void ShowMissingDescriptorDialog(List<string> missingNames)
        {
            var names = string.Join("\n", missingNames.ConvertAll(name => "- " + name));
            var title = AvatarUploaderText.L("label.avatar_uploader.menu.missing_descriptor_title",
                "VRCAvatarDescriptor Required");
            var message = AvatarUploaderText.Lf("label.avatar_uploader.menu.missing_descriptor_message",
                "The selected GameObject does not have a VRCAvatarDescriptor component. Add Avatar Upload Settings to an avatar root that has VRCAvatarDescriptor.\n\n{0}",
                names);
            var ok = AvatarUploaderText.L("label.avatar_uploader.menu.ok", "OK");
            EditorUtils.DisplayDialog(title, message, ok);
        }
    }
}
#endif
