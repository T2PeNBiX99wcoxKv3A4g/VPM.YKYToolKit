#if YKYTOOLKIT_VRC_AVATARS
using System;
using System.Collections.Generic;
using System.IO;
using io.github.ykysnk.utils;
using UnityEditor;
using UnityEngine;
using UnityEngine.UIElements;

namespace io.github.ykysnk.ykyToolkit.Editor
{
    /// <summary>
    ///     UI Toolkit Inspector for <see cref="AvatarUploadRegistry" />. Shows the project-local tag list and every
    ///     registered scene avatar from the cached registry data without opening scenes.
    /// </summary>
    [CustomEditor(typeof(AvatarUploadRegistry))]
    public sealed class AvatarUploadRegistryEditor : UnityEditor.Editor
    {
        private const string ThemePath = "Packages/io.github.ykysnk.yky-toolkit/Editor/YkyToolkitTheme.uss";
        private const float EntryThumbnailSize = 40f;

        private AvatarUploadRegistry? _registry;
        private VisualElement? _root;
        private Label? _summaryLabel;
        private Label? _tagsTitleLabel;
        private VisualElement? _tagsList;
        private TextField? _newTagField;
        private Label? _entriesTitleLabel;
        private VisualElement? _entriesList;
        private bool _built;

        private void OnEnable()
        {
            _registry = target as AvatarUploadRegistry;
            AvatarUploadRegistryStore.Changed += OnRegistryChanged;
        }

        private void OnDisable()
        {
            AvatarUploadRegistryStore.Changed -= OnRegistryChanged;
        }

        private void OnRegistryChanged()
        {
            if (!_built || _registry == null) return;
            try
            {
                serializedObject.Update();
                RefreshUi();
            }
            catch (Exception exception)
            {
                Utils.LogWarning(nameof(AvatarUploadRegistryEditor),
                    $"Failed to refresh the avatar upload registry inspector: {exception.Message}");
            }
        }

        public override VisualElement CreateInspectorGUI()
        {
            _registry = target as AvatarUploadRegistry;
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

            if (_registry == null) return root;

            serializedObject.Update();

            root.Add(CreateHeaderCard());
            root.Add(CreateTagsCard());
            root.Add(CreateEntriesCard());

            _built = true;
            RefreshUi();
            root.AddToClassList("yky-inspector");
            YkyStyles.StyleHelpBoxes(root);
            return root;
        }

        // ---------- cards ----------

        private VisualElement CreateHeaderCard()
        {
            var card = CreateCard();

            var titleRow = new VisualElement();
            titleRow.style.flexDirection = FlexDirection.Row;
            titleRow.style.alignItems = Align.Center;
            titleRow.style.marginBottom = 2f;

            var title = new Label(L("label.avatar_upload_registry.title", "Avatar Upload Registry"));
            title.style.fontSize = 13f;
            title.style.unityFontStyleAndWeight = FontStyle.Bold;
            title.style.color = YkyTheme.Accent;
            title.style.flexGrow = 1f;
            title.style.flexShrink = 1f;
            title.style.minWidth = 0f;
            titleRow.Add(title);

            var refresh = new Button(RescanProject)
            {
                text = L("label.avatar_upload_registry.refresh", "Rescan Project")
            };
            refresh.tooltip = L("label.avatar_upload_registry.refresh_tooltip",
                "Scan all saved scenes in the project and refresh the registry");
            refresh.style.marginTop = 0f;
            refresh.style.marginBottom = 0f;
            refresh.style.marginRight = 0f;
            refresh.style.flexShrink = 0f;
            titleRow.Add(refresh);
            card.Add(titleRow);

            _summaryLabel = new Label();
            _summaryLabel.style.fontSize = 10f;
            _summaryLabel.style.color = new Color(0.65f, 0.69f, 0.75f, 1f);
            _summaryLabel.style.marginTop = 0f;
            _summaryLabel.style.marginBottom = 2f;
            card.Add(_summaryLabel);

            var hint = new Label(L("label.avatar_upload_registry.hint",
                "Adding or editing Avatar Upload Settings on a scene GameObject registers it here automatically."));
            hint.AddToClassList("yky-hint");
            hint.style.marginLeft = 0f;
            hint.style.marginBottom = 0f;
            card.Add(hint);

            return card;
        }

        private VisualElement CreateTagsCard()
        {
            var card = CreateCard();

            _tagsTitleLabel = CreateSectionLabel();
            card.Add(_tagsTitleLabel);

            _tagsList = new VisualElement();
            _tagsList.style.flexDirection = FlexDirection.Column;
            card.Add(_tagsList);

            var inputRow = new VisualElement();
            inputRow.style.flexDirection = FlexDirection.Row;
            inputRow.style.alignItems = Align.Center;
            inputRow.style.marginTop = 4f;

            _newTagField = new TextField();
            _newTagField.style.flexGrow = 1f;
            _newTagField.style.flexShrink = 1f;
            _newTagField.style.marginTop = 0f;
            _newTagField.style.marginBottom = 0f;
            _newTagField.style.marginLeft = 0f;
            _newTagField.style.marginRight = 6f;
            _newTagField.RegisterCallback<KeyDownEvent>(evt =>
            {
                if (evt.keyCode != KeyCode.Return && evt.keyCode != KeyCode.KeypadEnter) return;
                evt.StopPropagation();
                AddTagFromInput();
            });
            inputRow.Add(_newTagField);

            var addButton = new Button(AddTagFromInput)
            {
                text = L("label.avatar_uploader.tag.add", "Add Tag")
            };
            addButton.style.marginTop = 0f;
            addButton.style.marginBottom = 0f;
            addButton.style.marginRight = 0f;
            addButton.style.flexShrink = 0f;
            inputRow.Add(addButton);
            card.Add(inputRow);

            return card;
        }

        private VisualElement CreateEntriesCard()
        {
            var card = CreateCard();

            _entriesTitleLabel = CreateSectionLabel();
            _entriesTitleLabel.style.marginBottom = 4f;
            card.Add(_entriesTitleLabel);

            _entriesList = new VisualElement();
            _entriesList.style.flexDirection = FlexDirection.Column;
            card.Add(_entriesList);

            return card;
        }

        // ---------- actions ----------

        private void RescanProject()
        {
            try
            {
                AvatarUploadRegistryStore.RefreshFromProject();
                serializedObject.Update();
                RefreshUi();
            }
            catch (Exception exception)
            {
                Utils.LogError(nameof(AvatarUploadRegistryEditor),
                    $"Failed to rescan the avatar upload registry: {exception.Message}");
            }
        }

        private void AddTagFromInput()
        {
            if (_newTagField == null) return;
            var normalized = AvatarUploaderMetadata.NormalizeProjectTag(_newTagField.value);
            if (normalized.Length == 0) return;
            try
            {
                AvatarUploadRegistryStore.EnsureProjectTag(normalized);
                AvatarUploadRegistryStore.SaveRegistry();
                _newTagField.SetValueWithoutNotify(string.Empty);
                serializedObject.Update();
                RefreshUi();
            }
            catch (Exception exception)
            {
                Utils.LogError(nameof(AvatarUploadRegistryEditor),
                    $"Failed to add project tag '{normalized}': {exception.Message}");
            }
        }

        private void DeleteTag(string tag)
        {
            try
            {
                AvatarUploadRegistryStore.RemoveProjectTagEverywhere(tag);
                AvatarUploadRegistryStore.SaveRegistry();
                serializedObject.Update();
                RefreshUi();
            }
            catch (Exception exception)
            {
                Utils.LogError(nameof(AvatarUploadRegistryEditor),
                    $"Failed to remove project tag '{tag}': {exception.Message}");
            }
        }

        private static void PingEntry(AvatarUploadRegistryEntry entry)
        {
            if (entry == null) return;
            try
            {
                var settings = AvatarUploadRegistryStore.ResolveEntry(entry);
                if (settings != null && settings.gameObject != null)
                {
                    Selection.activeObject = settings.gameObject;
                    EditorGUIUtility.PingObject(settings.gameObject);
                    return;
                }

                if (!string.IsNullOrEmpty(entry.assetPath))
                {
                    var sceneAsset = AssetDatabase.LoadAssetAtPath<SceneAsset>(entry.assetPath);
                    if (sceneAsset != null)
                    {
                        Selection.activeObject = sceneAsset;
                        EditorGUIUtility.PingObject(sceneAsset);
                        return;
                    }
                }
            }
            catch (Exception exception)
            {
                Utils.LogWarning(nameof(AvatarUploadRegistryEditor),
                    $"Could not resolve avatar entry '{entry.id}': {exception.Message}");
            }

        }

        // ---------- rebuild ----------

        private void RefreshUi()
        {
            if (!_built || _registry == null) return;

            var tags = _registry.projectTags ?? new List<string>();
            var entries = _registry.entries ?? new List<AvatarUploadRegistryEntry>();

            var avatarCount = 0;
            var scenePaths = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var entry in entries)
            {
                if (entry == null) continue;
                avatarCount++;
                if (!string.IsNullOrEmpty(entry.assetPath)) scenePaths.Add(entry.assetPath);
            }

            if (_summaryLabel != null)
                _summaryLabel.text = Lf("label.avatar_upload_registry.summary", "{0} avatars in {1} scenes",
                    avatarCount, scenePaths.Count);

            RebuildTagRows(tags, entries);
            RebuildEntryRows(entries);

            if (_root != null) YkyStyles.StyleHelpBoxes(_root);
        }

        private void RebuildTagRows(List<string> tags, List<AvatarUploadRegistryEntry> entries)
        {
            if (_tagsList == null) return;
            _tagsList.Clear();

            var shown = 0;
            foreach (var raw in tags)
            {
                var tag = AvatarUploaderMetadata.NormalizeProjectTag(raw);
                if (tag.Length == 0) continue;
                shown++;

                var row = new VisualElement();
                row.AddToClassList("yky-inspector-list-row");

                var label = new Label(tag);
                label.AddToClassList("yky-inspector-list-row__title");
                row.Add(label);

                var count = 0;
                foreach (var entry in entries)
                {
                    if (entry == null || entry.cachedProjectTags == null) continue;
                    foreach (var entryTag in entry.cachedProjectTags)
                    {
                        if (!string.Equals(AvatarUploaderMetadata.NormalizeProjectTag(entryTag), tag,
                                StringComparison.OrdinalIgnoreCase)) continue;
                        count++;
                        break;
                    }
                }

                var countLabel = new Label(Lf("label.avatar_uploader.tag.manager_count", "{0} avatars", count));
                countLabel.AddToClassList("yky-inspector-list-row__meta");
                countLabel.style.flexGrow = 0f;
                countLabel.style.flexShrink = 0f;
                countLabel.style.marginLeft = 6f;
                countLabel.style.marginRight = 6f;
                row.Add(countLabel);

                var capturedTag = tag;
                var button = new Button(() => DeleteTag(capturedTag))
                {
                    text = L("label.avatar_uploader.tag.delete", "Delete")
                };
                button.AddToClassList("yky-button--small");
                button.tooltip = Lf("label.avatar_uploader.tag.delete_tooltip",
                    "Remove project tag '{0}' from the registry and from all avatar upload settings in project scenes.",
                    tag);
                button.style.minWidth = 56f;
                button.style.marginTop = 0f;
                button.style.marginBottom = 0f;
                button.style.marginRight = 0f;
                button.style.flexShrink = 0f;
                row.Add(button);
                _tagsList.Add(row);
            }

            if (_tagsTitleLabel != null)
                _tagsTitleLabel.text = Lf("label.avatar_upload_registry.tags", "Project Tags ({0})", shown);

            if (shown == 0)
            {
                var empty = new Label(L("label.avatar_upload_registry.tags_empty", "No project tags yet."));
                empty.AddToClassList("yky-hint");
                empty.style.marginLeft = 0f;
                _tagsList.Add(empty);
            }
        }

        private void RebuildEntryRows(List<AvatarUploadRegistryEntry> entries)
        {
            if (_entriesList == null) return;
            _entriesList.Clear();

            var shown = 0;
            foreach (var entry in entries)
            {
                if (entry == null) continue;
                shown++;
                _entriesList.Add(CreateEntryRow(entry));
            }

            if (_entriesTitleLabel != null)
                _entriesTitleLabel.text = Lf("label.avatar_upload_registry.entries", "Registered Avatars ({0})", shown);

            if (shown == 0)
            {
                var empty = new HelpBox(
                    L("label.avatar_upload_registry.entries_empty",
                        "No scene avatars registered. Add Avatar Upload Settings to a scene GameObject with a VRCAvatarDescriptor."),
                    HelpBoxMessageType.Info);
                empty.style.marginLeft = 0f;
                empty.style.marginRight = 0f;
                _entriesList.Add(empty);
            }
        }

        private static VisualElement CreateEntryRow(AvatarUploadRegistryEntry entry)
        {
            var row = new VisualElement();
            row.AddToClassList("yky-inspector-entry-row");

            var thumbBox = new VisualElement();
            thumbBox.AddToClassList("yky-inspector-entry-row__thumb");
            thumbBox.style.width = EntryThumbnailSize;
            thumbBox.style.height = EntryThumbnailSize;

            Texture2D? thumbnail = null;
            if (!string.IsNullOrEmpty(entry.cachedThumbnailPath))
            {
                var normalized = NormalizeAssetPath(entry.cachedThumbnailPath);
                if (normalized.Length > 0) thumbnail = AssetDatabase.LoadAssetAtPath<Texture2D>(normalized);
            }

            if (thumbnail != null)
            {
                var image = new Image { image = thumbnail, scaleMode = ScaleMode.ScaleToFit };
                image.style.width = Length.Percent(100f);
                image.style.height = Length.Percent(100f);
                thumbBox.Add(image);
            }
            else
            {
                var placeholder = new Label("?");
                placeholder.style.unityTextAlign = TextAnchor.MiddleCenter;
                placeholder.style.color = new Color(0.65f, 0.69f, 0.75f, 1f);
                placeholder.style.fontSize = 14f;
                thumbBox.Add(placeholder);
            }
            row.Add(thumbBox);

            var info = new VisualElement();
            info.AddToClassList("yky-inspector-entry-row__info");

            var displayName = !string.IsNullOrWhiteSpace(entry.cachedAvatarName)
                ? entry.cachedAvatarName
                : !string.IsNullOrEmpty(entry.assetPath)
                    ? Path.GetFileNameWithoutExtension(entry.assetPath.Replace('\\', '/'))
                    : L("label.avatar_uploader.row.unnamed", "Unnamed Avatar");
            var nameLabel = new Label(displayName);
            nameLabel.AddToClassList("yky-inspector-list-row__title");
            nameLabel.style.fontSize = 11f;
            nameLabel.style.marginBottom = 1f;
            info.Add(nameLabel);

            var scenePath = string.IsNullOrEmpty(entry.assetPath)
                ? L("label.avatar_uploader.detail.no_path", "(no asset path)")
                : entry.assetPath;
            var location = string.IsNullOrEmpty(entry.hierarchyPath)
                ? scenePath
                : Lf("label.avatar_uploader.row.scene_path", "{0} · {1}", scenePath, entry.hierarchyPath);
            var metaLabel = new Label(location);
            metaLabel.AddToClassList("yky-inspector-list-row__meta");
            metaLabel.style.marginBottom = 1f;
            info.Add(metaLabel);

            if (entry.cachedProjectTags != null && entry.cachedProjectTags.Count > 0)
            {
                var tagParts = new List<string>();
                foreach (var rawTag in entry.cachedProjectTags)
                {
                    var tag = AvatarUploaderMetadata.NormalizeProjectTag(rawTag);
                    if (tag.Length > 0) tagParts.Add("#" + tag);
                }

                if (tagParts.Count > 0)
                {
                    var tagsLabel = new Label(string.Join("  ", tagParts));
                    tagsLabel.AddToClassList("yky-inspector-list-row__meta");
                    info.Add(tagsLabel);
                }
            }
            row.Add(info);

            var ping = new Button(() => PingEntry(entry))
            {
                text = L("label.avatar_uploader.detail.ping", "Ping")
            };
            ping.AddToClassList("yky-button--small");
            ping.tooltip = L("label.avatar_uploader.detail.ping_tooltip",
                "Select and reveal the avatar asset in the Project window");
            ping.style.minWidth = 54f;
            ping.style.marginTop = 0f;
            ping.style.marginBottom = 0f;
            ping.style.marginLeft = 6f;
            ping.style.marginRight = 0f;
            ping.style.flexShrink = 0f;
            row.Add(ping);

            return row;
        }

        // ---------- helpers ----------

        private static VisualElement CreateCard()
        {
            var card = new VisualElement();
            card.AddToClassList("yky-card");
            card.style.marginTop = 4f;
            card.style.marginBottom = 4f;
            card.style.marginLeft = 0f;
            card.style.marginRight = 0f;
            card.style.paddingTop = 8f;
            card.style.paddingBottom = 8f;
            card.style.paddingLeft = 10f;
            card.style.paddingRight = 10f;
            card.style.flexDirection = FlexDirection.Column;
            return card;
        }

        private static Label CreateSectionLabel()
        {
            var label = new Label();
            label.AddToClassList("yky-section");
            label.style.marginTop = 0f;
            label.style.marginBottom = 4f;
            label.style.paddingBottom = 3f;
            label.style.borderBottomWidth = 0f;
            return label;
        }

        private static string NormalizeAssetPath(string path)
        {
            var normalized = (path ?? string.Empty).Replace('\\', '/');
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

        private static string L(string key, string fallback) => AvatarUploaderText.L(key, fallback);

        private static string Lf(string key, string fallback, params object?[] args) =>
            AvatarUploaderText.Lf(key, fallback, args);
    }
}
#endif
