#if YKYTOOLKIT_VRC_AVATARS
using System;
using System.Collections.Generic;
using System.Reflection;
using io.github.ykysnk.utils;
using UnityEditor;
using UnityEditor.UIElements;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.UIElements;

namespace io.github.ykysnk.ykyToolkit.Editor
{
    public sealed partial class AvatarUploadSettingsEditor : UnityEditor.Editor
    {
        private void OnEnable()
        {
            AvatarUploadStyleCatalog.Changed += OnStylesChanged;
            AvatarUploadRegistryStore.Changed += OnRegistryChanged;
            if (!AvatarUploadStyleCatalog.Loaded && !AvatarUploadStyleCatalog.Loading)
                AvatarUploadStyleCatalog.RequestRefresh();
        }

        private void OnDisable()
        {
            AvatarUploadStyleCatalog.Changed -= OnStylesChanged;
            AvatarUploadRegistryStore.Changed -= OnRegistryChanged;
            _built = false;
        }

        private void OnRegistryChanged()
        {
            if (!_built || _settings == null) return;
            RebuildProjectTagRows();
        }

        public override VisualElement CreateInspectorGUI()
        {
            _settings = target as AvatarUploadSettings;
            _built = false;

            var root = new VisualElement();
            _root = root;
            var theme = AssetDatabase.LoadAssetAtPath<StyleSheet>(ThemePath);
            if (theme != null) root.styleSheets.Add(theme);
            root.AddToClassList("root");
            root.style.paddingTop = 8f;
            root.style.paddingBottom = 8f;
            root.style.paddingLeft = 8f;
            root.style.paddingRight = 8f;
            YkyTheme.Apply(root);

            if (_settings == null || _settings.gameObject == null) return root;

            serializedObject.Update();

            if (FindAvatarDescriptor(_settings.gameObject) == null)
            {
                _avatarRootWarning = new HelpBox(
                    T("warning.avatar_root",
                        "Attach this component to the avatar root with a VRCAvatarDescriptor. Some upload features require the descriptor on the same GameObject."),
                    HelpBoxMessageType.Warning);
                root.Add(_avatarRootWarning);
            }

            root.Add(CreateBasicCard());
            root.Add(CreateContentWarningsCard());
            root.Add(CreateContentCard());
            root.Add(CreateThumbnailCard());

            _built = true;
            RefreshStyleFields();
            RefreshDerivedFields();
            RebuildVrchatTagRows();
            RebuildProjectTagRows();
            RefreshThumbnailUi();
            root.AddToClassList("yky-inspector");
            YkyStyles.StyleHelpBoxes(root);
            return root;
        }

    }
}
#endif
