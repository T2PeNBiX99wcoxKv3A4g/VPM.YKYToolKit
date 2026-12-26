#if YKYTOOLKIT_VRC_AVATARS
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using Cysharp.Threading.Tasks;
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
        private void ToggleTagFilter(string tagHash, bool exclude)
        {
            if (IsBatchBusy() || string.IsNullOrWhiteSpace(tagHash)) return;

            var wasExcluded = _excludedTags.Contains(tagHash);
            if (exclude)
            {
                if (!_excludedTags.Add(tagHash))
                    _excludedTags.Remove(tagHash);
                else
                    _includedTags.Remove(tagHash);
            }
            else
            {
                if (!_includedTags.Add(tagHash))
                    _includedTags.Remove(tagHash);
                else
                    _excludedTags.Remove(tagHash);
            }

            if (wasExcluded != _excludedTags.Contains(tagHash)) PersistExcludedTags();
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
            public TagFilterChip(string tagHash, bool exclude)
            {
                Tag = tagHash;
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
                var hash = AvatarUploadRegistryStore.EnsureProjectTag(raw);
                if (string.IsNullOrEmpty(hash))
                {
                    SetActionStatus(AvatarUploaderText.L("label.avatar_uploader.status.tag_empty", "Enter a tag name first."));
                    return;
                }

                AvatarUploadRegistryStore.SaveRegistry();
                _newTagField.value = string.Empty;
                LoadRegistry();
                var tagName = AvatarUploadRegistryStore.GetProjectTagName(_registry, hash);
                if (string.IsNullOrEmpty(tagName)) tagName = raw;
                SetActionStatus(AvatarUploaderText.Lf("label.avatar_uploader.status.tag_added",
                    "Added project tag '{0}'.", tagName));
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

            var tagHashes = CollectProjectTags();
            var tags = ResolveProjectTagNames(tagHashes);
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

        private void DeleteProjectTag(string tagHash)
        {
            if (IsBatchBusy() || string.IsNullOrWhiteSpace(tagHash)) return;

            var displayName = AvatarUploadRegistryStore.GetProjectTagName(_registry, tagHash);
            if (string.IsNullOrEmpty(displayName)) displayName = tagHash;
            try
            {
                var removed = AvatarUploadRegistryStore.RemoveProjectTag(tagHash);
                LoadRegistry();
                SetActionStatus(removed
                    ? AvatarUploaderText.Lf("label.avatar_uploader.status.tag_removed_everywhere",
                        "Removed project tag '{0}'. Other scenes are cleaned when their components load.", displayName)
                    : AvatarUploaderText.Lf("label.avatar_uploader.status.tag_remove_failed",
                        "Could not remove project tag '{0}'.", displayName));
            }
            catch (Exception e)
            {
                Utils.LogError(nameof(AvatarBatchUploaderWindow),
                    $"Failed to remove project tag '{displayName}': {e.Message}\n{e.StackTrace}");
                SetActionStatus(AvatarUploaderText.Lf("label.avatar_uploader.status.tag_remove_failed",
                    "Could not remove project tag '{0}'.", displayName));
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

            foreach (var tagHash in tags)
            {
                var capturedHash = tagHash;
                var tagName = AvatarUploadRegistryStore.GetProjectTagName(_registry, tagHash);
                if (string.IsNullOrEmpty(tagName)) tagName = tagHash;
                var row = new VisualElement();
                row.AddToClassList("abu-tag-row-item");

                var tagLabel = new Label(tagName);
                tagLabel.AddToClassList("abu-tag-row-label");
                row.Add(tagLabel);

                var countLabel = new Label(AvatarUploaderText.Lf("label.avatar_uploader.tag.manager_count",
                    "{0} avatars", CountEntriesWithTag(tagHash)));
                countLabel.AddToClassList("abu-tag-row-count");
                row.Add(countLabel);

                var deleteButton = new Button(() => DeleteProjectTag(capturedHash))
                {
                    text = AvatarUploaderText.L("label.avatar_uploader.tag.delete", "Delete")
                };
                deleteButton.AddToClassList("yky-button--small");
                deleteButton.AddToClassList("abu-tag-delete-button");
                deleteButton.tooltip = AvatarUploaderText.Lf("label.avatar_uploader.tag.delete_tooltip",
                    "Remove project tag '{0}' from the registry and from all avatar upload settings in project scenes.",
                    tagName);
                _tagDeleteButtons.Add(deleteButton);
                row.Add(deleteButton);

                _tagManagerList.Add(row);
            }
        }

        private void RefreshProject()
        {
            if (IsBatchBusy() || AvatarUploadRegistryStore.IsRefreshing) return;
            RefreshProjectAsync().Forget();
        }

        private async UniTaskVoid RefreshProjectAsync()
        {
            UpdateActionState();
            try
            {
                await AvatarUploadRegistryStore.RefreshFromProjectAsync();
                if (this == null) return;
                LoadRegistry();
                SetActionStatus(AvatarUploaderText.Lf("label.avatar_uploader.status.refreshed",
                    "Project scanned: {0} avatars registered.", _allEntries.Count));
            }
            catch (Exception e)
            {
                if (this == null) return;
                Utils.LogError(nameof(AvatarBatchUploaderWindow),
                    $"Project scan failed: {e.Message}\n{e.StackTrace}");
                SetActionStatus(AvatarUploaderText.Lf("label.avatar_uploader.status.refresh_failed",
                    "Project scan failed: {0}", e.Message));
            }
            finally
            {
                if (this != null) UpdateActionState();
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

            var knownEntryIds = new HashSet<string>(StringComparer.Ordinal);
            foreach (var entry in _allEntries)
                if (!string.IsNullOrEmpty(entry.id))
                    knownEntryIds.Add(entry.id);
            _deselectedEntryIds.RemoveWhere(id => !knownEntryIds.Contains(id));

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
                if (!AvatarUploadRegistryStore.TryResolveKnownProjectTagHash(_registry, rawTag, out var tagHash))
                    continue;
                _excludedTags.Add(tagHash);
            }
        }

        private void PersistExcludedTags()
        {
            if (_registry == null) return;
            var selected = new List<string>();
            foreach (var tagHash in CollectProjectTags())
                if (_excludedTags.Contains(tagHash))
                    selected.Add(tagHash);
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

            foreach (var tagHash in tags)
            {
                var tagName = AvatarUploadRegistryStore.GetProjectTagName(_registry, tagHash);
                if (string.IsNullOrEmpty(tagName)) tagName = tagHash;
                var chipText = AvatarUploaderText.Lf("label.avatar_uploader.filter.tag_count", "{0} ({1})",
                    tagName, CountEntriesWithTag(tagHash));
                AddTagFilterChip(_includeTagChips, tagHash, tagName, false, chipText);
                AddTagFilterChip(_excludeTagChips, tagHash, tagName, true, chipText);
            }

            RefreshTagFilterChipStates();
            RebuildTagManager();
        }

        private void AddTagFilterChip(VisualElement? container, string tagHash, string tagName, bool exclude, string text)
        {
            if (container == null) return;

            var chip = new Button(() => ToggleTagFilter(tagHash, exclude)) { text = text };
            chip.AddToClassList("abu-tag-chip");
            chip.AddToClassList(exclude ? "abu-tag-chip--exclude" : "abu-tag-chip--include");
            chip.tooltip = exclude
                ? AvatarUploaderText.Lf("label.avatar_uploader.filter.exclude_chip_tooltip",
                    "Exclude avatars with project tag '{0}'. Click again to remove it from the exclude filter.", tagName)
                : AvatarUploaderText.Lf("label.avatar_uploader.filter.include_chip_tooltip",
                    "Include avatars with project tag '{0}'. Click again to remove it from the include filter.", tagName);
            chip.userData = new TagFilterChip(tagHash, exclude);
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
                if (tags.Contains(AvatarUploaderMetadata.ToProjectTagHash(candidate)))
                    return true;
            return false;
        }

        private string FormatTagFilterNames(HashSet<string> tags)
        {
            var names = new List<string>();
            foreach (var tagHash in CollectProjectTags())
            {
                if (!tags.Contains(tagHash)) continue;
                var tagName = AvatarUploadRegistryStore.GetProjectTagName(_registry, tagHash);
                names.Add(string.IsNullOrEmpty(tagName) ? tagHash : tagName);
            }

            return string.Join(", ", names);
        }

        private List<string> CollectProjectTags()
        {
            var tags = new List<string>();

            void AddTag(string? raw)
            {
                if (string.IsNullOrWhiteSpace(raw)) return;
                var hash = raw!.Trim();
                if (!AvatarUploaderMetadata.IsProjectTagHash(hash)) return;
                foreach (var existing in tags)
                    if (string.Equals(existing, hash, StringComparison.OrdinalIgnoreCase))
                        return;
                tags.Add(hash);
            }

            if (_registry != null && _registry.projectTags != null)
                foreach (var tag in _registry.projectTags)
                    AddTag(tag);

            return tags;
        }

        private List<string> ResolveProjectTagNames(List<string> tagHashes)
        {
            var names = new List<string>();
            foreach (var tagHash in tagHashes)
            {
                var tagName = AvatarUploadRegistryStore.GetProjectTagName(_registry, tagHash);
                if (tagName.Length > 0) names.Add(tagName);
            }

            return names;
        }

        private int CountEntriesWithTag(string tagHash)
        {
            var count = 0;
            foreach (var entry in _allEntries)
                if (HasProjectTag(entry, tagHash))
                    count++;
            return count;
        }

        private static bool HasProjectTag(AvatarUploadRegistryEntry entry, string tagHash)
        {
            if (entry.cachedProjectTags == null) return false;
            foreach (var candidate in entry.cachedProjectTags)
            {
                var normalized = AvatarUploaderMetadata.ToProjectTagHash(candidate);
                if (string.Equals(normalized, tagHash, StringComparison.OrdinalIgnoreCase)) return true;
            }

            return false;
        }

        private bool MatchesSearch(AvatarUploadRegistryEntry entry, string query)
        {
            if (ContainsText(entry.cachedAvatarName, query) || ContainsText(entry.assetPath, query) ||
                ContainsText(entry.hierarchyPath, query) || ContainsText(entry.id, query)) return true;
            if (entry.cachedProjectTags == null) return false;
            foreach (var tag in entry.cachedProjectTags)
            {
                if (ContainsText(tag, query)) return true;
                var tagName = AvatarUploadRegistryStore.GetProjectTagName(_registry, tag);
                if (ContainsText(tagName, query)) return true;
            }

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

            UpdateSelectAllState();
            UpdateDetail();
            UpdateActionState();
        }

    }
}
#endif
