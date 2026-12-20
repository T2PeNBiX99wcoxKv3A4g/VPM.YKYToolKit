#if YKYTOOLKIT_VRC_AVATARS
using System;
using System.Collections.Generic;
using System.Reflection;
using io.github.ykysnk.utils;
using UnityEditor;
using UnityEditor.UIElements;
using UnityEngine;
using UnityEngine.SceneManagement;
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
                SetThumbnailMessage(T("label.capture_whitelist.scene_only",
                    "Whitelist entries must be GameObjects in a loaded scene."), MessageType.Warning);
                RefreshCaptureWhitelistFieldState();
                return;
            }

            if (!HasCaptureWhitelistObject(target))
            {
                _settings.captureWhitelist ??= new List<GameObject>();
                Undo.RecordObject(_settings, "Add Capture Whitelist Object");
                _settings.captureWhitelist.Add(target);
                EditorUtility.SetDirty(_settings);
                if (PrefabUtility.IsPartOfPrefabInstance(_settings))
                    PrefabUtility.RecordPrefabInstancePropertyModifications(_settings);
                AvatarUploadRegistryStore.Register(_settings);
            }

            _captureWhitelistField.SetValueWithoutNotify(null);
            serializedObject.Update();
            RebuildCaptureWhitelistRows();
            RefreshCaptureWhitelistFieldState();
        }

        private void RemoveCaptureWhitelistAt(int index)
        {
            if (_settings == null || _settings.captureWhitelist == null) return;
            if (index < 0 || index >= _settings.captureWhitelist.Count) return;
            Undo.RecordObject(_settings, "Remove Capture Whitelist Object");
            _settings.captureWhitelist.RemoveAt(index);
            EditorUtility.SetDirty(_settings);
            if (PrefabUtility.IsPartOfPrefabInstance(_settings))
                PrefabUtility.RecordPrefabInstancePropertyModifications(_settings);
            AvatarUploadRegistryStore.Register(_settings);
            serializedObject.Update();
            RebuildCaptureWhitelistRows();
            RefreshCaptureWhitelistFieldState();
        }

        private void RebuildCaptureWhitelistRows()
        {
            if (_captureWhitelistRows == null || _settings == null) return;
            _captureWhitelistRows.Clear();
            var list = _settings.captureWhitelist;
            if (list == null || list.Count == 0)
            {
                var empty = CreateHintLabel(T("label.capture_whitelist.empty", "No whitelist objects."));
                empty.style.marginLeft = 0f;
                _captureWhitelistRows.Add(empty);
                return;
            }

            for (var i = 0; i < list.Count; i++)
            {
                var index = i;
                var target = list[i];
                var row = CreateListRow();

                var fieldWrapper = new VisualElement();
                fieldWrapper.style.flexGrow = 1f;
                fieldWrapper.style.flexShrink = 1f;
                fieldWrapper.style.minWidth = 0f;
                fieldWrapper.style.marginTop = 0f;
                fieldWrapper.style.marginBottom = 0f;
                fieldWrapper.style.marginLeft = 0f;
                fieldWrapper.style.marginRight = 4f;

                var objectField = new ObjectField
                {
                    objectType = typeof(GameObject),
                    allowSceneObjects = true,
                    value = target
                };
                objectField.style.flexGrow = 1f;
                objectField.style.flexShrink = 1f;
                objectField.style.minWidth = 0f;
                objectField.style.marginTop = 0f;
                objectField.style.marginBottom = 0f;
                objectField.style.marginLeft = 0f;
                objectField.style.marginRight = 0f;
                var fieldLabel = objectField.Q<Label>(className: "unity-base-field__label");
                if (fieldLabel != null) fieldLabel.style.display = DisplayStyle.None;
                // The ObjectField itself stays enabled so it keeps the normal scene-object field appearance, but
                // input is blocked by preventing picking on the field and covering it with a click target.
                objectField.pickingMode = PickingMode.Ignore;
                objectField.focusable = false;
                foreach (var child in objectField.Children())
                    DisablePickingRecursive(child);
                fieldWrapper.Add(objectField);

                var clickTarget = new VisualElement();
                clickTarget.style.position = Position.Absolute;
                clickTarget.style.left = 0f;
                clickTarget.style.right = 0f;
                clickTarget.style.top = 0f;
                clickTarget.style.bottom = 0f;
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
                fieldWrapper.Add(clickTarget);
                row.Add(fieldWrapper);

                var remove = new Button(() => RemoveCaptureWhitelistAt(index))
                {
                    text = T("label.remove", "Remove")
                };
                StyleRowButton(remove);
                row.Add(remove);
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
        }

        private bool HasCaptureWhitelistObject(GameObject target)
        {
            if (_settings == null || _settings.captureWhitelist == null || target == null) return false;
            foreach (var item in _settings.captureWhitelist)
                if (item == target) return true;
            return false;
        }

    }
}
#endif
