#if YKYTOOLKIT_VRC_AVATARS
using System;
using System.Collections.Generic;
using System.Reflection;
using io.github.ykysnk.Localization.Editor;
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
            if (uxml == null)
            {
                root.Add(new Label("AvatarUploadSettingsEditor.uxml"));
                return root;
            }

            var tree = uxml.CloneTree();
            _root = tree;
            tree.style.flexGrow = 1f;
            tree.UILocalize(false);
            YkyTheme.Apply(tree);
            root.Add(tree);

            if (_settings == null || _settings.gameObject == null) return root;

            serializedObject.Update();

            _avatarRootWarning = tree.Q<HelpBox>("avatarRootWarning");
            if (_avatarRootWarning != null)
                _avatarRootWarning.style.display = FindAvatarDescriptor(_settings.gameObject) == null
                    ? DisplayStyle.Flex
                    : DisplayStyle.None;

            BindBasicCard(tree);
            BindContentWarningsCard(tree);
            BindContentCard(tree);
            BindThumbnailCard(tree);

            _built = true;
            RefreshStyleFields();
            RefreshDerivedFields();
            RebuildVrchatTagRows();
            RebuildProjectTagRows();
            RefreshThumbnailUi();
            YkyStyles.StyleHelpBoxes(tree);
            return root;
        }

    }
}
#endif
