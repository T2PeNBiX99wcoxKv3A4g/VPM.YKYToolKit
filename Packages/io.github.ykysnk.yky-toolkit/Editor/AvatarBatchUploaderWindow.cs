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
    /// <summary>
    ///     Editor window that lists every avatar root registered with <see cref="AvatarUploadSettings" />, filters the list
    ///     by project tags and search text, and starts batch uploads through <see cref="AvatarBatchUploadService" />.
    ///     The UI is built in code on top of the shared toolkit theme, so the window needs no UXML or USS assets.
    /// </summary>
    internal sealed class AvatarBatchUploaderWindow : EditorWindow
    {
        private const string ThemePath = "Packages/io.github.ykysnk.yky-toolkit/Editor/YkyToolkitTheme.uss";
        private const string TitleKey = "label.avatar_uploader.window.title";
        private const string TitleFallback = "Avatar Batch Uploader";
        private const string IconName = "avatar-batch-uploader";
        private const float EntryRowHeight = 60f;
        private const float ResultRowHeight = 40f;
        private const float ThumbnailSize = 44f;
        private const float DetailThumbnailSize = 48f;
        private const double HeaderPollInterval = 0.35;

        private static readonly AvatarUploadPlatform[] AllPlatforms =
        {
            AvatarUploadPlatform.Windows,
            AvatarUploadPlatform.Android,
            AvatarUploadPlatform.iOS
        };

        private static readonly Color SuccessColor = new(0.40f, 0.82f, 0.52f, 1f);
        private static readonly Color ErrorColor = new(0.97f, 0.36f, 0.36f, 1f);
        private static readonly Color WarningColor = new(0.94f, 0.65f, 0.20f, 1f);
        private static readonly Color MutedColor = new(0.62f, 0.68f, 0.78f, 1f);
        private static readonly Color SubtleColor = new(0.58f, 0.62f, 0.70f, 1f);
        private static readonly Color BadgeBackgroundColor = new(128f / 255f, 128f / 255f, 128f / 255f, 0.18f);
        private static readonly Color RowDividerColor = new(128f / 255f, 128f / 255f, 128f / 255f, 0.22f);

        private readonly List<AvatarUploadRegistryEntry> _allEntries = new();
        private readonly List<AvatarUploadRegistryEntry> _filteredEntries = new();
        private readonly List<string> _tagChoices = new();
        private readonly List<string> _tagChoiceTags = new();
        private readonly Dictionary<string, Texture2D?> _thumbnailCache = new(StringComparer.OrdinalIgnoreCase);
        private readonly List<AvatarUploadItemResult> _displayedResults = new();
        private readonly List<PlatformToggle> _platformRows = new();
        private readonly List<Button> _tagDeleteButtons = new();

        private AvatarUploadRegistry? _registry;
        private bool _registryLoaded;
        private string _selectedTag = string.Empty;
        private string _searchQuery = string.Empty;
        private string _selectedEntryId = string.Empty;
        private bool _updatingTagPopup;
        private bool _suppressListEvents;
        private bool _uiBuilt;
        private bool _lastObservedBusy;
        private volatile bool _serviceDirty = true;
        private double _lastSyncTime;
        private double _lastHeaderPollTime;

        private Button? _addSettingsButton;
        private Button? _refreshButton;
        private Label? _loginLabel;
        private Label? _buildTargetLabel;
        private Label? _controlPanelLabel;
        private Label? _warningLabel;
        private PopupField<string>? _tagPopup;
        private ToolbarSearchField? _searchField;
        private TextField? _newTagField;
        private Button? _addTagButton;
        private Foldout? _tagManagerFoldout;
        private VisualElement? _tagManagerList;
        private Label? _tagManagerEmptyLabel;
        private Label? _actionStatusLabel;
        private ListView? _entryList;
        private Label? _emptyLabel;
        private Label? _listSummaryLabel;
        private Label? _detailNameLabel;
        private Label? _detailMetaLabel;
        private Label? _detailTagsLabel;
        private Image? _detailThumbImage;
        private Label? _detailThumbPlaceholder;
        private Button? _pingButton;
        private Toggle? _continueOnErrorToggle;
        private Toggle? _rollbackToggle;
        private Toggle? _deferRetriesToggle;
        private Toggle? _autoCaptureToggle;
        private IntegerField? _retryField;
        private FloatField? _delayField;
        private Label? _platformHintLabel;
        private Label? _platformSummaryLabel;
        private Button? _startButton;
        private Button? _abortAfterCurrentButton;
        private Button? _abortImmediateButton;
        private VisualElement? _abortButtonsRow;
        private VisualElement? _progressFill;
        private Label? _progressMessageLabel;
        private Label? _progressDetailLabel;
        private Label? _progressCountLabel;
        private ListView? _resultsListView;
        private Label? _resultsEmptyLabel;
        private Label? _resultsSummaryLabel;
        private Button? _copyLogButton;

        private enum ResultKind
        {
            Success,
            Failed,
            Skipped,
            Cancelled
        }

        private sealed class PlatformToggle
        {
            internal PlatformToggle(AvatarUploadPlatform platform, Button button)
            {
                Platform = platform;
                Button = button;
            }

            internal AvatarUploadPlatform Platform { get; }

            internal Button Button { get; }

            internal bool Selected { get; set; }

            internal bool Supported { get; set; }
        }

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

            var title = new Label(AvatarUploaderText.L(TitleKey, TitleFallback));
            title.style.fontSize = 14f;
            title.style.unityFontStyleAndWeight = FontStyle.Bold;
            title.style.color = YkyTheme.Accent;
            title.style.marginRight = 8f;
            title.style.marginTop = 0f;
            title.style.marginBottom = 0f;
            titleRow.Add(title);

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

        private void OnTagPopupChanged(ChangeEvent<string> evt)
        {
            if (_updatingTagPopup) return;
            var index = _tagChoices.IndexOf(evt.newValue);
            if (index < 0 || index >= _tagChoiceTags.Count) return;
            _selectedTag = _tagChoiceTags[index];
            _selectedEntryId = string.Empty;
            ApplyFilter();
        }

        private void OnSearchChanged(string text)
        {
            var query = (text ?? string.Empty).Trim();
            if (string.Equals(query, _searchQuery, StringComparison.Ordinal)) return;
            _searchQuery = query;
            ApplyFilter();
        }

        private void AddProjectTag()
        {
            if (IsBatchBusy() || _newTagField == null) return;

            var raw = AvatarUploaderMetadata.NormalizeProjectTag(_newTagField.value);
            if (raw.Length == 0)
            {
                SetActionStatus(AvatarUploaderText.L("label.avatar_uploader.status.tag_empty", "Enter a tag name first."));
                return;
            }

            try
            {
                var tag = AvatarUploadRegistryStore.EnsureProjectTag(raw);
                if (string.IsNullOrEmpty(tag))
                {
                    SetActionStatus(AvatarUploaderText.L("label.avatar_uploader.status.tag_empty", "Enter a tag name first."));
                    return;
                }

                AvatarUploadRegistryStore.SaveRegistry();
                _newTagField.value = string.Empty;
                LoadRegistry();
                SetActionStatus(AvatarUploaderText.Lf("label.avatar_uploader.status.tag_added",
                    "Added project tag '{0}'.", tag));
            }
            catch (Exception e)
            {
                Utils.LogError(nameof(AvatarBatchUploaderWindow),
                    $"Failed to add project tag '{raw}': {e.Message}\n{e.StackTrace}");
                SetActionStatus(AvatarUploaderText.Lf("label.avatar_uploader.status.tag_add_failed",
                    "Could not add project tag '{0}': {1}", raw, e.Message));
            }
        }

        private void DeleteProjectTag(string tag)
        {
            if (IsBatchBusy() || string.IsNullOrWhiteSpace(tag)) return;

            var target = tag.Trim();
            try
            {
                var removed = AvatarUploadRegistryStore.RemoveProjectTagEverywhere(target);
                if (string.Equals(_selectedTag, target, StringComparison.OrdinalIgnoreCase))
                    _selectedTag = string.Empty;
                LoadRegistry();
                SetActionStatus(removed
                    ? AvatarUploaderText.Lf("label.avatar_uploader.status.tag_removed_everywhere",
                        "Removed project tag '{0}' from all avatars and scenes.", target)
                    : AvatarUploaderText.Lf("label.avatar_uploader.status.tag_remove_failed",
                        "Could not remove project tag '{0}'.", target));
            }
            catch (Exception e)
            {
                Utils.LogError(nameof(AvatarBatchUploaderWindow),
                    $"Failed to remove project tag '{target}' everywhere: {e.Message}\n{e.StackTrace}");
                SetActionStatus(AvatarUploaderText.Lf("label.avatar_uploader.status.tag_remove_failed",
                    "Could not remove project tag '{0}'.", target));
            }
        }

        private void RebuildTagManager()
        {
            if (_tagManagerFoldout == null || _tagManagerList == null || _tagManagerEmptyLabel == null) return;

            _tagManagerList.Clear();
            _tagDeleteButtons.Clear();

            var tags = CollectProjectTags();
            _tagManagerFoldout.text = AvatarUploaderText.Lf("label.avatar_uploader.tag.manager_title",
                "Manage Project Tags ({0})", tags.Count);

            if (tags.Count == 0)
            {
                _tagManagerList.style.display = DisplayStyle.None;
                _tagManagerEmptyLabel.style.display = DisplayStyle.Flex;
                return;
            }

            _tagManagerList.style.display = DisplayStyle.Flex;
            _tagManagerEmptyLabel.style.display = DisplayStyle.None;

            foreach (var tag in tags)
            {
                var captured = tag;
                var row = new VisualElement();
                row.style.flexDirection = FlexDirection.Row;
                row.style.alignItems = Align.Center;
                row.style.marginTop = 2f;
                row.style.marginBottom = 2f;
                row.style.paddingLeft = 2f;
                row.style.paddingRight = 2f;

                var tagLabel = new Label(tag);
                tagLabel.style.fontSize = 11f;
                tagLabel.style.flexGrow = 1f;
                tagLabel.style.flexShrink = 1f;
                tagLabel.style.minWidth = 0f;
                tagLabel.style.whiteSpace = WhiteSpace.NoWrap;
                tagLabel.style.overflow = Overflow.Hidden;
                tagLabel.style.textOverflow = TextOverflow.Ellipsis;
                tagLabel.style.marginTop = 0f;
                tagLabel.style.marginBottom = 0f;
                tagLabel.style.marginLeft = 0f;
                tagLabel.style.marginRight = 6f;
                row.Add(tagLabel);

                var countLabel = new Label(AvatarUploaderText.Lf("label.avatar_uploader.tag.manager_count",
                    "{0} avatars", CountEntriesWithTag(tag)));
                countLabel.style.fontSize = 10f;
                countLabel.style.color = MutedColor;
                countLabel.style.flexShrink = 0f;
                countLabel.style.marginTop = 0f;
                countLabel.style.marginBottom = 0f;
                countLabel.style.marginLeft = 0f;
                countLabel.style.marginRight = 6f;
                row.Add(countLabel);

                var deleteButton = new Button(() => DeleteProjectTag(captured))
                {
                    text = AvatarUploaderText.L("label.avatar_uploader.tag.delete", "Delete")
                };
                deleteButton.AddToClassList("yky-button--small");
                deleteButton.tooltip = AvatarUploaderText.Lf("label.avatar_uploader.tag.delete_tooltip",
                    "Remove project tag '{0}' from the registry and from all avatar upload settings in project scenes.",
                    tag);
                deleteButton.style.flexShrink = 0f;
                deleteButton.style.marginTop = 0f;
                deleteButton.style.marginBottom = 0f;
                deleteButton.style.marginLeft = 0f;
                deleteButton.style.marginRight = 0f;
                _tagDeleteButtons.Add(deleteButton);
                row.Add(deleteButton);

                _tagManagerList.Add(row);
            }
        }

        private void RefreshProject()
        {
            if (IsBatchBusy()) return;
            try
            {
                AvatarUploadRegistryStore.RefreshFromProject();
                LoadRegistry();
                SetActionStatus(AvatarUploaderText.Lf("label.avatar_uploader.status.refreshed",
                    "Project scanned: {0} avatars registered.", _allEntries.Count));
            }
            catch (Exception e)
            {
                Utils.LogError(nameof(AvatarBatchUploaderWindow),
                    $"Project scan failed: {e.Message}\n{e.StackTrace}");
                SetActionStatus(AvatarUploaderText.Lf("label.avatar_uploader.status.refresh_failed",
                    "Project scan failed: {0}", e.Message));
            }
        }

        private void AddSettingsToSelected()
        {
            try
            {
                var result = AvatarUploadSettingsMenu.AddToSelectedSceneObjects(true);
                if (!result.hadSelection)
                {
                    SetActionStatus(AvatarUploaderText.L("label.avatar_uploader.status.settings_no_selection",
                        "Select scene GameObjects in the Hierarchy first."));
                    return;
                }

                if (result.addedCount > 0)
                {
                    LoadRegistry();
                    SetActionStatus(AvatarUploaderText.Lf("label.avatar_uploader.status.settings_added",
                        "Added Avatar Upload Settings to {0} selected GameObject(s).", result.addedCount));
                }
                else if (result.existingCount > 0)
                {
                    SetActionStatus(AvatarUploaderText.Lf("label.avatar_uploader.status.settings_existing",
                        "The selected GameObject(s) already have Avatar Upload Settings ({0}).",
                        result.existingCount));
                }
                else if (result.skippedPersistentCount > 0)
                {
                    SetActionStatus(AvatarUploaderText.L("label.avatar_uploader.status.settings_scene_only",
                        "Avatar Upload Settings can only be added to scene GameObjects."));
                }
            }
            catch (Exception e)
            {
                Utils.LogError(nameof(AvatarBatchUploaderWindow),
                    $"Could not add Avatar Upload Settings: {e.Message}\n{e.StackTrace}");
                SetActionStatus(AvatarUploaderText.Lf("label.avatar_uploader.status.settings_add_failed",
                    "Could not add Avatar Upload Settings: {0}", e.Message));
            }
        }

        // ---------- registry and filtering ----------

        private void LoadRegistry()
        {
            _registry = null;
            try
            {
                _registry = AvatarUploadRegistryStore.EnsureRegistry();
            }
            catch (Exception e)
            {
                Utils.LogError(nameof(AvatarBatchUploaderWindow),
                    $"Failed to load the avatar upload registry: {e.Message}\n{e.StackTrace}");
                SetActionStatus(AvatarUploaderText.Lf("label.avatar_uploader.status.registry_failed",
                    "Could not load the avatar registry: {0}", e.Message));
            }

            _allEntries.Clear();
            if (_registry != null && _registry.entries != null)
                foreach (var entry in _registry.entries)
                    if (entry != null)
                        _allEntries.Add(entry);

            _registryLoaded = _registry != null;
            _thumbnailCache.Clear();
            RebuildTagChoices();
            ApplyFilter();
        }

        private void RebuildTagChoices()
        {
            _updatingTagPopup = true;

            _tagChoices.Clear();
            _tagChoiceTags.Clear();
            _tagChoices.Add(AvatarUploaderText.Lf("label.avatar_uploader.filter.all_count", "All Avatars ({0})",
                _allEntries.Count));
            _tagChoiceTags.Add(string.Empty);

            foreach (var tag in CollectProjectTags())
            {
                _tagChoices.Add(AvatarUploaderText.Lf("label.avatar_uploader.filter.tag_count", "{0} ({1})",
                    tag, CountEntriesWithTag(tag)));
                _tagChoiceTags.Add(tag);
            }

            var selectedIndex = 0;
            for (var i = 1; i < _tagChoiceTags.Count; i++)
            {
                if (!string.Equals(_tagChoiceTags[i], _selectedTag, StringComparison.OrdinalIgnoreCase)) continue;
                selectedIndex = i;
                break;
            }

            _selectedTag = _tagChoiceTags[selectedIndex];

            if (_tagPopup != null)
            {
                _tagPopup.choices = new List<string>(_tagChoices);
                _tagPopup.SetValueWithoutNotify(_tagChoices[selectedIndex]);
            }

            _updatingTagPopup = false;
            RebuildTagManager();
        }

        private List<string> CollectProjectTags()
        {
            var tags = new List<string>();

            void AddTag(string? raw)
            {
                if (string.IsNullOrWhiteSpace(raw)) return;
                var trimmed = raw!.Trim();
                foreach (var existing in tags)
                    if (string.Equals(existing, trimmed, StringComparison.OrdinalIgnoreCase))
                        return;
                tags.Add(trimmed);
            }

            if (_registry != null && _registry.projectTags != null)
                foreach (var tag in _registry.projectTags)
                    AddTag(tag);

            // Cached tags that are no longer listed in the registry still stay filterable until the next scan.
            foreach (var entry in _allEntries)
            {
                if (entry.cachedProjectTags == null) continue;
                foreach (var tag in entry.cachedProjectTags)
                    AddTag(tag);
            }

            return tags;
        }

        private int CountEntriesWithTag(string tag)
        {
            var count = 0;
            foreach (var entry in _allEntries)
                if (HasProjectTag(entry, tag))
                    count++;
            return count;
        }

        private static bool HasProjectTag(AvatarUploadRegistryEntry entry, string tag)
        {
            if (entry.cachedProjectTags == null) return false;
            foreach (var candidate in entry.cachedProjectTags)
                if (string.Equals(candidate, tag, StringComparison.OrdinalIgnoreCase))
                    return true;
            return false;
        }

        private static bool MatchesSearch(AvatarUploadRegistryEntry entry, string query)
        {
            if (ContainsText(entry.cachedAvatarName, query) || ContainsText(entry.assetPath, query) ||
                ContainsText(entry.hierarchyPath, query) || ContainsText(entry.id, query)) return true;
            if (entry.cachedProjectTags == null) return false;
            foreach (var tag in entry.cachedProjectTags)
                if (ContainsText(tag, query))
                    return true;
            return false;
        }

        private static bool ContainsText(string? text, string query) =>
            !string.IsNullOrEmpty(text) && text!.IndexOf(query, StringComparison.OrdinalIgnoreCase) >= 0;

        private void ApplyFilter()
        {
            _filteredEntries.Clear();
            foreach (var entry in _allEntries)
            {
                if (!string.IsNullOrEmpty(_selectedTag) && !HasProjectTag(entry, _selectedTag)) continue;
                if (!string.IsNullOrEmpty(_searchQuery) && !MatchesSearch(entry, _searchQuery)) continue;
                _filteredEntries.Add(entry);
            }

            var selectedIndex = -1;
            if (!string.IsNullOrEmpty(_selectedEntryId))
            {
                for (var i = 0; i < _filteredEntries.Count; i++)
                {
                    if (!string.Equals(_filteredEntries[i].id, _selectedEntryId, StringComparison.Ordinal)) continue;
                    selectedIndex = i;
                    break;
                }
            }

            if (selectedIndex < 0) _selectedEntryId = string.Empty;

            _suppressListEvents = true;
            if (_entryList != null)
            {
                _entryList.itemsSource = _filteredEntries;
                _entryList.Rebuild();
                _entryList.selectedIndex = selectedIndex;
            }
            _suppressListEvents = false;

            var hasVisible = _filteredEntries.Count > 0;
            if (_entryList != null) _entryList.style.display = hasVisible ? DisplayStyle.Flex : DisplayStyle.None;
            if (_emptyLabel != null)
            {
                _emptyLabel.style.display = hasVisible ? DisplayStyle.None : DisplayStyle.Flex;
                if (!hasVisible)
                {
                    _emptyLabel.text = _allEntries.Count == 0
                        ? AvatarUploaderText.L("label.avatar_uploader.list.empty.none",
                            "No registered avatars yet. Attach Avatar Upload Settings to an avatar root, then click Refresh.")
                        : AvatarUploaderText.L("label.avatar_uploader.list.empty.filtered",
                            "No avatars match the current tag filter or search.");
                }
            }

            if (_listSummaryLabel != null)
            {
                var summary = AvatarUploaderText.Lf("label.avatar_uploader.list.summary",
                    "{0} avatars (filtered from {1})", _filteredEntries.Count, _allEntries.Count);
                if (!string.IsNullOrEmpty(_selectedTag))
                    summary += AvatarUploaderText.Lf("label.avatar_uploader.list.summary_tag", " · Tag: {0}",
                        _selectedTag);
                if (!string.IsNullOrEmpty(_searchQuery))
                    summary += AvatarUploaderText.Lf("label.avatar_uploader.list.summary_search", " · Search: \"{0}\"",
                        _searchQuery);
                _listSummaryLabel.text = summary;
            }

            UpdateDetail();
            UpdateActionState();
        }

        // ---------- avatar list and detail ----------

        private VisualElement CreateMainArea()
        {
            var main = new VisualElement();
            main.style.flexDirection = FlexDirection.Row;
            main.style.flexGrow = 1f;
            main.style.flexShrink = 1f;
            main.style.minHeight = 0f;
            main.style.marginTop = 2f;
            main.style.marginBottom = 4f;

            main.Add(CreateListColumn());
            main.Add(CreateUploadColumn());
            return main;
        }

        private VisualElement CreateListColumn()
        {
            var left = new VisualElement();
            left.style.flexDirection = FlexDirection.Column;
            left.style.flexGrow = 1f;
            left.style.flexShrink = 1f;
            left.style.flexBasis = 0f;
            left.style.minWidth = 0f;
            left.style.minHeight = 0f;
            left.style.marginRight = 8f;

            _listSummaryLabel = new Label();
            _listSummaryLabel.style.fontSize = 11f;
            _listSummaryLabel.style.unityFontStyleAndWeight = FontStyle.Bold;
            _listSummaryLabel.style.marginLeft = 2f;
            _listSummaryLabel.style.marginTop = 0f;
            _listSummaryLabel.style.marginBottom = 2f;
            _listSummaryLabel.style.whiteSpace = WhiteSpace.Normal;
            left.Add(_listSummaryLabel);

            var listBody = new VisualElement();
            listBody.style.flexDirection = FlexDirection.Column;
            listBody.style.flexGrow = 1f;
            listBody.style.flexShrink = 1f;
            listBody.style.flexBasis = 0f;
            listBody.style.minHeight = 80f;

            _entryList = new ListView
            {
                itemsSource = _filteredEntries,
                fixedItemHeight = EntryRowHeight,
                virtualizationMethod = CollectionVirtualizationMethod.FixedHeight,
                showAlternatingRowBackgrounds = AlternatingRowBackground.None,
                makeItem = CreateEntryRow,
                bindItem = BindEntryRow
            };
            _entryList.AddToClassList("yky-list");
            _entryList.style.flexGrow = 1f;
            _entryList.style.flexShrink = 1f;
            _entryList.style.minHeight = 0f;
            _entryList.style.marginTop = 0f;
            _entryList.style.marginBottom = 0f;
            _entryList.selectionChanged += _ => OnEntrySelectionChanged();
            _entryList.itemsChosen += _ => PingSelected();
            listBody.Add(_entryList);

            _emptyLabel = new Label();
            _emptyLabel.AddToClassList("yky-list-empty");
            _emptyLabel.style.whiteSpace = WhiteSpace.Normal;
            listBody.Add(_emptyLabel);

            left.Add(listBody);
            left.Add(CreateDetailCard());
            return left;
        }

        private VisualElement CreateDetailCard()
        {
            var card = new VisualElement();
            card.AddToClassList("yky-card");
            card.style.flexDirection = FlexDirection.Row;
            card.style.alignItems = Align.Center;
            card.style.flexShrink = 0f;
            card.style.marginTop = 4f;
            card.style.marginBottom = 0f;
            card.style.paddingTop = 6f;
            card.style.paddingBottom = 6f;

            var thumbBox = new VisualElement();
            thumbBox.style.width = DetailThumbnailSize;
            thumbBox.style.height = DetailThumbnailSize;
            thumbBox.style.flexShrink = 0f;
            thumbBox.style.marginRight = 10f;
            thumbBox.style.backgroundColor = BadgeBackgroundColor;
            thumbBox.style.alignItems = Align.Center;
            thumbBox.style.justifyContent = Justify.Center;
            thumbBox.style.overflow = Overflow.Hidden;
            SetCornerRadius(thumbBox, 4f);

            _detailThumbImage = new Image { scaleMode = ScaleMode.ScaleToFit };
            _detailThumbImage.style.width = DetailThumbnailSize;
            _detailThumbImage.style.height = DetailThumbnailSize;
            _detailThumbImage.style.display = DisplayStyle.None;
            thumbBox.Add(_detailThumbImage);

            _detailThumbPlaceholder = new Label("?");
            _detailThumbPlaceholder.style.fontSize = 18f;
            _detailThumbPlaceholder.style.unityFontStyleAndWeight = FontStyle.Bold;
            _detailThumbPlaceholder.style.color = MutedColor;
            _detailThumbPlaceholder.style.unityTextAlign = TextAnchor.MiddleCenter;
            _detailThumbPlaceholder.style.marginTop = 0f;
            _detailThumbPlaceholder.style.marginBottom = 0f;
            _detailThumbPlaceholder.style.marginLeft = 0f;
            _detailThumbPlaceholder.style.marginRight = 0f;
            thumbBox.Add(_detailThumbPlaceholder);
            card.Add(thumbBox);

            var info = new VisualElement();
            info.style.flexDirection = FlexDirection.Column;
            info.style.flexGrow = 1f;
            info.style.flexShrink = 1f;
            info.style.minWidth = 0f;

            _detailNameLabel = new Label();
            _detailNameLabel.style.fontSize = 12f;
            _detailNameLabel.style.unityFontStyleAndWeight = FontStyle.Bold;
            _detailNameLabel.style.whiteSpace = WhiteSpace.NoWrap;
            _detailNameLabel.style.overflow = Overflow.Hidden;
            _detailNameLabel.style.textOverflow = TextOverflow.Ellipsis;
            _detailNameLabel.style.marginTop = 0f;
            _detailNameLabel.style.marginBottom = 2f;
            _detailNameLabel.style.marginLeft = 0f;
            _detailNameLabel.style.marginRight = 0f;
            info.Add(_detailNameLabel);

            _detailMetaLabel = new Label();
            _detailMetaLabel.style.fontSize = 10f;
            _detailMetaLabel.style.color = MutedColor;
            _detailMetaLabel.style.whiteSpace = WhiteSpace.Normal;
            _detailMetaLabel.style.marginTop = 0f;
            _detailMetaLabel.style.marginBottom = 2f;
            _detailMetaLabel.style.marginLeft = 0f;
            _detailMetaLabel.style.marginRight = 0f;
            info.Add(_detailMetaLabel);

            _detailTagsLabel = new Label();
            _detailTagsLabel.style.fontSize = 10f;
            _detailTagsLabel.style.color = SubtleColor;
            _detailTagsLabel.style.whiteSpace = WhiteSpace.Normal;
            _detailTagsLabel.style.marginTop = 0f;
            _detailTagsLabel.style.marginBottom = 0f;
            _detailTagsLabel.style.marginLeft = 0f;
            _detailTagsLabel.style.marginRight = 0f;
            info.Add(_detailTagsLabel);
            card.Add(info);

            var actions = new VisualElement();
            actions.style.flexDirection = FlexDirection.Column;
            actions.style.flexShrink = 0f;
            actions.style.marginLeft = 8f;

            _pingButton = new Button(PingSelected)
            {
                text = AvatarUploaderText.L("label.avatar_uploader.detail.ping", "Ping")
            };
            _pingButton.AddToClassList("yky-button--small");
            _pingButton.tooltip = AvatarUploaderText.L("label.avatar_uploader.detail.ping_tooltip",
                "Select and reveal the avatar asset in the Project window");
            _pingButton.style.minWidth = 104f;
            _pingButton.style.marginBottom = 0f;
            actions.Add(_pingButton);
            card.Add(actions);

            return card;
        }

        private static VisualElement CreateEntryRow()
        {
            var row = new VisualElement();
            row.style.flexDirection = FlexDirection.Row;
            row.style.alignItems = Align.Center;
            row.style.height = EntryRowHeight;
            row.style.paddingLeft = 8f;
            row.style.paddingRight = 8f;
            row.style.borderBottomWidth = 1f;
            row.style.borderBottomColor = RowDividerColor;

            var thumbBox = new VisualElement { name = "thumb" };
            thumbBox.style.width = ThumbnailSize;
            thumbBox.style.height = ThumbnailSize;
            thumbBox.style.flexShrink = 0f;
            thumbBox.style.marginRight = 10f;
            thumbBox.style.backgroundColor = BadgeBackgroundColor;
            thumbBox.style.alignItems = Align.Center;
            thumbBox.style.justifyContent = Justify.Center;
            thumbBox.style.overflow = Overflow.Hidden;
            SetCornerRadius(thumbBox, 4f);

            var image = new Image { name = "thumbImage", scaleMode = ScaleMode.ScaleToFit };
            image.style.width = ThumbnailSize;
            image.style.height = ThumbnailSize;
            image.style.display = DisplayStyle.None;
            thumbBox.Add(image);

            var placeholder = new Label { name = "thumbPlaceholder", text = "?" };
            placeholder.style.fontSize = 16f;
            placeholder.style.unityFontStyleAndWeight = FontStyle.Bold;
            placeholder.style.color = MutedColor;
            placeholder.style.unityTextAlign = TextAnchor.MiddleCenter;
            placeholder.style.marginTop = 0f;
            placeholder.style.marginBottom = 0f;
            placeholder.style.marginLeft = 0f;
            placeholder.style.marginRight = 0f;
            thumbBox.Add(placeholder);
            row.Add(thumbBox);

            var info = new VisualElement { name = "info" };
            info.style.flexDirection = FlexDirection.Column;
            info.style.flexGrow = 1f;
            info.style.flexShrink = 1f;
            info.style.minWidth = 0f;

            var titleRow = new VisualElement { name = "titleRow" };
            titleRow.style.flexDirection = FlexDirection.Row;
            titleRow.style.alignItems = Align.Center;

            var nameLabel = new Label { name = "name" };
            nameLabel.style.fontSize = 12f;
            nameLabel.style.unityFontStyleAndWeight = FontStyle.Bold;
            nameLabel.style.whiteSpace = WhiteSpace.NoWrap;
            nameLabel.style.overflow = Overflow.Hidden;
            nameLabel.style.textOverflow = TextOverflow.Ellipsis;
            nameLabel.style.flexShrink = 1f;
            nameLabel.style.minWidth = 0f;
            nameLabel.style.marginTop = 0f;
            nameLabel.style.marginBottom = 0f;
            nameLabel.style.marginLeft = 0f;
            nameLabel.style.marginRight = 0f;
            titleRow.Add(nameLabel);

            var badge = new Label { name = "badge" };
            badge.style.height = 16f;
            badge.style.paddingLeft = 5f;
            badge.style.paddingRight = 5f;
            badge.style.marginLeft = 6f;
            badge.style.marginTop = 0f;
            badge.style.marginBottom = 0f;
            badge.style.marginRight = 0f;
            badge.style.fontSize = 9f;
            badge.style.unityFontStyleAndWeight = FontStyle.Bold;
            badge.style.unityTextAlign = TextAnchor.MiddleCenter;
            badge.style.flexShrink = 0f;
            SetCornerRadius(badge, 3f);
            titleRow.Add(badge);
            info.Add(titleRow);

            var pathLabel = new Label { name = "path" };
            pathLabel.style.fontSize = 10f;
            pathLabel.style.color = MutedColor;
            pathLabel.style.whiteSpace = WhiteSpace.NoWrap;
            pathLabel.style.overflow = Overflow.Hidden;
            pathLabel.style.textOverflow = TextOverflow.Ellipsis;
            pathLabel.style.marginTop = 2f;
            pathLabel.style.marginBottom = 0f;
            pathLabel.style.marginLeft = 0f;
            pathLabel.style.marginRight = 0f;
            info.Add(pathLabel);

            var tagsLabel = new Label { name = "tags" };
            tagsLabel.style.fontSize = 10f;
            tagsLabel.style.color = SubtleColor;
            tagsLabel.style.whiteSpace = WhiteSpace.NoWrap;
            tagsLabel.style.overflow = Overflow.Hidden;
            tagsLabel.style.textOverflow = TextOverflow.Ellipsis;
            tagsLabel.style.marginTop = 1f;
            tagsLabel.style.marginBottom = 0f;
            tagsLabel.style.marginLeft = 0f;
            tagsLabel.style.marginRight = 0f;
            info.Add(tagsLabel);

            row.Add(info);
            return row;
        }

        private void BindEntryRow(VisualElement element, int index)
        {
            var image = element.Q<Image>("thumbImage");
            var placeholder = element.Q<Label>("thumbPlaceholder");
            var nameLabel = element.Q<Label>("name");
            var badge = element.Q<Label>("badge");
            var pathLabel = element.Q<Label>("path");
            var tagsLabel = element.Q<Label>("tags");

            if (index < 0 || index >= _filteredEntries.Count)
            {
                element.userData = null;
                element.tooltip = string.Empty;
                if (nameLabel != null) nameLabel.text = string.Empty;
                if (badge != null) badge.text = string.Empty;
                if (pathLabel != null) pathLabel.text = string.Empty;
                if (tagsLabel != null) tagsLabel.text = string.Empty;
                if (image != null)
                {
                    image.image = null;
                    image.style.display = DisplayStyle.None;
                }
                if (placeholder != null) placeholder.style.display = DisplayStyle.Flex;
                return;
            }

            var entry = _filteredEntries[index];
            element.userData = entry;

            var thumbnail = GetThumbnail(entry);
            if (image != null)
            {
                image.image = thumbnail;
                image.style.display = thumbnail != null ? DisplayStyle.Flex : DisplayStyle.None;
            }
            if (placeholder != null)
                placeholder.style.display = thumbnail == null ? DisplayStyle.Flex : DisplayStyle.None;

            if (nameLabel != null) nameLabel.text = DisplayName(entry);
            if (badge != null)
            {
                badge.text = SourceBadgeText();
                var color = SourceBadgeColor();
                badge.style.color = color;
                badge.style.backgroundColor = new Color(color.r, color.g, color.b, 0.2f);
            }

            if (pathLabel != null) pathLabel.text = FormatEntryLocation(entry);
            if (tagsLabel != null) tagsLabel.text = FormatEntryTags(entry, "  #", "#");

            var tooltip = new StringBuilder();
            tooltip.Append(DisplayName(entry));
            tooltip.Append(" (").Append(SourceBadgeText()).Append(')');
            if (!string.IsNullOrEmpty(entry.assetPath)) tooltip.Append('\n').Append(entry.assetPath);
            if (!string.IsNullOrEmpty(entry.hierarchyPath)) tooltip.Append('\n').Append(entry.hierarchyPath);
            var tagText = FormatEntryTags(entry, ", ", string.Empty);
            if (!string.IsNullOrEmpty(tagText)) tooltip.Append('\n').Append(tagText);
            element.tooltip = tooltip.ToString();
        }

        private void OnEntrySelectionChanged()
        {
            if (_suppressListEvents || _entryList == null) return;
            var index = _entryList.selectedIndex;
            _selectedEntryId = index >= 0 && index < _filteredEntries.Count ? _filteredEntries[index].id : string.Empty;
            UpdateDetail();
            UpdateActionState();
        }

        private AvatarUploadRegistryEntry? FindSelectedEntry()
        {
            if (string.IsNullOrEmpty(_selectedEntryId)) return null;
            foreach (var entry in _allEntries)
                if (string.Equals(entry.id, _selectedEntryId, StringComparison.Ordinal))
                    return entry;
            return null;
        }

        private void UpdateDetail()
        {
            if (_detailNameLabel == null || _detailMetaLabel == null || _detailTagsLabel == null) return;

            var entry = FindSelectedEntry();
            if (entry == null)
            {
                _detailNameLabel.text = AvatarUploaderText.L("label.avatar_uploader.detail.none.title",
                    "No avatar selected");
                _detailMetaLabel.text = AvatarUploaderText.L("label.avatar_uploader.detail.none.hint",
                    "Select an avatar in the list to view its details.");
                _detailTagsLabel.text = string.Empty;
                SetDetailThumbnail(null);
                return;
            }

            _detailNameLabel.text = DisplayName(entry);
            var badge = SourceBadgeText();
            var location = FormatEntryLocation(entry);
            _detailMetaLabel.text = badge + " · " + location;

            var tags = FormatEntryTags(entry, ", ", string.Empty);
            _detailTagsLabel.text = string.IsNullOrEmpty(tags)
                ? AvatarUploaderText.L("label.avatar_uploader.detail.tags_none", "Project tags: (none)")
                : AvatarUploaderText.Lf("label.avatar_uploader.detail.tags", "Project tags: {0}", tags);

            SetDetailThumbnail(GetThumbnail(entry));
        }

        private void SetDetailThumbnail(Texture2D? texture)
        {
            if (_detailThumbImage == null || _detailThumbPlaceholder == null) return;
            _detailThumbImage.image = texture;
            _detailThumbImage.style.display = texture != null ? DisplayStyle.Flex : DisplayStyle.None;
            _detailThumbPlaceholder.style.display = texture == null ? DisplayStyle.Flex : DisplayStyle.None;
        }

        private Texture2D? GetThumbnail(AvatarUploadRegistryEntry entry)
        {
            var path = entry.cachedThumbnailPath;
            if (string.IsNullOrEmpty(path)) return null;
            if (_thumbnailCache.TryGetValue(path, out var cached)) return cached;

            Texture2D? texture = null;
            var assetPath = NormalizeAssetPath(path);
            if (!string.IsNullOrEmpty(assetPath)) texture = AssetDatabase.LoadAssetAtPath<Texture2D>(assetPath);
            _thumbnailCache[path] = texture;
            return texture;
        }

        private static string NormalizeAssetPath(string path)
        {
            var normalized = path.Replace('\\', '/');
            if (normalized.StartsWith("Assets/", StringComparison.Ordinal) ||
                normalized.StartsWith("Packages/", StringComparison.Ordinal)) return normalized;
            if (!Path.IsPathRooted(normalized)) return normalized;

            try
            {
                var projectRoot = Path.GetFullPath(Path.Combine(Application.dataPath, "..")).Replace('\\', '/')
                    .TrimEnd('/');
                return normalized.StartsWith(projectRoot + "/", StringComparison.OrdinalIgnoreCase)
                    ? normalized.Substring(projectRoot.Length + 1)
                    : string.Empty;
            }
            catch (Exception)
            {
                return string.Empty;
            }
        }

        private void PingSelected()
        {
            var entry = FindSelectedEntry();
            if (entry == null) return;

            var assetPath = NormalizeAssetPath(entry.assetPath ?? string.Empty);
            var asset = string.IsNullOrEmpty(assetPath) ? null : AssetDatabase.LoadMainAssetAtPath(assetPath);
            if (asset != null)
            {
                Selection.activeObject = asset;
                EditorGUIUtility.PingObject(asset);
                return;
            }

            // Fall back to resolving the component (for example a scene object in an open scene).
            try
            {
                var settings = AvatarUploadRegistryStore.ResolveEntry(entry);
                if (settings != null)
                {
                    Selection.activeObject = settings.gameObject;
                    EditorGUIUtility.PingObject(settings.gameObject);
                    return;
                }
            }
            catch (Exception e)
            {
                Utils.LogWarning(nameof(AvatarBatchUploaderWindow),
                    $"Could not resolve avatar entry '{entry.id}': {e.Message}");
            }

            SetActionStatus(AvatarUploaderText.Lf("label.avatar_uploader.status.asset_not_found",
                "Asset not found: {0}", string.IsNullOrEmpty(entry.assetPath) ? entry.id : entry.assetPath));
        }

        private static string DisplayName(AvatarUploadRegistryEntry entry)
        {
            if (!string.IsNullOrEmpty(entry.cachedAvatarName)) return entry.cachedAvatarName;
            if (!string.IsNullOrEmpty(entry.assetPath))
            {
                var name = Path.GetFileNameWithoutExtension(entry.assetPath.Replace('\\', '/'));
                if (!string.IsNullOrEmpty(name)) return name;
            }
            return string.IsNullOrEmpty(entry.id)
                ? AvatarUploaderText.L("label.avatar_uploader.row.unnamed", "Unnamed Avatar")
                : entry.id;
        }

        private static string FormatEntryLocation(AvatarUploadRegistryEntry entry)
        {
            var path = string.IsNullOrEmpty(entry.assetPath)
                ? AvatarUploaderText.L("label.avatar_uploader.detail.no_path", "(no asset path)")
                : entry.assetPath;
            if (string.IsNullOrEmpty(entry.hierarchyPath))
                return path;
            return AvatarUploaderText.Lf("label.avatar_uploader.row.scene_path", "{0} · {1}", path, entry.hierarchyPath);
        }

        private static string FormatEntryTags(AvatarUploadRegistryEntry entry, string separator, string prefix)
        {
            if (entry.cachedProjectTags == null || entry.cachedProjectTags.Count == 0) return string.Empty;
            var tags = new List<string>();
            foreach (var tag in entry.cachedProjectTags)
                if (!string.IsNullOrWhiteSpace(tag))
                    tags.Add(prefix + tag.Trim());
            return string.Join(separator, tags);
        }

        private static string SourceBadgeText() =>
            AvatarUploaderText.L("label.avatar_uploader.badge.scene", "Scene");

        private static Color SourceBadgeColor() => new(0.90f, 0.64f, 0.34f, 1f);

        // ---------- upload column ----------

        private VisualElement CreateUploadColumn()
        {
            var right = new VisualElement();
            right.style.width = 300f;
            right.style.flexShrink = 0f;
            right.style.flexDirection = FlexDirection.Column;
            right.style.minHeight = 0f;

            var card = new VisualElement();
            card.AddToClassList("yky-card");
            card.style.flexDirection = FlexDirection.Column;
            card.style.flexShrink = 0f;
            card.style.marginTop = 0f;
            card.style.marginBottom = 0f;

            card.Add(CreateCardTitle("label.avatar_uploader.targets.title", "Upload Targets", true));

            var supportedPlatforms = new List<AvatarUploadPlatform>();
            foreach (var platform in AllPlatforms)
                if (AvatarBatchUploadService.PlatformSupported(platform))
                    supportedPlatforms.Add(platform);

            var activeRaw = AvatarBatchUploadService.ActiveBuildTargetPlatformName ?? string.Empty;
            var activePlatform = ParseActivePlatform(activeRaw);
            var initial = new HashSet<AvatarUploadPlatform>();
            if (supportedPlatforms.Contains(AvatarUploadPlatform.Windows)) initial.Add(AvatarUploadPlatform.Windows);
            if (activePlatform.HasValue && supportedPlatforms.Contains(activePlatform.Value))
                initial.Add(activePlatform.Value);
            if (initial.Count == 0 && supportedPlatforms.Count > 0) initial.Add(supportedPlatforms[0]);

            var platformRow = new VisualElement();
            platformRow.style.flexDirection = FlexDirection.Row;
            platformRow.style.alignItems = Align.Center;
            platformRow.style.justifyContent = Justify.SpaceBetween;
            foreach (var platform in AllPlatforms)
            {
                var supported = supportedPlatforms.Contains(platform);
                var row = new PlatformToggle(platform, CreatePlatformButton(platform, supported))
                {
                    Selected = supported && initial.Contains(platform),
                    Supported = supported
                };
                ApplyPlatformButtonStyle(row);
                BindPlatformButton(row);
                _platformRows.Add(row);
                platformRow.Add(row.Button);
            }
            if (_platformRows.Count > 0)
                _platformRows[_platformRows.Count - 1].Button.style.marginRight = 0f;
            card.Add(platformRow);

            _platformSummaryLabel = new Label();
            _platformSummaryLabel.style.fontSize = 10f;
            _platformSummaryLabel.style.color = MutedColor;
            _platformSummaryLabel.style.whiteSpace = WhiteSpace.Normal;
            _platformSummaryLabel.style.marginTop = 2f;
            _platformSummaryLabel.style.marginBottom = 2f;
            _platformSummaryLabel.style.marginLeft = 0f;
            _platformSummaryLabel.style.marginRight = 0f;
            card.Add(_platformSummaryLabel);
            UpdatePlatformSummary();

            _platformHintLabel = new Label(AvatarUploaderText.L("label.avatar_uploader.targets.hint",
                "Disabled platforms have no Unity build support module installed."));
            _platformHintLabel.AddToClassList("yky-hint");
            _platformHintLabel.style.marginTop = 2f;
            _platformHintLabel.style.marginBottom = 2f;
            _platformHintLabel.style.whiteSpace = WhiteSpace.Normal;
            _platformHintLabel.style.display = supportedPlatforms.Count < AllPlatforms.Length
                ? DisplayStyle.Flex
                : DisplayStyle.None;
            card.Add(_platformHintLabel);

            card.Add(CreateCardTitle("label.avatar_uploader.options.title", "Options", false));

            _continueOnErrorToggle = new Toggle(AvatarUploaderText.L("label.avatar_uploader.options.continue_on_error",
                "Continue on error"))
            {
                value = true
            };
            _continueOnErrorToggle.tooltip = AvatarUploaderText.L(
                "label.avatar_uploader.options.continue_on_error_tooltip",
                "Keep uploading the remaining avatars when one avatar fails");
            _continueOnErrorToggle.style.marginTop = 0f;
            _continueOnErrorToggle.style.marginBottom = 0f;
            card.Add(_continueOnErrorToggle);

            _rollbackToggle = new Toggle(AvatarUploaderText.L("label.avatar_uploader.options.rollback_platform",
                "Rollback build platform"))
            {
                value = true
            };
            _rollbackToggle.tooltip = AvatarUploaderText.L("label.avatar_uploader.options.rollback_platform_tooltip",
                "Restore the active build target platform after the batch finishes");
            _rollbackToggle.style.marginTop = 0f;
            _rollbackToggle.style.marginBottom = 0f;
            card.Add(_rollbackToggle);

            var fieldsRow = new VisualElement();
            fieldsRow.style.flexDirection = FlexDirection.Row;
            fieldsRow.style.alignItems = Align.Center;
            fieldsRow.style.marginTop = 4f;

            var retryLabel = CreateFieldCaption("label.avatar_uploader.options.retry", "Retry count");
            retryLabel.tooltip = AvatarUploaderText.L("label.avatar_uploader.options.retry_tooltip",
                "Number of retries for a failed avatar upload (0-10)");
            fieldsRow.Add(retryLabel);

            _retryField = new IntegerField { value = 2 };
            _retryField.tooltip = retryLabel.tooltip;
            _retryField.style.width = 48f;
            _retryField.style.marginTop = 0f;
            _retryField.style.marginBottom = 0f;
            _retryField.style.marginLeft = 0f;
            _retryField.style.marginRight = 8f;
            _retryField.style.flexShrink = 0f;
            fieldsRow.Add(_retryField);

            var delayLabel = CreateFieldCaption("label.avatar_uploader.options.delay", "Delay (s)");
            delayLabel.tooltip = AvatarUploaderText.L("label.avatar_uploader.options.delay_tooltip",
                "Delay in seconds between uploads and retries");
            fieldsRow.Add(delayLabel);

            _delayField = new FloatField { value = 1f };
            _delayField.tooltip = delayLabel.tooltip;
            _delayField.style.width = 52f;
            _delayField.style.marginTop = 0f;
            _delayField.style.marginBottom = 0f;
            _delayField.style.marginLeft = 0f;
            _delayField.style.marginRight = 0f;
            _delayField.style.flexShrink = 0f;
            fieldsRow.Add(_delayField);
            card.Add(fieldsRow);

            _deferRetriesToggle = new Toggle(AvatarUploaderText.L(
                "label.avatar_uploader.options.defer_retries", "Defer failed avatars to retry pass"))
            {
                value = true
            };
            _deferRetriesToggle.tooltip = AvatarUploaderText.L(
                "label.avatar_uploader.options.defer_retries_tooltip",
                "Finish uploading every avatar once, then retry failed avatars in a second pass");
            _deferRetriesToggle.style.marginTop = 2f;
            _deferRetriesToggle.style.marginBottom = 0f;
            card.Add(_deferRetriesToggle);

            _autoCaptureToggle = new Toggle(AvatarUploaderText.L(
                "label.avatar_uploader.options.auto_capture_thumbnail", "Auto capture thumbnail on upload"))
            {
                value = true
            };
            _autoCaptureToggle.tooltip = AvatarUploaderText.L(
                "label.avatar_uploader.options.auto_capture_thumbnail_tooltip",
                "Automatically capture a fresh thumbnail from the assigned capture camera before uploading");
            _autoCaptureToggle.style.marginTop = 0f;
            _autoCaptureToggle.style.marginBottom = 0f;
            card.Add(_autoCaptureToggle);

            _startButton = new Button(StartUpload)
            {
                text = AvatarUploaderText.Lf("label.avatar_uploader.action.start", "Upload {0} Avatars", 0)
            };
            _startButton.AddToClassList("yky-button--primary");
            _startButton.style.height = 26f;
            _startButton.style.marginTop = 8f;
            _startButton.style.marginBottom = 6f;
            _startButton.style.marginLeft = 0f;
            _startButton.style.marginRight = 0f;
            _startButton.style.flexShrink = 0f;
            card.Add(_startButton);

            var track = new VisualElement();
            track.style.height = 8f;
            track.style.flexShrink = 0f;
            track.style.marginBottom = 6f;
            track.style.backgroundColor = new Color(1f, 1f, 1f, 0.14f);
            track.style.overflow = Overflow.Hidden;
            SetCornerRadius(track, 4f);

            _progressFill = new VisualElement();
            _progressFill.style.height = Length.Percent(100f);
            _progressFill.style.width = Length.Percent(0f);
            _progressFill.style.backgroundColor = YkyTheme.Accent;
            SetCornerRadius(_progressFill, 4f);
            track.Add(_progressFill);
            card.Add(track);

            _progressMessageLabel = new Label();
            _progressMessageLabel.style.fontSize = 11f;
            _progressMessageLabel.style.whiteSpace = WhiteSpace.Normal;
            _progressMessageLabel.style.marginTop = 0f;
            _progressMessageLabel.style.marginBottom = 2f;
            _progressMessageLabel.style.marginLeft = 0f;
            _progressMessageLabel.style.marginRight = 0f;
            card.Add(_progressMessageLabel);

            _progressDetailLabel = new Label();
            _progressDetailLabel.AddToClassList("yky-hint");
            _progressDetailLabel.style.marginTop = 0f;
            _progressDetailLabel.style.marginBottom = 2f;
            _progressDetailLabel.style.display = DisplayStyle.None;
            card.Add(_progressDetailLabel);

            var progressFooter = new VisualElement();
            progressFooter.style.flexDirection = FlexDirection.Row;
            progressFooter.style.alignItems = Align.Center;

            _progressCountLabel = new Label();
            _progressCountLabel.style.fontSize = 10f;
            _progressCountLabel.style.color = MutedColor;
            _progressCountLabel.style.marginTop = 0f;
            _progressCountLabel.style.marginBottom = 0f;
            _progressCountLabel.style.marginLeft = 0f;
            _progressCountLabel.style.marginRight = 0f;
            progressFooter.Add(_progressCountLabel);

            card.Add(progressFooter);

            _abortButtonsRow = new VisualElement();
            _abortButtonsRow.style.flexDirection = FlexDirection.Row;
            _abortButtonsRow.style.alignItems = Align.Center;
            _abortButtonsRow.style.marginTop = 2f;
            _abortButtonsRow.style.display = DisplayStyle.None;

            _abortAfterCurrentButton = new Button(RequestAbortAfterCurrent)
            {
                text = AvatarUploaderText.L("label.avatar_uploader.action.abort_after_current",
                    "Abort After Current")
            };
            _abortAfterCurrentButton.AddToClassList("yky-button--small");
            _abortAfterCurrentButton.tooltip = AvatarUploaderText.L(
                "label.avatar_uploader.action.abort_after_current_tooltip",
                "Finish uploading the current avatar, then stop the batch upload");
            _abortAfterCurrentButton.style.flexGrow = 1f;
            _abortAfterCurrentButton.style.flexBasis = 0f;
            _abortAfterCurrentButton.style.flexShrink = 1f;
            _abortAfterCurrentButton.style.minWidth = 0f;
            _abortAfterCurrentButton.style.marginTop = 0f;
            _abortAfterCurrentButton.style.marginBottom = 0f;
            _abortAfterCurrentButton.style.marginLeft = 0f;
            _abortAfterCurrentButton.style.marginRight = 3f;
            _abortAfterCurrentButton.style.display = DisplayStyle.None;
            _abortButtonsRow.Add(_abortAfterCurrentButton);

            _abortImmediateButton = new Button(RequestAbortImmediate)
            {
                text = AvatarUploaderText.L("label.avatar_uploader.action.abort_immediate", "Abort Immediately")
            };
            _abortImmediateButton.AddToClassList("yky-button--small");
            _abortImmediateButton.tooltip = AvatarUploaderText.L(
                "label.avatar_uploader.action.abort_immediate_tooltip",
                "Stop the batch upload at the next safe point without interrupting blocking SDK work");
            _abortImmediateButton.style.flexGrow = 1f;
            _abortImmediateButton.style.flexBasis = 0f;
            _abortImmediateButton.style.flexShrink = 1f;
            _abortImmediateButton.style.minWidth = 0f;
            _abortImmediateButton.style.marginTop = 0f;
            _abortImmediateButton.style.marginBottom = 0f;
            _abortImmediateButton.style.marginLeft = 3f;
            _abortImmediateButton.style.marginRight = 0f;
            _abortImmediateButton.style.display = DisplayStyle.None;
            _abortButtonsRow.Add(_abortImmediateButton);
            card.Add(_abortButtonsRow);

            right.Add(card);
            return right;
        }

        private static Label CreateCardTitle(string key, string fallback, bool first)
        {
            var label = new Label(AvatarUploaderText.L(key, fallback));
            label.AddToClassList("yky-section");
            label.style.marginTop = first ? 0f : 8f;
            label.style.marginBottom = 4f;
            return label;
        }

        private static Label CreateFieldCaption(string key, string fallback)
        {
            var label = new Label(AvatarUploaderText.L(key, fallback));
            label.style.fontSize = 10f;
            label.style.color = MutedColor;
            label.style.marginTop = 0f;
            label.style.marginBottom = 0f;
            label.style.marginLeft = 0f;
            label.style.marginRight = 4f;
            return label;
        }

        private Button CreatePlatformButton(AvatarUploadPlatform platform, bool supported)
        {
            var displayName = PlatformDisplayName(platform);
            var button = new Button();
            button.style.height = 26f;
            button.style.marginTop = 0f;
            button.style.marginBottom = 0f;
            button.style.marginLeft = 0f;
            button.style.marginRight = 6f;
            button.style.flexGrow = 1f;
            button.style.flexBasis = 0f;
            button.style.minWidth = 0f;
            button.style.paddingLeft = 4f;
            button.style.paddingRight = 4f;
            button.style.unityTextAlign = TextAnchor.MiddleCenter;
            button.tooltip = supported
                ? AvatarUploaderText.L("label.avatar_uploader.targets.toggle_tooltip",
                    "Click to include or exclude this platform from the upload")
                : AvatarUploaderText.Lf("label.avatar_uploader.targets.unsupported_tooltip",
                    "Build support for {0} is not installed.", displayName);
            return button;
        }

        private void BindPlatformButton(PlatformToggle row)
        {
            var button = row.Button;
            button.clicked += () => OnPlatformToggleClicked(row);
            button.RegisterCallback<MouseEnterEvent>(_ =>
            {
                if (!button.enabledSelf) return;
                SetPlatformButtonBorder(button, YkyTheme.Accent);
            });
            button.RegisterCallback<MouseLeaveEvent>(_ => ApplyPlatformButtonStyle(row));
        }

        private void OnPlatformToggleClicked(PlatformToggle row)
        {
            if (IsBatchBusy() || !row.Supported) return;
            row.Selected = !row.Selected;
            ApplyPlatformButtonStyle(row);
            UpdatePlatformSummary();
            UpdateActionState();
        }

        private static void ApplyPlatformButtonStyle(PlatformToggle row)
        {
            var button = row.Button;
            var displayName = PlatformDisplayName(row.Platform);
            if (row.Selected && row.Supported)
            {
                button.text = "✓ " + displayName;
                button.style.backgroundColor = YkyTheme.Accent;
                button.style.color = Color.white;
                button.style.unityFontStyleAndWeight = FontStyle.Bold;
                SetPlatformButtonBorder(button, YkyTheme.Accent);
            }
            else
            {
                button.text = displayName;
                button.style.backgroundColor = new Color(1f, 1f, 1f, 0.08f);
                button.style.color = row.Supported ? Color.white : MutedColor;
                button.style.unityFontStyleAndWeight = FontStyle.Normal;
                SetPlatformButtonBorder(button, new Color(1f, 1f, 1f, 0.18f));
            }

            button.style.opacity = row.Supported ? 1f : 0.55f;
        }

        private static void SetPlatformButtonBorder(Button button, Color color)
        {
            button.style.borderTopWidth = 1f;
            button.style.borderBottomWidth = 1f;
            button.style.borderLeftWidth = 1f;
            button.style.borderRightWidth = 1f;
            button.style.borderTopColor = color;
            button.style.borderBottomColor = color;
            button.style.borderLeftColor = color;
            button.style.borderRightColor = color;
        }

        private void UpdatePlatformSummary()
        {
            if (_platformSummaryLabel == null) return;
            var selectedNames = new List<string>();
            foreach (var row in _platformRows)
            {
                if (!row.Selected || !row.Supported) continue;
                selectedNames.Add(PlatformDisplayName(row.Platform));
            }

            _platformSummaryLabel.text = selectedNames.Count > 0
                ? AvatarUploaderText.Lf("label.avatar_uploader.targets.selected", "Selected: {0}",
                    string.Join(", ", selectedNames))
                : AvatarUploaderText.L("label.avatar_uploader.targets.selected_none", "Selected: (none)");
        }

        private static string PlatformDisplayName(AvatarUploadPlatform platform) => platform switch
        {
            AvatarUploadPlatform.Windows => AvatarUploaderText.L("label.avatar_uploader.targets.windows", "Windows"),
            AvatarUploadPlatform.Android => AvatarUploaderText.L("label.avatar_uploader.targets.android", "Android"),
            AvatarUploadPlatform.iOS => AvatarUploaderText.L("label.avatar_uploader.targets.ios", "iOS"),
            _ => platform.ToString()
        };

        private static AvatarUploadPlatform? ParseActivePlatform(string? name)
        {
            var text = (name ?? string.Empty).Trim();
            if (text.Length == 0) return null;
            if (text.IndexOf("windows", StringComparison.OrdinalIgnoreCase) >= 0) return AvatarUploadPlatform.Windows;
            if (text.IndexOf("android", StringComparison.OrdinalIgnoreCase) >= 0) return AvatarUploadPlatform.Android;
            if (text.IndexOf("ios", StringComparison.OrdinalIgnoreCase) >= 0) return AvatarUploadPlatform.iOS;
            return null;
        }

        private List<AvatarUploadPlatform> GetSelectedPlatforms()
        {
            var selected = new List<AvatarUploadPlatform>();
            foreach (var row in _platformRows)
            {
                if (!row.Selected) continue;
                if (!AvatarBatchUploadService.PlatformSupported(row.Platform)) continue;
                selected.Add(row.Platform);
            }
            return selected;
        }

        private static bool IsBatchBusy()
        {
            var status = AvatarBatchUploadService.Status;
            return AvatarBatchUploadService.IsUploading ||
                   status == AvatarBatchUploadStatus.Running ||
                   status == AvatarBatchUploadStatus.Cancelling;
        }

        private void StartUpload()
        {
            if (IsBatchBusy()) return;

            var entryIds = new List<string>();
            foreach (var entry in _filteredEntries)
                if (!string.IsNullOrEmpty(entry.id) && !entryIds.Contains(entry.id))
                    entryIds.Add(entry.id);

            var platforms = GetSelectedPlatforms();
            if (entryIds.Count == 0 || platforms.Count == 0) return;

            var retryCount = _retryField != null ? Mathf.Clamp(_retryField.value, 0, 10) : 2;
            var delayValue = _delayField != null ? _delayField.value : 1f;
            if (float.IsNaN(delayValue) || float.IsInfinity(delayValue)) delayValue = 1f;
            var delaySeconds = Mathf.Clamp(delayValue, 0f, 60f);

            var options = new AvatarBatchUploadOptions
            {
                entryIds = entryIds,
                platforms = platforms,
                continueUploadOnError = _continueOnErrorToggle == null || _continueOnErrorToggle.value,
                rollbackPlatform = _rollbackToggle == null || _rollbackToggle.value,
                retryCount = retryCount,
                delayMilliseconds = Mathf.RoundToInt(delaySeconds * 1000f),
                deferFailedRetries = _deferRetriesToggle == null || _deferRetriesToggle.value,
                autoCaptureThumbnail = _autoCaptureToggle == null || _autoCaptureToggle.value
            };

            try
            {
                AvatarBatchUploadService.Start(options);
                SetActionStatus(string.Empty);
            }
            catch (Exception e)
            {
                Utils.LogError(nameof(AvatarBatchUploaderWindow),
                    $"Failed to start batch upload: {e.Message}\n{e.StackTrace}");
                SetActionStatus(AvatarUploaderText.Lf("label.avatar_uploader.status.start_failed",
                    "Could not start upload: {0}", e.Message));
            }

            _serviceDirty = true;
            SyncServiceState();
        }

        private void RequestAbortAfterCurrent()
        {
            if (!IsBatchBusy()) return;
            try
            {
                AvatarBatchUploadService.RequestAbortAfterCurrent();
            }
            catch (Exception e)
            {
                Utils.LogError(nameof(AvatarBatchUploaderWindow),
                    $"Failed to request abort after current avatar: {e.Message}\n{e.StackTrace}");
                SetActionStatus(AvatarUploaderText.Lf("label.avatar_uploader.status.abort_failed",
                    "Could not request abort: {0}", e.Message));
            }

            _serviceDirty = true;
            SyncServiceState();
        }

        private void RequestAbortImmediate()
        {
            if (!IsBatchBusy()) return;
            try
            {
                AvatarBatchUploadService.RequestAbortImmediate();
            }
            catch (Exception e)
            {
                Utils.LogError(nameof(AvatarBatchUploaderWindow),
                    $"Failed to request immediate abort: {e.Message}\n{e.StackTrace}");
                SetActionStatus(AvatarUploaderText.Lf("label.avatar_uploader.status.abort_failed",
                    "Could not request abort: {0}", e.Message));
            }

            _serviceDirty = true;
            SyncServiceState();
        }

        // ---------- results ----------

        private VisualElement CreateResultsCard()
        {
            var card = new VisualElement();
            card.AddToClassList("yky-card");
            card.style.flexDirection = FlexDirection.Column;
            card.style.flexShrink = 0f;
            card.style.height = 140f;
            card.style.marginTop = 0f;
            card.style.marginBottom = 0f;
            card.style.paddingTop = 6f;
            card.style.paddingBottom = 6f;
            card.style.paddingLeft = 8f;
            card.style.paddingRight = 8f;

            var header = new VisualElement();
            header.style.flexDirection = FlexDirection.Row;
            header.style.alignItems = Align.Center;
            header.style.flexShrink = 0f;
            header.style.marginBottom = 2f;

            _resultsSummaryLabel = new Label();
            _resultsSummaryLabel.style.fontSize = 11f;
            _resultsSummaryLabel.style.unityFontStyleAndWeight = FontStyle.Bold;
            _resultsSummaryLabel.style.flexGrow = 1f;
            _resultsSummaryLabel.style.flexShrink = 1f;
            _resultsSummaryLabel.style.minWidth = 0f;
            _resultsSummaryLabel.style.whiteSpace = WhiteSpace.NoWrap;
            _resultsSummaryLabel.style.overflow = Overflow.Hidden;
            _resultsSummaryLabel.style.textOverflow = TextOverflow.Ellipsis;
            _resultsSummaryLabel.style.marginTop = 0f;
            _resultsSummaryLabel.style.marginBottom = 0f;
            _resultsSummaryLabel.style.marginLeft = 0f;
            _resultsSummaryLabel.style.marginRight = 6f;
            header.Add(_resultsSummaryLabel);

            _copyLogButton = new Button(CopyLog)
            {
                text = AvatarUploaderText.L("label.avatar_uploader.results.copy", "Copy Log")
            };
            _copyLogButton.AddToClassList("yky-button--small");
            _copyLogButton.tooltip = AvatarUploaderText.L("label.avatar_uploader.results.copy_tooltip",
                "Copy the upload results to the clipboard");
            _copyLogButton.style.flexShrink = 0f;
            header.Add(_copyLogButton);
            card.Add(header);

            var body = new VisualElement();
            body.style.flexDirection = FlexDirection.Column;
            body.style.flexGrow = 1f;
            body.style.flexShrink = 1f;
            body.style.minHeight = 0f;

            _resultsListView = new ListView
            {
                itemsSource = _displayedResults,
                fixedItemHeight = ResultRowHeight,
                virtualizationMethod = CollectionVirtualizationMethod.FixedHeight,
                showAlternatingRowBackgrounds = AlternatingRowBackground.None,
                makeItem = CreateResultRow,
                bindItem = BindResultRow
            };
            _resultsListView.AddToClassList("yky-list");
            _resultsListView.style.flexGrow = 1f;
            _resultsListView.style.flexShrink = 1f;
            _resultsListView.style.minHeight = 0f;
            _resultsListView.style.marginTop = 0f;
            _resultsListView.style.marginBottom = 0f;
            body.Add(_resultsListView);

            _resultsEmptyLabel = new Label(AvatarUploaderText.L("label.avatar_uploader.results.empty",
                "Upload results will appear here."));
            _resultsEmptyLabel.AddToClassList("yky-list-empty");
            _resultsEmptyLabel.style.whiteSpace = WhiteSpace.Normal;
            body.Add(_resultsEmptyLabel);

            card.Add(body);
            return card;
        }

        private static VisualElement CreateResultRow()
        {
            var row = new VisualElement();
            row.style.flexDirection = FlexDirection.Row;
            row.style.alignItems = Align.Center;
            row.style.height = ResultRowHeight;
            row.style.paddingLeft = 8f;
            row.style.paddingRight = 8f;
            row.style.borderBottomWidth = 1f;
            row.style.borderBottomColor = RowDividerColor;

            var badge = new Label { name = "status" };
            badge.style.minWidth = 62f;
            badge.style.height = 18f;
            badge.style.flexShrink = 0f;
            badge.style.marginTop = 0f;
            badge.style.marginBottom = 0f;
            badge.style.marginLeft = 0f;
            badge.style.marginRight = 8f;
            badge.style.fontSize = 9f;
            badge.style.unityFontStyleAndWeight = FontStyle.Bold;
            badge.style.unityTextAlign = TextAnchor.MiddleCenter;
            SetCornerRadius(badge, 3f);
            row.Add(badge);

            var content = new VisualElement { name = "content" };
            content.style.flexDirection = FlexDirection.Column;
            content.style.justifyContent = Justify.Center;
            content.style.flexGrow = 1f;
            content.style.flexShrink = 1f;
            content.style.minWidth = 0f;

            var title = new Label { name = "title" };
            title.style.fontSize = 11f;
            title.style.unityFontStyleAndWeight = FontStyle.Bold;
            title.style.whiteSpace = WhiteSpace.NoWrap;
            title.style.overflow = Overflow.Hidden;
            title.style.textOverflow = TextOverflow.Ellipsis;
            title.style.marginTop = 0f;
            title.style.marginBottom = 0f;
            title.style.marginLeft = 0f;
            title.style.marginRight = 0f;
            content.Add(title);

            var detail = new Label { name = "detail" };
            detail.style.fontSize = 10f;
            detail.style.color = MutedColor;
            detail.style.whiteSpace = WhiteSpace.NoWrap;
            detail.style.overflow = Overflow.Hidden;
            detail.style.textOverflow = TextOverflow.Ellipsis;
            detail.style.marginTop = 0f;
            detail.style.marginBottom = 0f;
            detail.style.marginLeft = 0f;
            detail.style.marginRight = 0f;
            content.Add(detail);
            row.Add(content);

            return row;
        }

        private void BindResultRow(VisualElement element, int index)
        {
            var badge = element.Q<Label>("status");
            var title = element.Q<Label>("title");
            var detail = element.Q<Label>("detail");

            if (index < 0 || index >= _displayedResults.Count)
            {
                element.tooltip = string.Empty;
                if (badge != null) badge.text = string.Empty;
                if (title != null) title.text = string.Empty;
                if (detail != null) detail.text = string.Empty;
                return;
            }

            var result = _displayedResults[index];
            var kind = ClassifyResult(result);
            var color = ResultKindColor(kind);

            if (badge != null)
            {
                badge.text = ResultKindLabel(kind);
                badge.style.color = color;
                badge.style.backgroundColor = new Color(color.r, color.g, color.b, 0.18f);
            }

            var avatarName = string.IsNullOrEmpty(result.avatarName) ? result.entryId : result.avatarName;
            var platform = PlatformDisplayName(result.platform);
            if (title != null)
                title.text = AvatarUploaderText.Lf("label.avatar_uploader.result.item_title", "{0} · {1}",
                    avatarName, platform);

            var blueprint = result.blueprintId ?? string.Empty;
            var message = result.message ?? string.Empty;
            string detailText;
            if (kind == ResultKind.Success)
            {
                if (!string.IsNullOrEmpty(blueprint))
                    detailText = AvatarUploaderText.Lf("label.avatar_uploader.result.blueprint",
                        "Blueprint: {0}", blueprint);
                else
                    detailText = message;
                if (!string.IsNullOrEmpty(blueprint) && !string.IsNullOrEmpty(message))
                    detailText += " · " + message;
            }
            else
            {
                detailText = !string.IsNullOrEmpty(message)
                    ? message
                    : AvatarUploaderText.L("label.avatar_uploader.result.unknown_error", "Unknown error");
            }

            if (detail != null) detail.text = detailText;
            element.tooltip = detailText;
        }

        private void UpdateResults()
        {
            var latest = AvatarBatchUploadService.Results;
            if (ResultsChanged(latest))
            {
                _displayedResults.Clear();
                if (latest != null)
                    foreach (var result in latest)
                        if (result != null)
                            _displayedResults.Add(result);

                if (_resultsListView != null)
                {
                    _resultsListView.itemsSource = _displayedResults;
                    _resultsListView.Rebuild();
                }
            }

            var succeeded = 0;
            var failed = 0;
            var skipped = 0;
            var cancelled = 0;
            foreach (var result in _displayedResults)
            {
                switch (ClassifyResult(result))
                {
                    case ResultKind.Success:
                        succeeded++;
                        break;
                    case ResultKind.Failed:
                        failed++;
                        break;
                    case ResultKind.Cancelled:
                        cancelled++;
                        break;
                    default:
                        skipped++;
                        break;
                }
            }

            var hasResults = _displayedResults.Count > 0;
            if (_resultsSummaryLabel != null)
            {
                _resultsSummaryLabel.text = hasResults
                    ? AvatarUploaderText.Lf("label.avatar_uploader.results.summary",
                        "Results: {0} succeeded, {1} failed, {2} skipped, {3} cancelled",
                        succeeded, failed, skipped, cancelled)
                    : AvatarUploaderText.L("label.avatar_uploader.results.title", "Results");
            }

            if (_resultsListView != null)
                _resultsListView.style.display = hasResults ? DisplayStyle.Flex : DisplayStyle.None;
            if (_resultsEmptyLabel != null)
                _resultsEmptyLabel.style.display = hasResults ? DisplayStyle.None : DisplayStyle.Flex;
            if (_copyLogButton != null) _copyLogButton.SetEnabled(hasResults);
        }

        private bool ResultsChanged(IReadOnlyList<AvatarUploadItemResult> latest)
        {
            if (latest == null) return _displayedResults.Count > 0;
            if (latest.Count != _displayedResults.Count) return true;

            for (var i = 0; i < latest.Count; i++)
            {
                var next = latest[i];
                var current = _displayedResults[i];
                if (ReferenceEquals(next, current)) continue;
                if (next == null) return true;
                if (!string.Equals(next.entryId, current.entryId, StringComparison.Ordinal) ||
                    !string.Equals(next.avatarName, current.avatarName, StringComparison.Ordinal) ||
                    next.platform != current.platform ||
                    next.success != current.success ||
                    next.skipped != current.skipped ||
                    !string.Equals(next.message, current.message, StringComparison.Ordinal) ||
                    !string.Equals(next.blueprintId, current.blueprintId, StringComparison.Ordinal))
                    return true;
            }

            return false;
        }

        private static ResultKind ClassifyResult(AvatarUploadItemResult result)
        {
            if (result.success) return ResultKind.Success;
            var message = result.message;
            if (!string.IsNullOrEmpty(message) &&
                (message.IndexOf("cancel", StringComparison.OrdinalIgnoreCase) >= 0 ||
                 message.IndexOf("abort", StringComparison.OrdinalIgnoreCase) >= 0))
                return ResultKind.Cancelled;
            return result.skipped ? ResultKind.Skipped : ResultKind.Failed;
        }

        private static Color ResultKindColor(ResultKind kind) => kind switch
        {
            ResultKind.Success => SuccessColor,
            ResultKind.Cancelled => WarningColor,
            ResultKind.Skipped => MutedColor,
            _ => ErrorColor
        };

        private static string ResultKindLabel(ResultKind kind) => kind switch
        {
            ResultKind.Success => AvatarUploaderText.L("label.avatar_uploader.result.success", "Success"),
            ResultKind.Cancelled => AvatarUploaderText.L("label.avatar_uploader.result.cancelled", "Cancelled"),
            ResultKind.Skipped => AvatarUploaderText.L("label.avatar_uploader.result.skipped", "Skipped"),
            _ => AvatarUploaderText.L("label.avatar_uploader.result.failed", "Failed")
        };

        private void CopyLog()
        {
            if (_displayedResults.Count == 0)
            {
                SetActionStatus(AvatarUploaderText.L("label.avatar_uploader.status.no_log",
                    "There is no upload log to copy yet."));
                return;
            }

            var builder = new StringBuilder();
            builder.AppendLine(AvatarUploaderText.L("label.avatar_uploader.log.title", "Avatar Batch Upload Log"));
            builder.AppendLine(AvatarUploaderText.Lf("label.avatar_uploader.log.generated", "Generated: {0}",
                DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture)));
            builder.AppendLine();

            foreach (var result in _displayedResults)
            {
                var kind = ClassifyResult(result);
                var avatarName = string.IsNullOrEmpty(result.avatarName) ? result.entryId : result.avatarName;
                var platform = PlatformDisplayName(result.platform);
                var message = result.message ?? string.Empty;
                var blueprint = result.blueprintId ?? string.Empty;

                switch (kind)
                {
                    case ResultKind.Success:
                        var successSuffix = string.IsNullOrEmpty(blueprint)
                            ? string.Empty
                            : AvatarUploaderText.Lf("label.avatar_uploader.log.blueprint_suffix",
                                " - Blueprint: {0}", blueprint);
                        builder.AppendLine(AvatarUploaderText.Lf("label.avatar_uploader.log.line_success",
                            "[Success] {0} ({1}){2}", avatarName, platform, successSuffix));
                        break;
                    case ResultKind.Cancelled:
                        builder.AppendLine(AvatarUploaderText.Lf("label.avatar_uploader.log.line_cancelled",
                            "[Cancelled] {0} ({1}){2}", avatarName, platform, FormatLogMessageSuffix(message)));
                        break;
                    case ResultKind.Skipped:
                        builder.AppendLine(AvatarUploaderText.Lf("label.avatar_uploader.log.line_skipped",
                            "[Skipped] {0} ({1}){2}", avatarName, platform, FormatLogMessageSuffix(message)));
                        break;
                    default:
                        builder.AppendLine(AvatarUploaderText.Lf("label.avatar_uploader.log.line_failed",
                            "[Failed] {0} ({1}): {2}", avatarName, platform,
                            string.IsNullOrEmpty(message)
                                ? AvatarUploaderText.L("label.avatar_uploader.result.unknown_error", "Unknown error")
                                : message));
                        break;
                }
            }

            EditorGUIUtility.systemCopyBuffer = builder.ToString();
            SetActionStatus(AvatarUploaderText.L("label.avatar_uploader.status.copied",
                "Upload log copied to clipboard."));
        }

        private static string FormatLogMessageSuffix(string message) =>
            string.IsNullOrEmpty(message) ? string.Empty : ": " + message;

        // ---------- service state ----------

        private void SyncServiceState()
        {
            if (!_uiBuilt) return;

            _serviceDirty = false;
            _lastSyncTime = EditorApplication.timeSinceStartup;

            var status = AvatarBatchUploadService.Status;
            var busy = IsBatchBusy();
            if (_lastObservedBusy && !busy)
            {
                // The upload finished while the window was open; pick up registry changes such as saved blueprint IDs.
                LoadRegistry();
            }
            _lastObservedBusy = busy;

            UpdateHeaderState();
            UpdateProgress(busy, status);
            UpdateResults();
            UpdateActionState();
        }

        private void UpdateHeaderState()
        {
            var loggedIn = AvatarBatchUploadService.IsLoggedIn;
            if (_loginLabel != null)
            {
                _loginLabel.text = loggedIn
                    ? AvatarUploaderText.L("label.avatar_uploader.header.login.signed_in", "VRChat: Signed in")
                    : AvatarUploaderText.L("label.avatar_uploader.header.login.signed_out", "VRChat: Not signed in");
                _loginLabel.style.color = loggedIn ? SuccessColor : WarningColor;
            }

            var rawTarget = AvatarBatchUploadService.ActiveBuildTargetPlatformName ?? string.Empty;
            var targetDisplay = string.IsNullOrWhiteSpace(rawTarget)
                ? AvatarUploaderText.L("label.avatar_uploader.header.build_target_unknown", "Unknown")
                : rawTarget;
            if (_buildTargetLabel != null)
                _buildTargetLabel.text = AvatarUploaderText.Lf("label.avatar_uploader.header.build_target",
                    "Active build target: {0}", targetDisplay);

            var panelOpen = AvatarBatchUploadService.IsControlPanelOpen;
            if (_controlPanelLabel != null)
            {
                _controlPanelLabel.text = panelOpen
                    ? AvatarUploaderText.L("label.avatar_uploader.header.control_panel.open", "Control panel: Open")
                    : AvatarUploaderText.L("label.avatar_uploader.header.control_panel.closed",
                        "Control panel: Closed");
                _controlPanelLabel.style.color = panelOpen ? SuccessColor : MutedColor;
            }

            var warnings = new List<string>();
            if (!loggedIn)
                warnings.Add(AvatarUploaderText.L("label.avatar_uploader.warning.not_logged_in",
                    "You are not signed in to VRChat. You can still start the upload; sign in through the VRChat SDK control panel if uploads fail."));

            var anySupported = false;
            foreach (var platform in AllPlatforms)
            {
                if (!AvatarBatchUploadService.PlatformSupported(platform)) continue;
                anySupported = true;
                break;
            }

            if (!anySupported)
            {
                warnings.Add(AvatarUploaderText.L("label.avatar_uploader.warning.no_platforms",
                    "No supported upload platform was found. Install Windows, Android or iOS build support for this Unity version."));
            }
            else
            {
                var activePlatform = ParseActivePlatform(rawTarget);
                if (activePlatform.HasValue && !AvatarBatchUploadService.PlatformSupported(activePlatform.Value))
                    warnings.Add(AvatarUploaderText.Lf("label.avatar_uploader.warning.active_platform_unsupported",
                        "The active build target {0} is not supported. Install its build support module or switch platforms.",
                        PlatformDisplayName(activePlatform.Value)));
            }

            if (_warningLabel != null)
            {
                _warningLabel.text = string.Join("\n", warnings);
                _warningLabel.style.display = warnings.Count > 0 ? DisplayStyle.Flex : DisplayStyle.None;
            }
        }

        private void UpdateProgress(bool busy, AvatarBatchUploadStatus status)
        {
            var progress = Mathf.Clamp01(AvatarBatchUploadService.Progress);
            if (_progressFill != null)
            {
                _progressFill.style.width = Length.Percent(progress * 100f);
                _progressFill.style.backgroundColor = status switch
                {
                    AvatarBatchUploadStatus.Completed => SuccessColor,
                    AvatarBatchUploadStatus.Failed => ErrorColor,
                    _ => YkyTheme.Accent
                };
            }

            if (_progressCountLabel != null)
                _progressCountLabel.text = AvatarUploaderText.Lf("label.avatar_uploader.progress.count", "{0} / {1}",
                    AvatarBatchUploadService.CompletedCount, AvatarBatchUploadService.TotalCount);

            string message;
            var detail = string.Empty;
            if (busy)
            {
                var currentMessage = AvatarBatchUploadService.CurrentMessage ?? string.Empty;
                if (!string.IsNullOrWhiteSpace(currentMessage))
                {
                    message = currentMessage;
                }
                else
                {
                    message = status == AvatarBatchUploadStatus.Cancelling
                        ? AvatarUploaderText.L("label.avatar_uploader.progress.cancelling", "Cancelling...")
                        : AvatarUploaderText.L("label.avatar_uploader.progress.running", "Uploading...");
                }

                var avatar = AvatarBatchUploadService.CurrentAvatarName ?? string.Empty;
                var platform = AvatarBatchUploadService.CurrentPlatformDisplayName ?? string.Empty;
                if (!string.IsNullOrEmpty(avatar) && !string.IsNullOrEmpty(platform))
                    detail = AvatarUploaderText.Lf("label.avatar_uploader.progress.current", "{0} · {1}", avatar,
                        platform);
                else if (!string.IsNullOrEmpty(avatar))
                    detail = avatar;
                else
                    detail = platform;
            }
            else
            {
                message = status switch
                {
                    AvatarBatchUploadStatus.Completed => AvatarUploaderText.L(
                        "label.avatar_uploader.progress.completed", "Upload finished."),
                    AvatarBatchUploadStatus.Failed => AvatarUploaderText.L(
                        "label.avatar_uploader.progress.failed", "Upload finished with errors."),
                    AvatarBatchUploadStatus.Cancelling => AvatarUploaderText.L(
                        "label.avatar_uploader.progress.cancelling", "Cancelling..."),
                    _ => AvatarUploaderText.L("label.avatar_uploader.progress.idle", "Ready to upload.")
                };
            }

            if (_progressMessageLabel != null) _progressMessageLabel.text = message;
            if (_progressDetailLabel != null)
            {
                _progressDetailLabel.text = detail;
                _progressDetailLabel.style.display = string.IsNullOrEmpty(detail)
                    ? DisplayStyle.None
                    : DisplayStyle.Flex;
            }
        }

        private void UpdateActionState()
        {
            if (_startButton == null) return;

            var busy = IsBatchBusy();
            var interactive = !busy;
            var selectedPlatforms = GetSelectedPlatforms();

            if (_refreshButton != null) _refreshButton.SetEnabled(interactive);
            if (_addSettingsButton != null) _addSettingsButton.SetEnabled(interactive);
            if (_tagPopup != null) _tagPopup.SetEnabled(interactive);
            if (_searchField != null) _searchField.SetEnabled(interactive);
            if (_newTagField != null) _newTagField.SetEnabled(interactive);
            if (_addTagButton != null) _addTagButton.SetEnabled(interactive);
            if (_continueOnErrorToggle != null) _continueOnErrorToggle.SetEnabled(interactive);
            if (_rollbackToggle != null) _rollbackToggle.SetEnabled(interactive);
            if (_deferRetriesToggle != null) _deferRetriesToggle.SetEnabled(interactive);
            if (_autoCaptureToggle != null) _autoCaptureToggle.SetEnabled(interactive);
            if (_retryField != null) _retryField.SetEnabled(interactive);
            if (_delayField != null) _delayField.SetEnabled(interactive);
            foreach (var deleteButton in _tagDeleteButtons)
                if (deleteButton != null) deleteButton.SetEnabled(interactive);

            var anyUnsupported = false;
            foreach (var row in _platformRows)
            {
                var supported = AvatarBatchUploadService.PlatformSupported(row.Platform);
                row.Supported = supported;
                if (!supported) anyUnsupported = true;
                row.Button.SetEnabled(interactive && supported);
                ApplyPlatformButtonStyle(row);
            }
            if (_platformHintLabel != null)
                _platformHintLabel.style.display = anyUnsupported ? DisplayStyle.Flex : DisplayStyle.None;
            UpdatePlatformSummary();

            var count = _filteredEntries.Count;
            var canStart = interactive && _registryLoaded && count > 0 && selectedPlatforms.Count > 0;
            _startButton.SetEnabled(canStart);
            if (busy)
            {
                _startButton.text = AvatarUploaderText.L("label.avatar_uploader.action.uploading", "Uploading...");
                _startButton.tooltip = AvatarUploaderText.L("label.avatar_uploader.action.start_blocked_busy",
                    "An upload is already running.");
            }
            else
            {
                _startButton.text = selectedPlatforms.Count > 0
                    ? AvatarUploaderText.Lf("label.avatar_uploader.action.start_with_platforms",
                        "Upload {0} Avatars · {1}", count, JoinPlatformNames(selectedPlatforms))
                    : AvatarUploaderText.Lf("label.avatar_uploader.action.start", "Upload {0} Avatars", count);
                _startButton.tooltip = count == 0
                    ? AvatarUploaderText.L("label.avatar_uploader.action.start_blocked_no_entries",
                        "No avatars match the current filter.")
                    : selectedPlatforms.Count == 0
                        ? AvatarUploaderText.L("label.avatar_uploader.action.start_blocked_no_platforms",
                            "Select at least one supported platform.")
                        : AvatarUploaderText.L("label.avatar_uploader.action.start_tooltip",
                            "Upload all avatars matching the current filter to the selected platforms");
            }

            var abortRequested = AvatarBatchUploadService.AbortRequested;
            var immediateAbortRequested = AvatarBatchUploadService.ImmediateAbortRequested;
            if (_abortButtonsRow != null)
                _abortButtonsRow.style.display = busy ? DisplayStyle.Flex : DisplayStyle.None;
            if (_abortAfterCurrentButton != null)
            {
                _abortAfterCurrentButton.style.display = busy ? DisplayStyle.Flex : DisplayStyle.None;
                _abortAfterCurrentButton.SetEnabled(busy && !abortRequested && !immediateAbortRequested);
            }
            if (_abortImmediateButton != null)
            {
                _abortImmediateButton.style.display = busy ? DisplayStyle.Flex : DisplayStyle.None;
                _abortImmediateButton.SetEnabled(busy && !immediateAbortRequested);
            }

            var hasSelection = FindSelectedEntry() != null;
            if (_pingButton != null) _pingButton.SetEnabled(interactive && hasSelection);
        }

        private static string JoinPlatformNames(List<AvatarUploadPlatform> platforms)
        {
            var names = new List<string>(platforms.Count);
            foreach (var platform in platforms)
                names.Add(PlatformDisplayName(platform));
            return string.Join(", ", names);
        }

        // ---------- helpers ----------

        private void SetActionStatus(string text)
        {
            if (_actionStatusLabel == null) return;
            _actionStatusLabel.text = text;
            _actionStatusLabel.style.display = string.IsNullOrEmpty(text) ? DisplayStyle.None : DisplayStyle.Flex;
        }

        private static void SetCornerRadius(VisualElement element, float radius)
        {
            element.style.borderTopLeftRadius = radius;
            element.style.borderTopRightRadius = radius;
            element.style.borderBottomLeftRadius = radius;
            element.style.borderBottomRightRadius = radius;
        }

        [MenuItem("Tools/YKYToolkit/Avatar Batch Uploader", false, Util.Three)]
        private static void ShowWindow()
        {
            var window = GetWindow<AvatarBatchUploaderWindow>();
            window.titleContent = ToolkitIcons.Content(AvatarUploaderText.L(TitleKey, TitleFallback), IconName);
            window.minSize = new Vector2(940f, 640f);
        }
    }
}
#endif
