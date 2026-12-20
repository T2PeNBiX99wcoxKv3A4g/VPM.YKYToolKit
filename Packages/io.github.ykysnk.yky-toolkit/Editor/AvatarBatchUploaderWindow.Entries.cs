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

    }
}
#endif
