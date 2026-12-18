#if YKYTOOLKIT_VRC_AVATARS
using System.Collections.Generic;
using io.github.ykysnk.utils;
using io.github.ykysnk.utils.Editor;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using VRC.SDK3.Avatars.Components;

namespace io.github.ykysnk.ykyToolkit.Editor
{
    /// <summary>Adds <see cref="AvatarUploadSettings" /> to the selected scene avatar roots.</summary>
    internal static class AvatarUploadSettingsMenu
    {
        private const string MenuPath = "GameObject/YKYToolkit/Add Avatar Upload Settings";

        [MenuItem(MenuPath, false, Util.Five)]
        private static void AddAvatarUploadSettings(MenuCommand menuCommand)
        {
            if (!Util.ShouldExecute(menuCommand)) return;
            var selectedObjects = Selection.gameObjects;
            if (selectedObjects == null || selectedObjects.Length == 0) return;

            var missingDescriptor = new List<string>();
            foreach (var selected in selectedObjects)
            {
                if (selected == null) continue;
                if (EditorUtility.IsPersistent(selected))
                {
                    Utils.LogWarning(nameof(AvatarUploadSettingsMenu),
                        $"Skipped persistent asset '{selected.name}'. Add Avatar Upload Settings to a scene GameObject only.");
                    continue;
                }

                if (selected.GetComponent<VRCAvatarDescriptor>() == null)
                {
                    missingDescriptor.Add(selected.name);
                    continue;
                }

                if (selected.GetComponent<AvatarUploadSettings>() != null) continue;
                var component = Undo.AddComponent<AvatarUploadSettings>(selected);
                if (component == null) continue;
                EditorUtility.SetDirty(selected);
                if (selected.scene.IsValid()) EditorSceneManager.MarkSceneDirty(selected.scene);
            }

            if (missingDescriptor.Count > 0) ShowMissingDescriptorDialog(missingDescriptor);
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
