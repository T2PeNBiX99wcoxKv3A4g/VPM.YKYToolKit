#if YKYTOOLKIT_VRC_AVATARS
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using io.github.ykysnk.Localization.Editor;
using io.github.ykysnk.utils;
using UnityEditor;
using UnityEditor.UIElements;
using UnityEngine;
using UnityEngine.UIElements;

namespace io.github.ykysnk.ykyToolkit.Editor
{
    internal sealed partial class AvatarBatchUploaderWindow : EditorWindow
    {
        private void OnEnable()
        {
            EditorApplication.update += OnEditorUpdate;
            AvatarBatchUploadService.Changed += OnServiceChanged;
            AvatarUploadRegistryStore.Changed += OnRegistryChanged;
            _serviceDirty = true;
        }

        private void OnDisable()
        {
            EditorApplication.update -= OnEditorUpdate;
            AvatarBatchUploadService.Changed -= OnServiceChanged;
            AvatarUploadRegistryStore.Changed -= OnRegistryChanged;
            _uiBuilt = false;
        }

        private void OnServiceChanged() => _serviceDirty = true;

        private void OnRegistryChanged()
        {
            if (!_uiBuilt) return;
            LoadRegistry();
        }

        private void OnEditorUpdate()
        {
            if (!_uiBuilt) return;

            var busy = IsBatchBusy();
            var now = EditorApplication.timeSinceStartup;

            // Poll while an upload is running so progress stays live even if a notification is missed, and schedule
            // one final refresh on the tick that observes the transition from running to idle.
            if (busy && now - _lastSyncTime >= 0.1) _serviceDirty = true;
            if (_lastObservedBusy && !busy) _serviceDirty = true;
            _lastObservedBusy = busy;

            if (_serviceDirty) SyncServiceState();

            // Login, control panel and build target changes happen outside the service, so poll the header even
            // while idle to keep the signed-in state fresh after signing in through the SDK control panel.
            if (now - _lastHeaderPollTime >= HeaderPollInterval)
            {
                _lastHeaderPollTime = now;
                UpdateHeaderState();
            }
        }

        private void CreateGUI()
        {
            rootVisualElement.Clear();
            titleContent = ToolkitIcons.Content(AvatarUploaderText.L(TitleKey, TitleFallback), IconName);
            // Make sure the localization assets are loaded before the C#-built labels ask for their strings.
            rootVisualElement.UILocalize(false);

            _platformRows.Clear();
            _updatingTagPopup = false;
            _suppressListEvents = false;

            var root = new VisualElement();
            root.AddToClassList("root");
            root.style.flexDirection = FlexDirection.Column;
            root.style.minHeight = 0f;
            var theme = AssetDatabase.LoadAssetAtPath<StyleSheet>(ThemePath);
            if (theme != null) root.styleSheets.Add(theme);
            YkyTheme.Apply(root);
            rootVisualElement.Add(root);

            root.Add(CreateHeader());
            root.Add(CreateFilterCard());
            root.Add(CreateMainArea());
            root.Add(CreateResultsCard());

            _uiBuilt = true;
            LoadRegistry();
            SyncServiceState();
        }

        // ---------- header ----------

        private VisualElement CreateHeader()
        {
            var container = new VisualElement();
            container.style.flexShrink = 0f;
            container.style.flexDirection = FlexDirection.Column;

            var titleRow = new VisualElement();
            titleRow.style.flexDirection = FlexDirection.Row;
            titleRow.style.alignItems = Align.Center;
            titleRow.style.marginBottom = 4f;

            var spacer = new VisualElement();
            spacer.AddToClassList("yky-spacer");
            titleRow.Add(spacer);

            _addSettingsButton = new Button(AddSettingsToSelected)
            {
                text = AvatarUploaderText.L("label.avatar_uploader.header.add_settings", "Add Settings to Selected")
            };
            _addSettingsButton.tooltip = AvatarUploaderText.L("label.avatar_uploader.header.add_settings_tooltip",
                "Add Avatar Upload Settings to the selected scene GameObjects and open the component in the Inspector");
            _addSettingsButton.style.flexShrink = 0f;
            _addSettingsButton.style.marginTop = 0f;
            _addSettingsButton.style.marginBottom = 0f;
            _addSettingsButton.style.marginLeft = 0f;
            _addSettingsButton.style.marginRight = 4f;
            titleRow.Add(_addSettingsButton);

            _refreshButton = new Button(RefreshProject)
            {
                text = AvatarUploaderText.L("label.avatar_uploader.header.refresh", "Refresh")
            };
            _refreshButton.tooltip = AvatarUploaderText.L("label.avatar_uploader.header.refresh_tooltip",
                "Scan the project for Avatar Upload Settings components and reload registered avatars");
            _refreshButton.style.minWidth = 86f;
            _refreshButton.style.marginTop = 0f;
            _refreshButton.style.marginBottom = 0f;
            _refreshButton.style.marginRight = 0f;
            titleRow.Add(_refreshButton);
            container.Add(titleRow);

            var hints = new VisualElement();
            hints.style.flexDirection = FlexDirection.Row;
            hints.style.alignItems = Align.Center;

            _loginLabel = CreateHintLabel();
            _buildTargetLabel = CreateHintLabel();
            _controlPanelLabel = CreateHintLabel();
            hints.Add(_loginLabel);
            hints.Add(_buildTargetLabel);
            hints.Add(_controlPanelLabel);
            container.Add(hints);

            _warningLabel = new Label();
            _warningLabel.AddToClassList("yky-hint");
            _warningLabel.style.color = WarningColor;
            _warningLabel.style.whiteSpace = WhiteSpace.Normal;
            _warningLabel.style.marginTop = 2f;
            _warningLabel.style.marginBottom = 4f;
            _warningLabel.style.display = DisplayStyle.None;
            container.Add(_warningLabel);

            return container;
        }

        private static Label CreateHintLabel()
        {
            var label = new Label();
            label.style.fontSize = 10f;
            label.style.color = MutedColor;
            label.style.marginTop = 0f;
            label.style.marginBottom = 0f;
            label.style.marginLeft = 0f;
            label.style.marginRight = 14f;
            return label;
        }

        // ---------- filter / tags ----------

        private VisualElement CreateFilterCard()
        {
            var card = new VisualElement();
            card.AddToClassList("yky-card");
            card.style.flexShrink = 0f;
            card.style.flexDirection = FlexDirection.Column;
            card.style.paddingTop = 6f;
            card.style.paddingBottom = 6f;
            card.style.marginTop = 4f;
            card.style.marginBottom = 4f;

            var filterRow = new VisualElement();
            filterRow.style.flexDirection = FlexDirection.Row;
            filterRow.style.alignItems = Align.Center;

            _tagChoices.Clear();
            _tagChoiceTags.Clear();
            _tagChoices.Add(AvatarUploaderText.Lf("label.avatar_uploader.filter.all_count", "All Avatars ({0})", 0));
            _tagChoiceTags.Add(string.Empty);

            _tagPopup = new PopupField<string>(
                AvatarUploaderText.L("label.avatar_uploader.filter.tag_label", "Tag"),
                new List<string>(_tagChoices), 0);
            _tagPopup.style.width = 250f;
            _tagPopup.style.flexGrow = 0f;
            _tagPopup.style.flexShrink = 0f;
            _tagPopup.style.marginTop = 0f;
            _tagPopup.style.marginBottom = 0f;
            _tagPopup.style.marginLeft = 0f;
            _tagPopup.style.marginRight = 8f;
            _tagPopup.style.paddingTop = 0f;
            _tagPopup.style.borderTopWidth = 0f;
            _tagPopup.RegisterValueChangedCallback(OnTagPopupChanged);
            filterRow.Add(_tagPopup);

            _searchField = new ToolbarSearchField();
            _searchField.style.flexGrow = 1f;
            _searchField.style.flexShrink = 1f;
            _searchField.style.minWidth = 140f;
            _searchField.style.marginTop = 0f;
            _searchField.style.marginBottom = 0f;
            _searchField.style.marginLeft = 0f;
            _searchField.style.marginRight = 0f;
            _searchField.SetupSearchField(OnSearchChanged);
            _searchField.tooltip = AvatarUploaderText.L("label.avatar_uploader.filter.search_tooltip",
                "Search avatars by name, path or project tag");
            if (_searchField.Q<Button>("unity-cancel") is { } cancelButton)
                cancelButton.tooltip = AvatarUploaderText.L("label.avatar_uploader.filter.search_clear_tooltip",
                    "Clear search text");
            filterRow.Add(_searchField);
            card.Add(filterRow);

            var tagRow = new VisualElement();
            tagRow.style.flexDirection = FlexDirection.Row;
            tagRow.style.alignItems = Align.Center;
            tagRow.style.marginTop = 6f;

            _newTagField = new TextField();
            _newTagField.style.flexGrow = 1f;
            _newTagField.style.flexShrink = 1f;
            _newTagField.style.minWidth = 120f;
            _newTagField.style.marginTop = 0f;
            _newTagField.style.marginBottom = 0f;
            _newTagField.style.marginLeft = 0f;
            _newTagField.style.marginRight = 6f;
            _newTagField.tooltip = AvatarUploaderText.L("label.avatar_uploader.tag.new_tooltip",
                "New project tag (shared by all avatars in this project)");
            tagRow.Add(_newTagField);

            _addTagButton = new Button(AddProjectTag)
            {
                text = AvatarUploaderText.L("label.avatar_uploader.tag.add", "Add Tag")
            };
            _addTagButton.tooltip = AvatarUploaderText.L("label.avatar_uploader.tag.add_tooltip",
                "Add this project tag to the registry");
            _addTagButton.style.flexShrink = 0f;
            _addTagButton.style.marginTop = 0f;
            _addTagButton.style.marginBottom = 0f;
            _addTagButton.style.marginLeft = 0f;
            _addTagButton.style.marginRight = 0f;
            tagRow.Add(_addTagButton);

            card.Add(tagRow);

            _tagManagerFoldout = new Foldout
            {
                value = false,
                text = AvatarUploaderText.Lf("label.avatar_uploader.tag.manager_title",
                    "Manage Project Tags ({0})", 0)
            };
            _tagManagerFoldout.AddToClassList("yky-foldout-card");
            _tagManagerFoldout.style.marginTop = 4f;
            _tagManagerFoldout.style.marginBottom = 0f;
            _tagManagerFoldout.style.marginLeft = 0f;
            _tagManagerFoldout.style.marginRight = 0f;

            _tagManagerList = new VisualElement();
            _tagManagerList.style.marginLeft = 12f;
            _tagManagerList.style.marginTop = 2f;
            _tagManagerList.style.flexDirection = FlexDirection.Column;
            _tagManagerFoldout.Add(_tagManagerList);

            _tagManagerEmptyLabel = new Label(AvatarUploaderText.L("label.avatar_uploader.tag.manager_empty",
                "No project tags yet."));
            _tagManagerEmptyLabel.AddToClassList("yky-hint");
            _tagManagerEmptyLabel.style.marginLeft = 12f;
            _tagManagerEmptyLabel.style.marginTop = 2f;
            _tagManagerEmptyLabel.style.marginBottom = 2f;
            _tagManagerFoldout.Add(_tagManagerEmptyLabel);
            card.Add(_tagManagerFoldout);

            _actionStatusLabel = new Label();
            _actionStatusLabel.AddToClassList("yky-hint");
            _actionStatusLabel.style.marginTop = 4f;
            _actionStatusLabel.style.marginBottom = 0f;
            _actionStatusLabel.style.whiteSpace = WhiteSpace.Normal;
            _actionStatusLabel.style.display = DisplayStyle.None;
            card.Add(_actionStatusLabel);

            return card;
        }

    }
}
#endif
