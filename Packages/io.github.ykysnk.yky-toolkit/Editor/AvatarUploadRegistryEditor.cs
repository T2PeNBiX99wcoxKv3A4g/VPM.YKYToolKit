#if YKYTOOLKIT_VRC_AVATARS
using System;
using System.Collections.Generic;
using System.IO;
using Cysharp.Threading.Tasks;
using io.github.ykysnk.Localization.Editor;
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
        [SerializeField] private VisualTreeAsset? uxml;

        private AvatarUploadRegistry? _registry;
        private VisualElement? _root;
        private Button? _refreshButton;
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
            if (_registry != null)
            {
                AvatarUploadRegistryStore.EnsureRegistry();
                _registry = target as AvatarUploadRegistry;
            }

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
            if (uxml == null)
            {
                root.Add(new Label("AvatarUploadRegistryEditor.uxml"));
                return root;
            }

            var tree = uxml!.CloneTree();
            tree.AddToClassList("yky-upload-registry__tree");
            _root = tree;
            tree.UILocalize(false);
            YkyTheme.Apply(tree);
            root.Add(tree);

            if (_registry == null) return root;

            serializedObject.Update();

            var title = tree.Q<Label>("titleLabel");
            if (title != null) title.style.color = YkyTheme.Accent;

            var refreshButton = tree.Q<Button>("refreshButton");
            _refreshButton = refreshButton;
            if (refreshButton != null) refreshButton.clicked += RescanProject;

            _summaryLabel = tree.Q<Label>("summaryLabel");
            _tagsTitleLabel = tree.Q<Label>("tagsTitleLabel");
            _tagsList = tree.Q<VisualElement>("tagsList");
            _newTagField = tree.Q<TextField>("newTagField");
            if (_newTagField != null)
            {
                _newTagField.RegisterCallback<KeyDownEvent>(evt =>
                {
                    if (evt.keyCode != KeyCode.Return && evt.keyCode != KeyCode.KeypadEnter) return;
                    evt.StopPropagation();
                    AddTagFromInput();
                });
            }

            var addTagButton = tree.Q<Button>("addTagButton");
            if (addTagButton != null) addTagButton.clicked += AddTagFromInput;

            _entriesTitleLabel = tree.Q<Label>("entriesTitleLabel");
            _entriesList = tree.Q<VisualElement>("entriesList");

            _built = true;
            RefreshUi();
            tree.AddToClassList("yky-inspector");
            YkyStyles.StyleHelpBoxes(tree);
            return root;
        }

        // ---------- actions ----------

        private void RescanProject()
        {
            if (AvatarUploadRegistryStore.IsRefreshing) return;
            RescanProjectAsync().Forget();
        }

        private async UniTaskVoid RescanProjectAsync()
        {
            if (_refreshButton != null) _refreshButton.SetEnabled(false);
            try
            {
                await AvatarUploadRegistryStore.RefreshFromProjectAsync();
                if (this == null) return;
                serializedObject.Update();
                RefreshUi();
            }
            catch (Exception exception)
            {
                if (this == null) return;
                Utils.LogError(nameof(AvatarUploadRegistryEditor),
                    $"Failed to rescan the avatar upload registry: {exception.Message}");
            }
            finally
            {
                if (_refreshButton != null) _refreshButton.SetEnabled(true);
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

        private void DeleteTag(string hash)
        {
            try
            {
                AvatarUploadRegistryStore.RemoveProjectTag(hash);
                AvatarUploadRegistryStore.SaveRegistry();
                serializedObject.Update();
                RefreshUi();
            }
            catch (Exception exception)
            {
                Utils.LogError(nameof(AvatarUploadRegistryEditor),
                    $"Failed to remove project tag '{hash}': {exception.Message}");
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
                var hash = (raw ?? string.Empty).Trim();
                if (hash.Length == 0) continue;
                var tag = AvatarUploadRegistryStore.GetProjectTagName(_registry, hash);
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
                        if (!string.Equals(entryTag, hash, StringComparison.OrdinalIgnoreCase)) continue;
                        count++;
                        break;
                    }
                }

                var countLabel = new Label(Lf("label.avatar_uploader.tag.manager_count", "{0} avatars", count));
                countLabel.AddToClassList("yky-inspector-list-row__meta");
                countLabel.AddToClassList("yky-upload-registry__tag-count");
                row.Add(countLabel);

                var capturedHash = hash;
                var button = new Button(() => DeleteTag(capturedHash))
                {
                    text = L("label.avatar_uploader.tag.delete", "Delete")
                };
                button.AddToClassList("yky-button--small");
                button.AddToClassList("yky-upload-registry__tag-delete");
                button.tooltip = Lf("label.avatar_uploader.tag.delete_tooltip",
                    "Remove project tag '{0}' from the registry and from all avatar upload settings in project scenes.",
                    tag);
                row.Add(button);
                _tagsList.Add(row);
            }

            if (_tagsTitleLabel != null)
                _tagsTitleLabel.text = Lf("label.avatar_upload_registry.tags", "Project Tags ({0})", shown);

            if (shown == 0)
            {
                var empty = new Label(L("label.avatar_upload_registry.tags_empty", "No project tags yet."));
                empty.AddToClassList("yky-hint");
                empty.AddToClassList("yky-upload-registry__empty-hint");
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
                empty.AddToClassList("yky-upload-registry__empty-box");
                _entriesList.Add(empty);
            }
        }

        private VisualElement CreateEntryRow(AvatarUploadRegistryEntry entry)
        {
            var row = new VisualElement();
            row.AddToClassList("yky-inspector-entry-row");

            var thumbBox = new VisualElement();
            thumbBox.AddToClassList("yky-inspector-entry-row__thumb");

            Texture2D? thumbnail = null;
            if (!string.IsNullOrEmpty(entry.cachedThumbnailPath))
            {
                var normalized = NormalizeAssetPath(entry.cachedThumbnailPath);
                if (normalized.Length > 0) thumbnail = AssetDatabase.LoadAssetAtPath<Texture2D>(normalized);
            }

            if (thumbnail != null)
            {
                var image = new Image { image = thumbnail, scaleMode = ScaleMode.ScaleToFit };
                image.AddToClassList("yky-upload-registry__entry-image");
                thumbBox.Add(image);
            }
            else
            {
                var placeholder = new Label("?");
                placeholder.AddToClassList("yky-upload-registry__thumb-placeholder");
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
            nameLabel.AddToClassList("yky-upload-registry__entry-name");
            info.Add(nameLabel);

            var scenePath = string.IsNullOrEmpty(entry.assetPath)
                ? L("label.avatar_uploader.detail.no_path", "(no asset path)")
                : entry.assetPath;
            var location = string.IsNullOrEmpty(entry.hierarchyPath)
                ? scenePath
                : Lf("label.avatar_uploader.row.scene_path", "{0} · {1}", scenePath, entry.hierarchyPath);
            var metaLabel = new Label(location);
            metaLabel.AddToClassList("yky-inspector-list-row__meta");
            metaLabel.AddToClassList("yky-upload-registry__entry-meta");
            info.Add(metaLabel);

            if (entry.cachedProjectTags != null && entry.cachedProjectTags.Count > 0)
            {
                var tagParts = new List<string>();
                foreach (var rawTag in entry.cachedProjectTags)
                {
                    var tag = AvatarUploadRegistryStore.GetProjectTagName(_registry, rawTag);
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
            ping.AddToClassList("yky-upload-registry__ping-button");
            ping.tooltip = L("label.avatar_uploader.detail.ping_tooltip",
                "Select and reveal the avatar asset in the Project window");
            row.Add(ping);

            return row;
        }

        // ---------- helpers ----------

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
