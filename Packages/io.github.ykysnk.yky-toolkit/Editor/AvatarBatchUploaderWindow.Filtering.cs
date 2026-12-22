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
        private void ToggleTagFilter(string tag, bool exclude)
        {
            if (IsBatchBusy() || string.IsNullOrWhiteSpace(tag)) return;

            var wasExcluded = _excludedTags.Contains(tag);
            if (exclude)
            {
                if (!_excludedTags.Add(tag))
                    _excludedTags.Remove(tag);
                else
                    _includedTags.Remove(tag);
            }
            else
            {
                if (!_includedTags.Add(tag))
                    _includedTags.Remove(tag);
                else
                    _excludedTags.Remove(tag);
            }

            if (wasExcluded != _excludedTags.Contains(tag)) PersistExcludedTags();
            RefreshTagFilterChipStates();
            ApplyFilter();
        }

        private void RefreshTagFilterChipStates()
        {
            foreach (var chip in _tagFilterButtons)
            {
                if (chip?.userData is not TagFilterChip chipData) continue;
                var selected = chipData.Exclude
                    ? _excludedTags.Contains(chipData.Tag)
                    : _includedTags.Contains(chipData.Tag);
                chip.EnableInClassList("abu-tag-chip--selected", selected);
            }
        }

        private sealed class TagFilterChip
        {
            public TagFilterChip(string tag, bool exclude)
            {
                Tag = tag;
                Exclude = exclude;
            }

            public string Tag { get; }
            public bool Exclude { get; }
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

        private void ExportProjectTagsToFile()
        {
            if (IsBatchBusy()) return;

            var tags = CollectProjectTags();
            if (tags.Count == 0)
            {
                SetActionStatus(AvatarUploaderText.L("label.avatar_uploader.status.tags_export_empty",
                    "There are no project tags to export."));
                return;
            }

            var title = AvatarUploaderText.L("label.avatar_uploader.tag.export_dialog_title",
                "Export Project Tags");
            var path = EditorUtility.SaveFilePanel(title, string.Empty, "project-tags.json", "json");
            if (string.IsNullOrEmpty(path)) return;

            try
            {
                WriteProjectTagsFile(path, tags);
                SetActionStatus(AvatarUploaderText.Lf("label.avatar_uploader.status.tags_exported",
                    "Exported {0} project tag(s) to '{1}'.", tags.Count, Path.GetFileName(path)));
            }
            catch (Exception e)
            {
                Utils.LogError(nameof(AvatarBatchUploaderWindow),
                    $"Failed to export project tags: {e.Message}\n{e.StackTrace}");
                SetActionStatus(AvatarUploaderText.Lf("label.avatar_uploader.status.tags_export_failed",
                    "Could not export project tags: {0}", e.Message));
            }
        }

        private void ImportProjectTagsFromFile()
        {
            if (IsBatchBusy()) return;

            var title = AvatarUploaderText.L("label.avatar_uploader.tag.import_dialog_title",
                "Import Project Tags");
            var path = EditorUtility.OpenFilePanel(title, string.Empty, "json");
            if (string.IsNullOrEmpty(path)) return;

            List<string> tags;
            try
            {
                tags = ReadProjectTagsFile(path);
            }
            catch (Exception e)
            {
                Utils.LogError(nameof(AvatarBatchUploaderWindow),
                    $"Failed to read project tag file '{path}': {e.Message}\n{e.StackTrace}");
                SetActionStatus(AvatarUploaderText.Lf("label.avatar_uploader.status.tags_import_failed",
                    "Could not import project tags: {0}", e.Message));
                return;
            }

            if (tags.Count == 0)
            {
                SetActionStatus(AvatarUploaderText.L("label.avatar_uploader.status.tags_import_empty",
                    "The selected file contains no project tags."));
                return;
            }

            if (!AvatarUploadRegistryStore.ImportProjectTags(tags, out var total, out var added, out var error))
            {
                SetActionStatus(AvatarUploaderText.Lf("label.avatar_uploader.status.tags_import_failed",
                    "Could not import project tags: {0}", error));
                return;
            }

            LoadRegistry();
            SetActionStatus(AvatarUploaderText.Lf("label.avatar_uploader.status.tags_imported",
                "Imported {0} project tag(s) ({1} new).", total, added));
        }

        [Serializable]
        private sealed class ProjectTagExportFile
        {
            public int version = 1;
            public List<string> tags = new();
        }

        private static void WriteProjectTagsFile(string path, List<string> tags)
        {
            var file = new ProjectTagExportFile
            {
                version = 1,
                tags = new List<string>(tags)
            };
            var json = JsonUtility.ToJson(file, true);
            File.WriteAllText(path, json, new UTF8Encoding(false));
        }

        private static List<string> ReadProjectTagsFile(string path)
        {
            var json = File.ReadAllText(path, Encoding.UTF8).TrimStart('\uFEFF');
            var trimmed = json.TrimStart();
            if (trimmed.StartsWith("[", StringComparison.Ordinal))
                json = "{\"tags\":" + trimmed + "}";

            var file = JsonUtility.FromJson<ProjectTagExportFile>(json);
            var tags = new List<string>();
            if (file?.tags == null) return tags;

            foreach (var rawTag in file.tags)
            {
                var tag = AvatarUploaderMetadata.NormalizeProjectTag(rawTag);
                if (tag.Length == 0) continue;
                if (ContainsTag(tags, tag)) continue;
                tags.Add(tag);
            }

            return tags;
        }

        private void DeleteProjectTag(string tag)
        {
            if (IsBatchBusy() || string.IsNullOrWhiteSpace(tag)) return;

            var target = tag.Trim();
            try
            {
                var removed = AvatarUploadRegistryStore.RemoveProjectTagEverywhere(target);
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
                row.AddToClassList("abu-tag-row-item");

                var tagLabel = new Label(tag);
                tagLabel.AddToClassList("abu-tag-row-label");
                row.Add(tagLabel);

                var countLabel = new Label(AvatarUploaderText.Lf("label.avatar_uploader.tag.manager_count",
                    "{0} avatars", CountEntriesWithTag(tag)));
                countLabel.AddToClassList("abu-tag-row-count");
                row.Add(countLabel);

                var deleteButton = new Button(() => DeleteProjectTag(captured))
                {
                    text = AvatarUploaderText.L("label.avatar_uploader.tag.delete", "Delete")
                };
                deleteButton.AddToClassList("yky-button--small");
                deleteButton.AddToClassList("abu-tag-delete-button");
                deleteButton.tooltip = AvatarUploaderText.Lf("label.avatar_uploader.tag.delete_tooltip",
                    "Remove project tag '{0}' from the registry and from all avatar upload settings in project scenes.",
                    tag);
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
            LoadExcludedFilterTagsFromRegistry();
            RebuildTagFilterChips();
            ApplyFilter();
        }

        private void LoadExcludedFilterTagsFromRegistry()
        {
            _excludedTags.Clear();
            if (_registry?.excludedFilterTags == null) return;
            foreach (var rawTag in _registry.excludedFilterTags)
            {
                var tag = AvatarUploaderMetadata.NormalizeProjectTag(rawTag);
                if (tag.Length > 0) _excludedTags.Add(tag);
            }
        }

        private void PersistExcludedTags()
        {
            if (_registry == null) return;
            var selected = new List<string>();
            foreach (var tag in CollectProjectTags())
                if (_excludedTags.Contains(tag))
                    selected.Add(tag);
            AvatarUploadRegistryStore.SetExcludedFilterTags(selected);
        }

        private void RebuildTagFilterChips()
        {
            var tags = CollectProjectTags();
            var excludedPruned = PruneTagFilterSelection(tags);
            if (excludedPruned) PersistExcludedTags();

            _tagFilterButtons.Clear();
            _includeTagChips?.Clear();
            _excludeTagChips?.Clear();

            var hasTags = tags.Count > 0;
            if (_includeTagsRow != null)
                _includeTagsRow.style.display = hasTags ? DisplayStyle.Flex : DisplayStyle.None;
            if (_excludeTagsRow != null)
                _excludeTagsRow.style.display = hasTags ? DisplayStyle.Flex : DisplayStyle.None;
            if (_noTagsFilterLabel != null)
                _noTagsFilterLabel.style.display = hasTags ? DisplayStyle.None : DisplayStyle.Flex;

            if (!hasTags)
            {
                RebuildTagManager();
                return;
            }

            foreach (var tag in tags)
            {
                var chipText = AvatarUploaderText.Lf("label.avatar_uploader.filter.tag_count", "{0} ({1})",
                    tag, CountEntriesWithTag(tag));
                AddTagFilterChip(_includeTagChips, tag, false, chipText);
                AddTagFilterChip(_excludeTagChips, tag, true, chipText);
            }

            RefreshTagFilterChipStates();
            RebuildTagManager();
        }

        private void AddTagFilterChip(VisualElement? container, string tag, bool exclude, string text)
        {
            if (container == null) return;

            var chip = new Button(() => ToggleTagFilter(tag, exclude)) { text = text };
            chip.AddToClassList("abu-tag-chip");
            chip.AddToClassList(exclude ? "abu-tag-chip--exclude" : "abu-tag-chip--include");
            chip.tooltip = exclude
                ? AvatarUploaderText.Lf("label.avatar_uploader.filter.exclude_chip_tooltip",
                    "Exclude avatars with project tag '{0}'. Click again to remove it from the exclude filter.", tag)
                : AvatarUploaderText.Lf("label.avatar_uploader.filter.include_chip_tooltip",
                    "Include avatars with project tag '{0}'. Click again to remove it from the include filter.", tag);
            chip.userData = new TagFilterChip(tag, exclude);
            chip.SetEnabled(!IsBatchBusy());
            _tagFilterButtons.Add(chip);
            container.Add(chip);
        }

        private bool PruneTagFilterSelection(List<string> tags)
        {
            _includedTags.RemoveWhere(tag => !ContainsTag(tags, tag));
            return _excludedTags.RemoveWhere(tag => !ContainsTag(tags, tag)) > 0;
        }

        private static bool ContainsTag(List<string> tags, string tag)
        {
            foreach (var candidate in tags)
                if (string.Equals(candidate, tag, StringComparison.OrdinalIgnoreCase))
                    return true;
            return false;
        }

        private static bool HasAnyProjectTag(AvatarUploadRegistryEntry entry, HashSet<string> tags)
        {
            if (tags.Count == 0 || entry.cachedProjectTags == null) return false;
            foreach (var candidate in entry.cachedProjectTags)
                if (tags.Contains(candidate))
                    return true;
            return false;
        }

        private string FormatTagFilterNames(HashSet<string> tags)
        {
            var names = new List<string>();
            foreach (var tag in CollectProjectTags())
                if (tags.Contains(tag))
                    names.Add(tag);
            return string.Join(", ", names);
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
            var hasIncluded = _includedTags.Count > 0;
            var hasExcluded = _excludedTags.Count > 0;
            foreach (var entry in _allEntries)
            {
                if (hasIncluded && !HasAnyProjectTag(entry, _includedTags)) continue;
                if (hasExcluded && HasAnyProjectTag(entry, _excludedTags)) continue;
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
                if (_includedTags.Count > 0)
                    summary += AvatarUploaderText.Lf("label.avatar_uploader.list.summary_include",
                        " · Include: {0}", FormatTagFilterNames(_includedTags));
                if (_excludedTags.Count > 0)
                    summary += AvatarUploaderText.Lf("label.avatar_uploader.list.summary_exclude",
                        " · Exclude: {0}", FormatTagFilterNames(_excludedTags));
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
