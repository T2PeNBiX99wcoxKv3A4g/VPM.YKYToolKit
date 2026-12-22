#if YKYTOOLKIT_VRC_AVATARS
using System;
using UnityEditor.UIElements;
using UnityEngine;
using UnityEngine.UIElements;

namespace io.github.ykysnk.ykyToolkit.Editor
{
    /// <summary>
    ///     Reusable inspector row for one capture-whitelist entry. The visual structure lives in
    ///     AvatarUploadSettingsEditor.CaptureWhitelistRow.uxml; this element exposes binding for the target object,
    ///     selection click and remove action.
    /// </summary>
    public sealed class AvatarUploadSettingsCaptureWhitelistRow : VisualElement
    {
        public new class UxmlFactory : UxmlFactory<AvatarUploadSettingsCaptureWhitelistRow, UxmlTraits>
        {
        }

        public new class UxmlTraits : VisualElement.UxmlTraits
        {
        }

        private ObjectField? _objectField;
        private VisualElement? _clickTarget;
        private Button? _removeButton;
        private GameObject? _target;
        private Action? _onRemove;
        private Action<GameObject>? _onSelect;
        private bool _wired;

        public void Bind(GameObject? target, Action? onRemove, Action<GameObject>? onSelect, string removeText,
            string missingText)
        {
            EnsureWired();
            _target = target;
            _onRemove = onRemove;
            _onSelect = onSelect;

            if (_objectField != null)
            {
                _objectField.objectType = typeof(GameObject);
                _objectField.allowSceneObjects = true;
                _objectField.SetValueWithoutNotify(target);
                var fieldLabel = _objectField.Q<Label>(className: "unity-base-field__label");
                if (fieldLabel != null) fieldLabel.style.display = DisplayStyle.None;
                // Keep the normal scene-object field appearance, but block picking; the click target handles it.
                _objectField.pickingMode = PickingMode.Ignore;
                _objectField.focusable = false;
                DisablePickingRecursive(_objectField);
            }

            if (_removeButton != null) _removeButton.text = removeText;
            if (_clickTarget != null)
            {
                _clickTarget.pickingMode = PickingMode.Position;
                _clickTarget.focusable = false;
                _clickTarget.tooltip = target != null
                    ? (target.scene.IsValid() ? target.scene.path + " / " + target.name : target.name)
                    : missingText;
            }
        }

        private void EnsureWired()
        {
            if (_wired) return;
            _wired = true;

            _objectField = this.Q<ObjectField>("captureWhitelistObject");
            _clickTarget = this.Q<VisualElement>("clickTarget");
            _removeButton = this.Q<Button>("removeButton");

            if (_removeButton != null)
                _removeButton.clicked += () => _onRemove?.Invoke();

            if (_clickTarget == null) return;
            _clickTarget.RegisterCallback<MouseDownEvent>(evt =>
            {
                if (evt.button != 0 || _target == null) return;
                _onSelect?.Invoke(_target);
                evt.StopPropagation();
            });
            _clickTarget.RegisterCallback<DragEnterEvent>(evt => evt.StopPropagation());
            _clickTarget.RegisterCallback<DragPerformEvent>(evt => evt.StopPropagation());
        }

        private static void DisablePickingRecursive(VisualElement element)
        {
            if (element == null) return;
            element.pickingMode = PickingMode.Ignore;
            element.focusable = false;
            foreach (var child in element.Children())
                DisablePickingRecursive(child);
        }
    }
}
#endif
