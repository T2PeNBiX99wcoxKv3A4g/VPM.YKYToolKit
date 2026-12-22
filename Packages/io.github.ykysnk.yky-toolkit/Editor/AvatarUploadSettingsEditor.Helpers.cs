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
        private void FlushPendingChanges(AvatarUploadSettings settings)
        {
            if (serializedObject.ApplyModifiedProperties()) AvatarUploadRegistryStore.Register(settings);
        }

        private void SetThumbnailMessage(string message, MessageType messageType)
        {
            _thumbnailMessage = message ?? string.Empty;
            _thumbnailMessageType = messageType;
            ApplyMessage(_thumbnailMessageLabel, _thumbnailMessage, _thumbnailMessageType);
        }

        private void SetCaptureWhitelistMessage(string message, MessageType messageType)
        {
            _captureWhitelistMessage = message ?? string.Empty;
            _captureWhitelistMessageType = messageType;
            ApplyMessage(_captureWhitelistMessageLabel, _captureWhitelistMessage, _captureWhitelistMessageType);
        }

        private static void ApplyMessage(Label? label, string message, MessageType messageType)
        {
            if (label == null) return;
            label.text = message;
            label.style.display = string.IsNullOrEmpty(message) ? DisplayStyle.None : DisplayStyle.Flex;
            label.style.color = messageType switch
            {
                MessageType.Error => ErrorColor,
                MessageType.Warning => WarningColor,
                _ => MutedColor
            };
        }

        private void CleanupLegacyPrefabPropertyModifications(string propertyName)
        {
            if (_settings == null || string.IsNullOrEmpty(propertyName) ||
                !PrefabUtility.IsPartOfPrefabInstance(_settings)) return;
            var modifications = PrefabUtility.GetPropertyModifications(_settings);
            if (modifications == null || modifications.Length == 0) return;
            var kept = new List<PropertyModification>(modifications.Length);
            var changed = false;
            foreach (var modification in modifications)
            {
                if (string.Equals(modification.propertyPath, propertyName, StringComparison.Ordinal))
                {
                    changed = true;
                    continue;
                }

                kept.Add(modification);
            }

            if (changed) PrefabUtility.SetPropertyModifications(_settings, kept.ToArray());
        }

        private void BindPlatformToggle(Toggle? toggle, string propertyName, bool value)
        {
            if (toggle == null) return;
            toggle.SetValueWithoutNotify(value);
            toggle.RegisterValueChangedCallback(evt =>
            {
                ApplyChange(so => so.FindProperty(propertyName).boolValue = evt.newValue);
            });
        }

        private void ApplyChange(Action<SerializedObject> mutate)
        {
            if (_settings == null) return;
            serializedObject.Update();
            mutate(serializedObject);
            if (!serializedObject.ApplyModifiedProperties()) return;
            EditorUtility.SetDirty(_settings);
            AvatarUploadRegistryStore.Register(_settings);
        }

        // ---------- dynamic row helpers ----------

        private static Label CreateHintLabel(string text = "")
        {
            var label = new Label(text);
            label.AddToClassList("yky-hint");
            label.AddToClassList("yky-upload-settings__hint");
            label.AddToClassList("yky-upload-settings__hint--flush");
            return label;
        }

        private static VisualElement CreateListRow()
        {
            var row = new VisualElement();
            row.AddToClassList("yky-upload-settings__list-row");
            return row;
        }

        private static Label CreateListRowLabel(string text)
        {
            var label = new Label(text);
            label.AddToClassList("yky-upload-settings__list-label");
            return label;
        }

        private static Button CreateRowButton(Action onClick, string text)
        {
            var button = new Button(onClick)
            {
                text = text
            };
            button.AddToClassList("yky-button--small");
            button.AddToClassList("yky-upload-settings__row-button");
            return button;
        }

        private static Component? FindAvatarDescriptor(GameObject gameObject)
        {
            if (gameObject == null) return null;
            var components = gameObject.GetComponents<Component>();
            foreach (var component in components)
            {
                if (component == null) continue;
                var type = component.GetType();
                if (!string.Equals(type.FullName, "VRC.SDK3.Avatars.Components.VRCAvatarDescriptor",
                        StringComparison.Ordinal)) continue;
                return component;
            }

            return null;
        }

        private static string T(string suffix, string fallback) =>
            AvatarUploaderText.L(KeyPrefix + suffix, fallback);

        private static string Tf(string suffix, string fallback, params object?[] args) =>
            AvatarUploaderText.Lf(KeyPrefix + suffix, fallback, args);
    }
}
#endif
