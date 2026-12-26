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

        private void WireMainArea(VisualElement tree)
        {
            _listSummaryLabel = tree.Q<Label>("listSummary");
            _selectAllToggle = tree.Q<Toggle>("selectAll");
            if (_selectAllToggle != null)
            {
                _selectAllToggle.text = AvatarUploaderText.L("label.avatar_uploader.list.select_all", "Select All");
                _selectAllToggle.tooltip = AvatarUploaderText.L(
                    "label.avatar_uploader.list.select_all_tooltip",
                    "Select or clear all avatars shown in the current list");
                _selectAllToggle.RegisterValueChangedCallback(evt => OnSelectAllChanged(evt.newValue));
            }

            _entryList = tree.Q<ListView>("entryList");
            if (_entryList != null)
            {
                _entryList.itemsSource = _filteredEntries;
                _entryList.fixedItemHeight = EntryRowHeight;
                _entryList.virtualizationMethod = CollectionVirtualizationMethod.FixedHeight;
                _entryList.showAlternatingRowBackgrounds = AlternatingRowBackground.None;
                _entryList.makeItem = CreateEntryRow;
                _entryList.bindItem = BindEntryRow;
                _entryList.selectionChanged += _ => OnEntrySelectionChanged();
                _entryList.itemsChosen += _ => PingSelected();
            }

            _emptyLabel = tree.Q<Label>("emptyLabel");

            _detailThumbImage = tree.Q<Image>("detailThumbImage");
            if (_detailThumbImage != null) _detailThumbImage.scaleMode = ScaleMode.ScaleToFit;
            _detailThumbPlaceholder = tree.Q<Label>("detailThumbPlaceholder");
            _detailNameLabel = tree.Q<Label>("detailName");
            _detailMetaLabel = tree.Q<Label>("detailMeta");
            _detailTagsLabel = tree.Q<Label>("detailTags");

            _pingButton = tree.Q<Button>("pingButton");
            if (_pingButton != null) _pingButton.clicked += PingSelected;
        }

        private VisualElement CreateEntryRow()
        {
            var row = new VisualElement();
            row.AddToClassList("abu-entry-row");

            var thumbBox = new VisualElement { name = "thumb" };
            thumbBox.AddToClassList("abu-entry-thumb");

            var image = new Image { name = "thumbImage", scaleMode = ScaleMode.ScaleToFit };
            image.AddToClassList("abu-entry-thumb-image");
            thumbBox.Add(image);

            var placeholder = new Label { name = "thumbPlaceholder", text = "?" };
            placeholder.AddToClassList("abu-entry-thumb-placeholder");
            thumbBox.Add(placeholder);
            row.Add(thumbBox);

            var info = new VisualElement { name = "info" };
            info.AddToClassList("abu-entry-info");

            var titleRow = new VisualElement { name = "titleRow" };
            titleRow.AddToClassList("abu-entry-title-row");

            var nameLabel = new Label { name = "name" };
            nameLabel.AddToClassList("abu-entry-name");
            titleRow.Add(nameLabel);

            var badge = new Label { name = "badge" };
            badge.AddToClassList("abu-entry-badge");
            titleRow.Add(badge);
            info.Add(titleRow);

            var pathLabel = new Label { name = "path" };
            pathLabel.AddToClassList("abu-entry-path");
            info.Add(pathLabel);

            var tagsLabel = new Label { name = "tags" };
            tagsLabel.AddToClassList("abu-entry-tags");
            info.Add(tagsLabel);

            row.Add(info);

            var selectToggle = new Toggle { name = "select" };
            selectToggle.AddToClassList("abu-entry-select");
            selectToggle.tooltip = AvatarUploaderText.L(
                "label.avatar_uploader.list.select_entry_tooltip",
                "Include this avatar in the batch upload");
            selectToggle.RegisterValueChangedCallback(evt =>
            {
                if (_suppressListEvents) return;
                if (row.userData is AvatarUploadRegistryEntry entry)
                    SetEntrySelected(entry, evt.newValue);
            });
            row.Add(selectToggle);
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
            var selectToggle = element.Q<Toggle>("select");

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
                if (selectToggle != null)
                {
                    selectToggle.userData = null;
                    selectToggle.SetValueWithoutNotify(false);
                }
                return;
            }

            var entry = _filteredEntries[index];
            element.userData = entry;
            if (selectToggle != null)
            {
                selectToggle.userData = entry;
                selectToggle.SetValueWithoutNotify(IsEntrySelected(entry));
                selectToggle.SetEnabled(!IsBatchBusy());
            }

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
                badge.text = SceneBadgeText(entry);
                var color = SceneBadgeColor();
                badge.style.color = color;
                badge.style.backgroundColor = new Color(color.r, color.g, color.b, 0.2f);
            }

            if (pathLabel != null) pathLabel.text = FormatEntryLocation(entry);
            if (tagsLabel != null) tagsLabel.text = FormatEntryTags(entry, "  #", "#");

            var tooltip = new StringBuilder();
            tooltip.Append(DisplayName(entry));
            tooltip.Append(" (").Append(SceneBadgeText(entry)).Append(')');
            if (!string.IsNullOrEmpty(entry.assetPath)) tooltip.Append('\n').Append(entry.assetPath);
            if (!string.IsNullOrEmpty(entry.hierarchyPath)) tooltip.Append('\n').Append(entry.hierarchyPath);
            var tagText = FormatEntryTags(entry, ", ", string.Empty);
            if (!string.IsNullOrEmpty(tagText)) tooltip.Append('\n').Append(tagText);
            element.tooltip = tooltip.ToString();
        }

        private bool IsEntrySelected(AvatarUploadRegistryEntry? entry) =>
            entry != null && !string.IsNullOrEmpty(entry.id) && !_deselectedEntryIds.Contains(entry.id);

        private int CountSelectedFilteredEntries()
        {
            var count = 0;
            foreach (var entry in _filteredEntries)
                if (IsEntrySelected(entry))
                    count++;
            return count;
        }

        private void SetEntrySelected(AvatarUploadRegistryEntry entry, bool selected)
        {
            if (entry == null || string.IsNullOrEmpty(entry.id)) return;
            if (selected) _deselectedEntryIds.Remove(entry.id);
            else _deselectedEntryIds.Add(entry.id);
            UpdateSelectAllState();
            UpdateActionState();
        }

        private void OnSelectAllChanged(bool selected)
        {
            if (_suppressListEvents) return;
            foreach (var entry in _filteredEntries)
            {
                if (entry == null || string.IsNullOrEmpty(entry.id)) continue;
                if (selected) _deselectedEntryIds.Remove(entry.id);
                else _deselectedEntryIds.Add(entry.id);
            }

            RefreshVisibleSelection();
            UpdateSelectAllState();
            UpdateActionState();
        }

        private void RefreshVisibleSelection()
        {
            if (_entryList == null) return;
            _suppressListEvents = true;
            _entryList.Query<Toggle>("select").ForEach(toggle =>
            {
                if (toggle.userData is AvatarUploadRegistryEntry entry)
                    toggle.SetValueWithoutNotify(IsEntrySelected(entry));
            });
            _suppressListEvents = false;
        }

        private void UpdateSelectAllState()
        {
            if (_selectAllToggle == null) return;
            var total = _filteredEntries.Count;
            var selected = CountSelectedFilteredEntries();
            _suppressListEvents = true;
            _selectAllToggle.SetValueWithoutNotify(total > 0 && selected == total);
            _selectAllToggle.SetEnabled(!IsBatchBusy() && total > 0);
            _suppressListEvents = false;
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
            var badge = SceneBadgeText(entry);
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

        private string FormatEntryTags(AvatarUploadRegistryEntry entry, string separator, string prefix)
        {
            if (entry.cachedProjectTags == null || entry.cachedProjectTags.Count == 0) return string.Empty;
            var tags = new List<string>();
            foreach (var tagHash in entry.cachedProjectTags)
            {
                var tagName = AvatarUploadRegistryStore.GetProjectTagName(_registry, tagHash);
                if (!string.IsNullOrWhiteSpace(tagName))
                    tags.Add(prefix + tagName);
            }

            return string.Join(separator, tags);
        }

        private static string SceneBadgeText(AvatarUploadRegistryEntry entry)
        {
            var scenePath = entry.assetPath ?? string.Empty;
            if (!string.IsNullOrWhiteSpace(scenePath))
            {
                var name = Path.GetFileNameWithoutExtension(scenePath.Replace('\\', '/').TrimEnd('/'));
                if (!string.IsNullOrEmpty(name)) return name;
            }

            return AvatarUploaderText.L("label.avatar_uploader.badge.unsaved_scene", "Unsaved Scene");
        }

        private static Color SceneBadgeColor() => new(0.90f, 0.64f, 0.34f, 1f);

    }
}
#endif
