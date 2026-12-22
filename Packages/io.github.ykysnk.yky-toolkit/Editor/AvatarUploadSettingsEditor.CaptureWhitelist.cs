#if YKYTOOLKIT_VRC_AVATARS
using System;
using System.Collections.Generic;
using io.github.ykysnk.utils;
using UnityEditor;
using UnityEditor.UIElements;
using UnityEngine;
using UnityEngine.UIElements;

namespace io.github.ykysnk.ykyToolkit.Editor
{
    public sealed partial class AvatarUploadSettingsEditor : UnityEditor.Editor
    {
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

            ApplyCaptureWhitelistChange("Add Capture Whitelist Object", property =>
            {
                DeduplicateCaptureWhitelistProperty(property);
                if (CaptureWhitelistPropertyContains(property, target)) return;
                var index = property.arraySize;
                property.InsertArrayElementAtIndex(index);
                property.GetArrayElementAtIndex(index).objectReferenceValue = target;
            });

            _captureWhitelistField.SetValueWithoutNotify(null);
            serializedObject.Update();
            RebuildCaptureWhitelistRows();
            RefreshCaptureWhitelistFieldState();
            SetCaptureWhitelistMessage(string.Empty, MessageType.None);
        }

        private bool ApplyCaptureWhitelistChange(string undoName, Action<SerializedProperty> mutate)
        {
            if (_settings == null || serializedObject == null) return false;
            serializedObject.Update();
            var property = serializedObject.FindProperty("captureWhitelist");
            if (property == null || !property.isArray) return false;
            mutate(property);
            if (!serializedObject.hasModifiedProperties) return false;

            Undo.RecordObject(_settings, undoName);
            if (!serializedObject.ApplyModifiedProperties()) return false;
            EditorUtility.SetDirty(_settings);
            if (PrefabUtility.IsPartOfPrefabInstance(_settings))
                PrefabUtility.RecordPrefabInstancePropertyModifications(_settings);
            AvatarUploadRegistryStore.Register(_settings);
            return true;
        }

        private static bool PropertyHasDuplicateReferences(SerializedProperty property)
        {
            var seen = new HashSet<int>();
            for (var i = 0; i < property.arraySize; i++)
            {
                var item = property.GetArrayElementAtIndex(i).objectReferenceValue;
                if (item == null) continue;
                if (!seen.Add(item.GetInstanceID())) return true;
            }

            return false;
        }

        private static bool DeduplicateCaptureWhitelistProperty(SerializedProperty property)
        {
            var removed = false;
            var seen = new HashSet<int>();
            for (var i = property.arraySize - 1; i >= 0; i--)
            {
                var item = property.GetArrayElementAtIndex(i).objectReferenceValue;
                if (item == null) continue;
                if (seen.Add(item.GetInstanceID())) continue;
                RemovePropertyArrayElement(property, i);
                removed = true;
            }

            return removed;
        }

        private static bool CaptureWhitelistPropertyContains(SerializedProperty property, GameObject target)
        {
            if (target == null) return false;
            var targetId = target.GetInstanceID();
            for (var i = 0; i < property.arraySize; i++)
            {
                var item = property.GetArrayElementAtIndex(i).objectReferenceValue;
                if (item != null && item.GetInstanceID() == targetId) return true;
            }

            return false;
        }

        private static void RemovePropertyArrayElement(SerializedProperty property, int index)
        {
            if (property == null || index < 0 || index >= property.arraySize) return;
            var size = property.arraySize;
            property.DeleteArrayElementAtIndex(index);
            // Deleting an ObjectReference array element first clears the reference; remove the null slot too.
            if (property.arraySize == size) property.DeleteArrayElementAtIndex(index);
        }

        private void DeduplicateCaptureWhitelistIfNeeded()
        {
            if (_settings == null || serializedObject == null) return;
            serializedObject.Update();
            var property = serializedObject.FindProperty("captureWhitelist");
            if (property == null || !property.isArray || !PropertyHasDuplicateReferences(property)) return;
            ApplyCaptureWhitelistChange("Deduplicate Capture Whitelist", p => DeduplicateCaptureWhitelistProperty(p));
            serializedObject.Update();
        }

        private void AutoDetectCaptureWhitelist()
        {
            if (_settings == null) return;

            if (EditorUtility.IsPersistent(_settings) || !_settings.gameObject.scene.IsValid() ||
                !_settings.gameObject.scene.isLoaded)
            {
                SetCaptureWhitelistMessage(T("label.capture_whitelist.auto_detect_scene_only",
                    "Select an avatar in a loaded scene to auto detect whitelist objects."), MessageType.Warning);
                return;
            }

            FlushPendingChanges(_settings);
            var candidates = _settings.FindAutoDetectedCaptureWhitelistObjects();
            var added = 0;
            ApplyCaptureWhitelistChange("Auto Detect Capture Whitelist", property =>
            {
                DeduplicateCaptureWhitelistProperty(property);
                foreach (var candidate in candidates)
                {
                    if (candidate == null) continue;
                    if (CaptureWhitelistPropertyContains(property, candidate)) continue;
                    var index = property.arraySize;
                    property.InsertArrayElementAtIndex(index);
                    property.GetArrayElementAtIndex(index).objectReferenceValue = candidate;
                    added++;
                }
            });

            serializedObject.Update();
            RebuildCaptureWhitelistRows();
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
            RebuildCaptureWhitelistRows();
            RefreshCaptureWhitelistFieldState();
        }

        private void RebuildCaptureWhitelistRows()
        {
            if (_captureWhitelistRows == null || _settings == null) return;
            _captureWhitelistRows.Clear();
            var list = _settings.captureWhitelist;
            var hasItems = list != null && list.Count > 0;
            if (_captureWhitelistEmptyLabel != null)
                _captureWhitelistEmptyLabel.style.display = hasItems ? DisplayStyle.None : DisplayStyle.Flex;
            if (!hasItems || captureWhitelistRowUxml == null) return;

            for (var i = 0; i < list!.Count; i++)
            {
                var index = i;
                var target = list[i];
                var row = captureWhitelistRowUxml.CloneTree();
                row.AddToClassList("yky-upload-settings__whitelist-row");

                var objectField = row.Q<ObjectField>("captureWhitelistObject");
                if (objectField != null)
                {
                    objectField.objectType = typeof(GameObject);
                    objectField.allowSceneObjects = true;
                    objectField.SetValueWithoutNotify(target);
                    var fieldLabel = objectField.Q<Label>(className: "unity-base-field__label");
                    if (fieldLabel != null) fieldLabel.style.display = DisplayStyle.None;
                    // The ObjectField stays enabled so it keeps the normal scene-object field appearance, but input
                    // is blocked by preventing picking on the field and covering it with a click target.
                    objectField.pickingMode = PickingMode.Ignore;
                    objectField.focusable = false;
                    foreach (var child in objectField.Children())
                        DisablePickingRecursive(child);
                }

                var removeButton = row.Q<Button>("removeButton");
                if (removeButton != null)
                {
                    removeButton.text = T("label.remove", "Remove");
                    removeButton.clicked += () => RemoveCaptureWhitelistAt(index);
                }

                var clickTarget = row.Q<VisualElement>("clickTarget");
                if (clickTarget != null)
                {
                    clickTarget.pickingMode = PickingMode.Position;
                    clickTarget.focusable = false;
                    clickTarget.tooltip = target != null
                        ? (target.scene.IsValid() ? target.scene.path + " / " + target.name : target.name)
                        : T("label.capture_whitelist.missing", "(Missing)");
                    if (target != null)
                    {
                        var capturedTarget = target;
                        clickTarget.RegisterCallback<MouseDownEvent>(evt =>
                        {
                            if (evt.button != 0) return;
                            SelectCaptureWhitelistObject(capturedTarget);
                            evt.StopPropagation();
                        });
                    }
                    clickTarget.RegisterCallback<DragEnterEvent>(evt => evt.StopPropagation());
                    clickTarget.RegisterCallback<DragPerformEvent>(evt => evt.StopPropagation());
                }

                _captureWhitelistRows.Add(row);
            }
        }

        private static void DisablePickingRecursive(VisualElement element)
        {
            if (element == null) return;
            element.pickingMode = PickingMode.Ignore;
            element.focusable = false;
            foreach (var child in element.Children())
                DisablePickingRecursive(child);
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
