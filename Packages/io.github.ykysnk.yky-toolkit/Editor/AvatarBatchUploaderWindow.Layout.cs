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

            var tree = uxml!.CloneTree();
            tree.style.flexGrow = 1f;
            tree.UILocalize(false);
            YkyTheme.Apply(tree);
            rootVisualElement.Add(tree);

            _platformRows.Clear();
            _suppressListEvents = false;

            WireHeader(tree);
            WireFilterCard(tree);
            WireMainArea(tree);
            WireUploadColumn(tree);
            WireResultsCard(tree);

            _uiBuilt = true;
            LoadRegistry();
            SyncServiceState();
        }

        // ---------- header ----------

        private void WireHeader(VisualElement tree)
        {
            _addSettingsButton = tree.Q<Button>("addSettings");
            if (_addSettingsButton != null) _addSettingsButton.clicked += AddSettingsToSelected;

            _refreshButton = tree.Q<Button>("refresh");
            if (_refreshButton != null) _refreshButton.clicked += RefreshProject;

            _loginLabel = tree.Q<Label>("loginLabel");
            _buildTargetLabel = tree.Q<Label>("buildTargetLabel");
            _controlPanelLabel = tree.Q<Label>("controlPanelLabel");
            _warningLabel = tree.Q<Label>("warningLabel");
        }

        // ---------- filter / tags ----------

        private void WireFilterCard(VisualElement tree)
        {
            var filterRow = tree.Q<VisualElement>("filterRow");
            _includeTagsRow = tree.Q<VisualElement>("includeTagsRow");
            _excludeTagsRow = tree.Q<VisualElement>("excludeTagsRow");
            _includeTagChips = tree.Q<VisualElement>("includeTagChips");
            _excludeTagChips = tree.Q<VisualElement>("excludeTagChips");
            _noTagsFilterLabel = tree.Q<Label>("noTagsFilterLabel");
            var includeTagsLabel = tree.Q<Label>("includeTagsLabel");
            if (includeTagsLabel != null)
                includeTagsLabel.tooltip = AvatarUploaderText.L("label.avatar_uploader.filter.include_tags_tooltip",
                    "Show avatars that have at least one of these tags. Click a tag to toggle it.");
            var excludeTagsLabel = tree.Q<Label>("excludeTagsLabel");
            if (excludeTagsLabel != null)
                excludeTagsLabel.tooltip = AvatarUploaderText.L("label.avatar_uploader.filter.exclude_tags_tooltip",
                    "Hide avatars that have any of these tags. Click a tag to toggle it.");

            _searchField = new ToolbarSearchField();
            _searchField.AddToClassList("abu-search-field");
            _searchField.SetupSearchField(OnSearchChanged);
            _searchField.tooltip = AvatarUploaderText.L("label.avatar_uploader.filter.search_tooltip",
                "Search avatars by name, path or project tag");
            if (_searchField.Q<Button>("unity-cancel") is { } cancelButton)
                cancelButton.tooltip = AvatarUploaderText.L("label.avatar_uploader.filter.search_clear_tooltip",
                    "Clear search text");
            filterRow?.Add(_searchField);

            _newTagField = tree.Q<TextField>("newTagField");
            if (_newTagField != null)
                _newTagField.tooltip = AvatarUploaderText.L("label.avatar_uploader.tag.new_tooltip",
                    "New project tag (shared by all avatars in this project)");
            _addTagButton = tree.Q<Button>("addTag");
            if (_addTagButton != null) _addTagButton.clicked += AddProjectTag;
            _exportTagsButton = tree.Q<Button>("exportTags");
            if (_exportTagsButton != null) _exportTagsButton.clicked += ExportProjectTagsToFile;
            _importTagsButton = tree.Q<Button>("importTags");
            if (_importTagsButton != null) _importTagsButton.clicked += ImportProjectTagsFromFile;
            _tagManagerFoldout = tree.Q<Foldout>("tagManagerFoldout");
            _tagManagerList = tree.Q<VisualElement>("tagManagerList");
            _tagManagerEmptyLabel = tree.Q<Label>("tagManagerEmpty");
            _actionStatusLabel = tree.Q<Label>("actionStatus");
        }

    }
}
#endif
