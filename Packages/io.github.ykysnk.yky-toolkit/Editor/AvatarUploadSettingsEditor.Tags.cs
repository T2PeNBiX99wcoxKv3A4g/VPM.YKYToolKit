#if YKYTOOLKIT_VRC_AVATARS
using System;
using System.Collections.Generic;
using io.github.ykysnk.utils;
using UnityEditor;
using UnityEngine;
using UnityEngine.UIElements;

namespace io.github.ykysnk.ykyToolkit.Editor
{
    public sealed partial class AvatarUploadSettingsEditor : UnityEditor.Editor
    {
        // ---------- tag lists ----------

        private void RebuildVrchatTagRows()
        {
            if (_vrchatTagRows == null || _settings == null) return;
            _vrchatTagRows.Clear();
            var tags = _settings.vrchatTags ?? new List<string>();
            if (_vrchatTagsCountLabel != null)
                _vrchatTagsCountLabel.text = Tf("label.vrchat_tags.count", "{0} Tag(s)", tags.Count);

            foreach (var raw in tags)
            {
                var value = raw ?? string.Empty;
                var row = CreateListRow();
                row.Add(CreateListRowLabel(AvatarUploaderMetadata.DisplayAuthorTag(value)));
                row.Add(CreateRowButton(() => RemoveVrchatTag(value), T("label.remove", "Remove")));
                _vrchatTagRows.Add(row);
            }
        }

        private void AddVrchatTagFromInput()
        {
            if (_settings == null) return;
            var normalized = AvatarUploaderMetadata.NormalizeAuthorTag(_newVrchatTag);
            if (normalized.Length == 0) return;

            var existing = _settings.vrchatTags ?? new List<string>();
            foreach (var raw in existing)
            {
                if (string.Equals(AvatarUploaderMetadata.NormalizeAuthorTag(raw), normalized,
                        StringComparison.OrdinalIgnoreCase))
                    return;
            }

            ApplyChange(so =>
            {
                var prop = so.FindProperty("vrchatTags");
                var index = prop.arraySize;
                prop.InsertArrayElementAtIndex(index);
                prop.GetArrayElementAtIndex(index).stringValue = normalized;
            });
            _newVrchatTag = string.Empty;
            if (_vrchatTagInput != null) _vrchatTagInput.SetValueWithoutNotify(string.Empty);
            RefreshAddButtonStates();
            RebuildVrchatTagRows();
        }

        private void RemoveVrchatTag(string tag)
        {
            if (_settings == null) return;
            ApplyChange(so =>
            {
                var prop = so.FindProperty("vrchatTags");
                for (var i = prop.arraySize - 1; i >= 0; i--)
                {
                    var value = prop.GetArrayElementAtIndex(i).stringValue ?? string.Empty;
                    if (!string.Equals(value, tag, StringComparison.OrdinalIgnoreCase)) continue;
                    prop.DeleteArrayElementAtIndex(i);
                    break;
                }
            });
            RebuildVrchatTagRows();
        }

        private void RebuildProjectTagRows()
        {
            if (_settings == null) return;
            var registry = AvatarUploadRegistryStore.EnsureRegistry();
            if (_projectAssignedRows != null)
            {
                _projectAssignedRows.Clear();
                var assigned = _settings.projectTags ?? new List<string>();
                foreach (var raw in assigned)
                {
                    if (!AvatarUploadRegistryStore.TryResolveKnownProjectTagHash(registry, raw, out var hash)) continue;
                    var tag = AvatarUploadRegistryStore.GetProjectTagName(registry, hash);
                    if (tag.Length == 0) continue;
                    var row = CreateListRow();
                    row.Add(CreateListRowLabel(tag));
                    row.Add(CreateRowButton(() => RemoveProjectTagFromComponent(hash), T("label.remove", "Remove")));
                    _projectAssignedRows.Add(row);
                }
            }

            if (_projectAvailableRows != null)
            {
                _projectAvailableRows.Clear();
                var globalTags = registry != null ? registry.projectTags : null;
                if (globalTags != null && globalTags.Count > 0)
                {
                    var anyAvailable = false;
                    foreach (var rawHash in globalTags)
                    {
                        if (!AvatarUploaderMetadata.IsProjectTagHash(rawHash)) continue;
                        var hash = rawHash.Trim();
                        var tag = AvatarUploadRegistryStore.GetProjectTagName(registry, hash);
                        if (tag.Length == 0) continue;
                        if (HasProjectTag(_settings.projectTags, hash)) continue;
                        anyAvailable = true;
                        var row = CreateListRow();
                        row.Add(CreateListRowLabel(tag));
                        row.Add(CreateRowButton(() => AddProjectTagToComponent(hash), T("label.add", "Add")));
                        _projectAvailableRows.Add(row);
                    }

                    if (!anyAvailable)
                    {
                        _projectAvailableRows.Add(CreateHintLabel(T("label.project_tags.none_available",
                            "All project tags are already assigned.")));
                    }
                }
                else
                {
                    _projectAvailableRows.Add(CreateHintLabel(T("label.project_tags.none",
                        "No project tags yet. Add one below.")));
                }
            }
        }

        private void AddProjectTagFromInput()
        {
            if (_settings == null) return;
            var normalized = AvatarUploaderMetadata.NormalizeProjectTag(_newProjectTag);
            if (normalized.Length == 0) return;
            var hash = AvatarUploadRegistryStore.EnsureProjectTag(normalized);
            if (hash.Length == 0) return;
            AddProjectTagToComponent(hash);
            _newProjectTag = string.Empty;
            if (_projectTagInput != null) _projectTagInput.SetValueWithoutNotify(string.Empty);
            RefreshAddButtonStates();
        }

        private void AddProjectTagToComponent(string hash)
        {
            if (_settings == null) return;
            if (!AvatarUploaderMetadata.IsProjectTagHash(hash)) return;
            hash = hash.Trim().ToLowerInvariant();
            if (HasProjectTag(_settings.projectTags, hash)) return;
            ApplyChange(so =>
            {
                var prop = so.FindProperty("projectTags");
                var index = prop.arraySize;
                prop.InsertArrayElementAtIndex(index);
                prop.GetArrayElementAtIndex(index).stringValue = hash;
            });
            RebuildProjectTagRows();
        }

        private void RemoveProjectTagFromComponent(string hash)
        {
            if (_settings == null) return;
            ApplyChange(so =>
            {
                var prop = so.FindProperty("projectTags");
                for (var i = prop.arraySize - 1; i >= 0; i--)
                {
                    var value = AvatarUploaderMetadata.ToProjectTagHash(
                        prop.GetArrayElementAtIndex(i).stringValue);
                    if (!string.Equals(value, hash, StringComparison.OrdinalIgnoreCase)) continue;
                    prop.DeleteArrayElementAtIndex(i);
                    break;
                }
            });
            RebuildProjectTagRows();
        }

        private static bool HasProjectTag(List<string>? tags, string hash)
        {
            if (tags == null) return false;
            foreach (var raw in tags)
            {
                var existing = AvatarUploaderMetadata.ToProjectTagHash(raw);
                if (string.Equals(existing, hash, StringComparison.OrdinalIgnoreCase)) return true;
            }

            return false;
        }

        // ---------- derived state / thumbnail ----------

        private void RefreshDerivedFields()
        {
            if (!_built || _settings == null) return;

            if (_nameHint != null)
            {
                var empty = string.IsNullOrWhiteSpace(_settings.avatarName);
                _nameHint.text = Tf("hint.avatar_name_empty",
                    "Avatar name is empty. The GameObject name '{0}' will be used.", _settings.gameObject.name);
                _nameHint.style.display = empty ? DisplayStyle.Flex : DisplayStyle.None;
            }

            if (_contentWarningsFoldout != null)
            {
                var count = 0;
                foreach (var entry in AvatarUploaderMetadata.ContentWarnings)
                {
                    if ((_settings.contentWarnings & entry.Warning) != 0) count++;
                }
                var countText = Tf("label.content_warnings.count", "{0}/5 Selected", count);
                _contentWarningsFoldout.text = $"{T("label.content_warnings", "Content Warnings")} {countText}";
            }

            if (_secondaryStylePopup != null)
                _secondaryStylePopup.SetEnabled(!string.IsNullOrEmpty(_settings.primaryStyleId));
            if (_secondaryHint != null)
            {
                _secondaryHint.text = T("label.style.secondary_hint",
                    "Select a Primary Style first to choose a Secondary Style.");
                _secondaryHint.style.display = string.IsNullOrEmpty(_settings.primaryStyleId)
                    ? DisplayStyle.Flex
                    : DisplayStyle.None;
            }

            if (_backgroundColorRow != null)
                _backgroundColorRow.style.display = _settings.fillBackground ? DisplayStyle.Flex : DisplayStyle.None;

            RefreshAddButtonStates();
        }

        private void RefreshAddButtonStates()
        {
            if (_vrchatTagAddButton != null)
                _vrchatTagAddButton.SetEnabled(AvatarUploaderMetadata.NormalizeAuthorTag(_newVrchatTag).Length > 0);
            if (_projectTagAddButton != null)
                _projectTagAddButton.SetEnabled(AvatarUploaderMetadata.NormalizeProjectTag(_newProjectTag).Length > 0);
        }

    }
}
#endif
