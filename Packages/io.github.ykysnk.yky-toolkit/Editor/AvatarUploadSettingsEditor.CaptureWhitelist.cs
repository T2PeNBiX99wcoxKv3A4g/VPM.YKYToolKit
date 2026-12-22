#if YKYTOOLKIT_VRC_AVATARS
using System;
using System.Collections.Generic;
using System.Globalization;
using io.github.ykysnk.utils;
using UnityEditor;
using UnityEditor.UIElements;
using UnityEngine;
using UnityEngine.UIElements;

namespace io.github.ykysnk.ykyToolkit.Editor
{
    public sealed partial class AvatarUploadSettingsEditor : UnityEditor.Editor
    {
        private const string CaptureWhitelistPropertyName = "captureWhitelistPaths";

        private void AddCaptureWhitelistFromField()
        {
            if (_settings == null || _captureWhitelistField == null) return;
            var target = _captureWhitelistField.value as GameObject;
            if (target == null) return;
            if (EditorUtility.IsPersistent(target))
            {
                SetCaptureWhitelistMessage(T("label.capture_whitelist.scene_only",
                    "Whitelist entries must be GameObjects in a loaded scene."), MessageType.Warning);
                RefreshCaptureWhitelistFieldState();
                return;
            }

            var path = AvatarUploadSettings.BuildCaptureWhitelistPath(target,
                _settings.gameObject != null ? _settings.gameObject.scene : default);
            if (path.Length == 0)
            {
                SetCaptureWhitelistMessage(T("label.capture_whitelist.scene_only",
                    "Whitelist entries must be GameObjects in a loaded scene."), MessageType.Warning);
                RefreshCaptureWhitelistFieldState();
                return;
            }

            ApplyCaptureWhitelistChange("Add Capture Whitelist Object", property =>
            {
                DeduplicateCaptureWhitelistProperty(property);
                if (WhitelistPathPropertyContains(property, path)) return;
                var index = property.arraySize;
                property.InsertArrayElementAtIndex(index);
                property.GetArrayElementAtIndex(index).stringValue = path;
            });

            _captureWhitelistField.SetValueWithoutNotify(null);
            serializedObject.Update();
            RebuildCaptureWhitelistList();
            RefreshCaptureWhitelistFieldState();
            SetCaptureWhitelistMessage(string.Empty, MessageType.None);
        }

        private bool ApplyCaptureWhitelistChange(string undoName, Action<SerializedProperty> mutate)
        {
            if (_settings == null || serializedObject == null) return false;
            serializedObject.Update();
            var property = serializedObject.FindProperty(CaptureWhitelistPropertyName);
            if (property == null || !property.isArray) return false;
            mutate(property);
            if (!serializedObject.hasModifiedProperties) return false;

            Undo.RecordObject(_settings, undoName);
            if (!serializedObject.ApplyModifiedProperties()) return false;
            EditorUtility.SetDirty(_settings);
            if (PrefabUtility.IsPartOfPrefabInstance(_settings))
                PrefabUtility.RecordPrefabInstancePropertyModifications(_settings);
            AvatarUploadRegistryStore.Register(_settings);
            CleanupCaptureWhitelistPrefabOverrides();
            return true;
        }

        private void MigrateLegacyCaptureWhitelistIfNeeded()
        {
            if (_settings == null || serializedObject == null) return;
            serializedObject.Update();
            var legacyProperty = serializedObject.FindProperty("captureWhitelist");
            var pathsProperty = serializedObject.FindProperty(CaptureWhitelistPropertyName);
            if (pathsProperty == null || !pathsProperty.isArray) return;

            var migrated = false;
            if (legacyProperty != null && legacyProperty.isArray && legacyProperty.arraySize > 0)
            {
                var primaryScene = _settings.gameObject != null ? _settings.gameObject.scene : default;
                var hadObjectReferences = false;
                for (var i = 0; i < legacyProperty.arraySize; i++)
                {
                    var target = legacyProperty.GetArrayElementAtIndex(i).objectReferenceValue as GameObject;
                    if (target == null) continue;
                    hadObjectReferences = true;
                    var path = AvatarUploadSettings.BuildCaptureWhitelistPath(target, primaryScene);
                    if (path.Length == 0 || WhitelistPathPropertyContains(pathsProperty, path)) continue;
                    var index = pathsProperty.arraySize;
                    pathsProperty.InsertArrayElementAtIndex(index);
                    pathsProperty.GetArrayElementAtIndex(index).stringValue = path;
                }

                if (hadObjectReferences)
                {
                    legacyProperty.arraySize = 0;
                    migrated = true;
                }
            }

            if (migrated)
            {
                Undo.RecordObject(_settings, "Migrate Capture Whitelist");
                serializedObject.ApplyModifiedProperties();
                EditorUtility.SetDirty(_settings);
                if (PrefabUtility.IsPartOfPrefabInstance(_settings))
                    PrefabUtility.RecordPrefabInstancePropertyModifications(_settings);
                AvatarUploadRegistryStore.Register(_settings);
                serializedObject.Update();
            }

            CleanupCaptureWhitelistPrefabOverrides();
        }

        private void CleanupCaptureWhitelistPrefabOverrides()
        {
            if (_settings == null || !PrefabUtility.IsPartOfPrefabInstance(_settings)) return;
            var modifications = PrefabUtility.GetPropertyModifications(_settings);
            if (modifications == null || modifications.Length == 0) return;

            var pathCount = _settings.captureWhitelistPaths != null ? _settings.captureWhitelistPaths.Count : 0;
            var kept = new List<PropertyModification>(modifications.Length);
            var changed = false;
            const string dataPrefix = CaptureWhitelistPropertyName + ".Array.data[";
            foreach (var modification in modifications)
            {
                var propertyPath = modification.propertyPath;
                if (propertyPath != null)
                {
                    // Legacy object references cannot be saved into prefab variants; drop those overrides.
                    if (propertyPath == "captureWhitelist" ||
                        propertyPath.StartsWith("captureWhitelist.Array", StringComparison.Ordinal))
                    {
                        changed = true;
                        continue;
                    }

                    // Array element deletions can leave overrides for indices that no longer exist.
                    if (propertyPath.StartsWith(dataPrefix, StringComparison.Ordinal))
                    {
                        var close = propertyPath.IndexOf(']', dataPrefix.Length);
                        if (close > dataPrefix.Length &&
                            int.TryParse(propertyPath.Substring(dataPrefix.Length, close - dataPrefix.Length),
                                NumberStyles.None, CultureInfo.InvariantCulture, out var index) &&
                            index >= pathCount)
                        {
                            changed = true;
                            continue;
                        }
                    }
                }

                kept.Add(modification);
            }

            if (changed) PrefabUtility.SetPropertyModifications(_settings, kept.ToArray());
        }

        private static bool PropertyHasDuplicatePaths(SerializedProperty property)
        {
            var seen = new HashSet<string>(StringComparer.Ordinal);
            for (var i = 0; i < property.arraySize; i++)
            {
                var value = property.GetArrayElementAtIndex(i).stringValue;
                if (string.IsNullOrWhiteSpace(value) || !seen.Add(value.Trim())) return true;
            }

            return false;
        }

        private static bool DeduplicateCaptureWhitelistProperty(SerializedProperty property)
        {
            var removed = false;
            var seen = new HashSet<string>(StringComparer.Ordinal);
            for (var i = 0; i < property.arraySize;)
            {
                var element = property.GetArrayElementAtIndex(i);
                var value = element.stringValue;
                if (string.IsNullOrWhiteSpace(value))
                {
                    RemovePropertyArrayElement(property, i);
                    removed = true;
                    continue;
                }

                var trimmed = value.Trim();
                if (!string.Equals(value, trimmed, StringComparison.Ordinal))
                {
                    element.stringValue = trimmed;
                    removed = true;
                }

                if (!seen.Add(trimmed))
                {
                    RemovePropertyArrayElement(property, i);
                    removed = true;
                    continue;
                }

                i++;
            }

            return removed;
        }

        private static bool WhitelistPathPropertyContains(SerializedProperty property, string path)
        {
            for (var i = 0; i < property.arraySize; i++)
            {
                if (string.Equals(property.GetArrayElementAtIndex(i).stringValue, path, StringComparison.Ordinal))
                    return true;
            }

            return false;
        }

        private static void RemovePropertyArrayElement(SerializedProperty property, int index)
        {
            if (property == null || index < 0 || index >= property.arraySize) return;
            var size = property.arraySize;
            property.DeleteArrayElementAtIndex(index);
            if (property.arraySize == size) property.DeleteArrayElementAtIndex(index);
        }

        private void DeduplicateCaptureWhitelistIfNeeded()
        {
            if (_settings == null || serializedObject == null) return;
            serializedObject.Update();
            var property = serializedObject.FindProperty(CaptureWhitelistPropertyName);
            if (property == null || !property.isArray || !PropertyHasDuplicatePaths(property)) return;
            ApplyCaptureWhitelistChange("Deduplicate Capture Whitelist",
                p => DeduplicateCaptureWhitelistProperty(p));
            serializedObject.Update();
        }

        private void AutoDetectCaptureWhitelist()
        {
            if (_settings == null) return;

            if (EditorUtility.IsPersistent(_settings) || _settings.gameObject.scene.IsValid() == false ||
                !_settings.gameObject.scene.isLoaded)
            {
                SetCaptureWhitelistMessage(T("label.capture_whitelist.auto_detect_scene_only",
                    "Select an avatar in a loaded scene to auto detect whitelist objects."), MessageType.Warning);
                return;
            }

            FlushPendingChanges(_settings);
            var primaryScene = _settings.gameObject.scene;
            var candidates = _settings.FindAutoDetectedCaptureWhitelistObjects();
            var added = 0;
            ApplyCaptureWhitelistChange("Auto Detect Capture Whitelist", property =>
            {
                DeduplicateCaptureWhitelistProperty(property);
                foreach (var candidate in candidates)
                {
                    if (candidate == null) continue;
                    var path = AvatarUploadSettings.BuildCaptureWhitelistPath(candidate, primaryScene);
                    if (path.Length == 0 || WhitelistPathPropertyContains(property, path)) continue;
                    var index = property.arraySize;
                    property.InsertArrayElementAtIndex(index);
                    property.GetArrayElementAtIndex(index).stringValue = path;
                    added++;
                }
            });

            serializedObject.Update();
            RebuildCaptureWhitelistList();
            RefreshCaptureWhitelistFieldState();
            SetCaptureWhitelistMessage(added > 0
                    ? Tf("label.capture_whitelist.auto_detected",
                        "Added {0} auto-detected scene lighting object(s) to the whitelist.", added)
                    : T("label.capture_whitelist.auto_detect_none",
                        "No new scene lighting objects were found to add."),
                MessageType.None);
        }

        private void RemoveCaptureWhitelistAt(int index)
        {
            if (_settings == null) return;
            ApplyCaptureWhitelistChange("Remove Capture Whitelist Object",
                property => RemovePropertyArrayElement(property, index));
            serializedObject.Update();
            RebuildCaptureWhitelistList();
            RefreshCaptureWhitelistFieldState();
        }

        private VisualElement CreateCaptureWhitelistRow()
        {
            if (captureWhitelistRowUxml == null) return new VisualElement();
            return captureWhitelistRowUxml.CloneTree();
        }

        private void BindCaptureWhitelistRow(VisualElement element, int index)
        {
            if (_settings == null || element == null) return;
            var row = element.Q<AvatarUploadSettingsCaptureWhitelistRow>("captureWhitelistRow");
            if (row == null) return;

            var paths = _settings.captureWhitelistPaths;
            var path = paths != null && index >= 0 && index < paths.Count ? paths[index] : string.Empty;
            var target = _settings.ResolveCaptureWhitelistPath(path);
            var missing = T("label.capture_whitelist.missing", "(Missing)");
            row.Bind(target, () => RemoveCaptureWhitelistAt(index), SelectCaptureWhitelistObject,
                T("label.remove", "Remove"),
                string.IsNullOrEmpty(path) ? missing : missing + " (" + path + ")");
        }

        private void RebuildCaptureWhitelistList()
        {
            if (_captureWhitelistList == null || _settings == null) return;
            serializedObject.Update();
            _captureWhitelistList.itemsSource = _settings.captureWhitelistPaths;
            _captureWhitelistList.Rebuild();
        }

        private static void SelectCaptureWhitelistObject(GameObject? target)
        {
            if (target == null) return;
            try
            {
                Selection.activeGameObject = target;
                EditorGUIUtility.PingObject(target);
            }
            catch (Exception exception)
            {
                Utils.LogWarning(nameof(AvatarUploadSettingsEditor),
                    $"Could not select whitelist object '{target.name}': {exception.Message}");
            }
        }

        private void RefreshCaptureWhitelistFieldState()
        {
            if (_captureWhitelistAddButton != null) _captureWhitelistAddButton.SetEnabled(_settings != null);
            if (_captureWhitelistAutoDetectButton != null)
                _captureWhitelistAutoDetectButton.SetEnabled(_settings != null);
        }

    }
}
#endif
