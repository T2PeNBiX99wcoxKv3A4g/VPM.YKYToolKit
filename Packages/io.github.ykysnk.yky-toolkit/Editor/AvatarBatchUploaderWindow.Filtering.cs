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

    }
}
#endif
