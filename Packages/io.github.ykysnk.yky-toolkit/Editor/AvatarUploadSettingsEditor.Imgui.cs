#if YKYTOOLKIT_VRC_AVATARS
using UnityEditor;
using UnityEngine;

namespace io.github.ykysnk.ykyToolkit.Editor
{
    public sealed partial class AvatarUploadSettingsEditor : UnityEditor.Editor
    {
        public override void OnInspectorGUI()
        {
            if (target == null) return;
            var settings = target as AvatarUploadSettings;
            if (settings == null) return;

            UiToolkitPatchesSupport.DrawImGuiWarning();

            if (settings.gameObject != null && FindAvatarDescriptor(settings.gameObject) == null)
            {
                EditorGUILayout.HelpBox(T("warning.avatar_root",
                    "Attach this component to the avatar root with a VRCAvatarDescriptor. Some upload features require the descriptor on the same GameObject."),
                    MessageType.Warning);
            }

            serializedObject.Update();
            EditorGUI.BeginChangeCheck();

            DrawImGuiBasicFields();
            DrawImGuiReadOnlyFields();

            if (!EditorGUI.EndChangeCheck()) return;

            serializedObject.ApplyModifiedProperties();
            EditorUtility.SetDirty(settings);
            AvatarUploadRegistryStore.Register(settings);
        }

        private void DrawImGuiBasicFields()
        {
            DrawImGuiProperty("avatarName", T("label.avatar_name", "Avatar Name"));
            DrawImGuiProperty("visibility", T("label.visibility", "Visibility"));

            EditorGUILayout.LabelField(T("label.upload_platforms", "Upload Platforms"));
            using (new EditorGUI.IndentLevelScope())
            {
                DrawImGuiProperty("supportWindows", T("label.support_windows", "Windows"));
                DrawImGuiProperty("supportAndroid", T("label.support_android", "Android"));
                DrawImGuiProperty("supportIOS", T("label.support_ios", "iOS"));
            }

            DrawImGuiProperty("contentWarnings", T("label.content_warnings", "Content Warnings"));
            DrawImGuiProperty("vrchatTags", T("label.vrchat_tags", "VRChat Tags"), true);
            DrawImGuiProperty("description", T("label.description", "Description"));
            DrawImGuiProperty("fillBackground", T("label.fill_background", "Fill Background"));
            DrawImGuiProperty("backgroundColor", T("label.background_color", "Background Color"));
            DrawImGuiProperty("usePostProcessing", T("label.use_post_processing", "Use Post Processing"));
        }

        private void DrawImGuiReadOnlyFields()
        {
            EditorGUILayout.Space(4);
            using (new EditorGUI.DisabledScope(true))
            {
                DrawImGuiProperty("thumbnail", T("label.thumbnail", "Thumbnail"));
                DrawImGuiProperty("primaryStyleId", T("label.primary_style", "Primary Style"));
                DrawImGuiProperty("secondaryStyleId", T("label.secondary_style", "Secondary Style"));
                DrawImGuiProperty("thumbnailCameraPath", T("label.thumbnail.camera", "Capture Camera"));
                DrawImGuiProperty("captureWhitelistPaths", T("label.capture_whitelist", "Capture Whitelist"), true);
                DrawImGuiProperty("projectTags", T("label.project_tags", "Project Tags"), true);
            }
        }

        private void DrawImGuiProperty(string propertyName, string label, bool includeChildren = false)
        {
            var property = serializedObject.FindProperty(propertyName);
            if (property == null) return;
            EditorGUILayout.PropertyField(property, new GUIContent(label), includeChildren);
        }
    }
}
#endif
