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
            if (_thumbnailMessageLabel == null) return;
            _thumbnailMessageLabel.text = _thumbnailMessage;
            _thumbnailMessageLabel.style.display = string.IsNullOrEmpty(_thumbnailMessage)
                ? DisplayStyle.None
                : DisplayStyle.Flex;
            _thumbnailMessageLabel.style.color = _thumbnailMessageType switch
            {
                MessageType.Error => ErrorColor,
                MessageType.Warning => WarningColor,
                _ => MutedColor
            };
        }

        private void AddPlatformToggle(VisualElement row, string propertyName, string label, bool value)
        {
            var toggle = new Toggle(label)
            {
                value = value
            };
            toggle.style.marginTop = 0f;
            toggle.style.marginBottom = 0f;
            toggle.style.marginLeft = 0f;
            toggle.style.marginRight = 12f;
            toggle.RegisterValueChangedCallback(evt =>
            {
                ApplyChange(so => so.FindProperty(propertyName).boolValue = evt.newValue);
            });
            row.Add(toggle);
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

        // ---------- layout helpers ----------

        private static VisualElement CreateCard()
        {
            var card = new VisualElement();
            card.AddToClassList("yky-card");
            card.style.marginTop = 4f;
            card.style.marginBottom = 4f;
            card.style.marginLeft = 0f;
            card.style.marginRight = 0f;
            card.style.paddingTop = 8f;
            card.style.paddingBottom = 8f;
            card.style.paddingLeft = 10f;
            card.style.paddingRight = 10f;
            card.style.flexDirection = FlexDirection.Column;
            return card;
        }

        private static Label CreateSectionTitle(string label, out VisualElement titleRow, out Label? rightLabel)
        {
            titleRow = new VisualElement();
            titleRow.style.flexDirection = FlexDirection.Row;
            titleRow.style.alignItems = Align.Center;
            titleRow.style.marginTop = 2f;
            titleRow.style.marginBottom = 4f;

            var title = new Label(label);
            title.AddToClassList("yky-section");
            title.style.marginTop = 0f;
            title.style.marginBottom = 0f;
            title.style.paddingBottom = 3f;
            title.style.borderBottomWidth = 0f;
            title.style.flexGrow = 1f;
            titleRow.Add(title);
            rightLabel = new Label();
            return title;
        }

        private static Label CreateHintLabel(string text = "")
        {
            var label = new Label(text);
            label.AddToClassList("yky-hint");
            label.style.marginTop = 0f;
            label.style.marginBottom = 2f;
            label.style.marginLeft = 2f;
            label.style.marginRight = 0f;
            label.style.whiteSpace = WhiteSpace.Normal;
            return label;
        }

        private static VisualElement CreateDivider()
        {
            var divider = new VisualElement();
            divider.style.height = 1f;
            divider.style.backgroundColor = new Color(128f / 255f, 128f / 255f, 128f / 255f, 0.22f);
            divider.style.marginTop = 6f;
            divider.style.marginBottom = 4f;
            return divider;
        }

        private static VisualElement CreateInputRow()
        {
            var row = new VisualElement();
            row.style.flexDirection = FlexDirection.Row;
            row.style.alignItems = Align.Center;
            row.style.marginTop = 4f;
            row.style.marginBottom = 2f;
            return row;
        }

        private static VisualElement CreateListRow()
        {
            var row = new VisualElement();
            row.style.flexDirection = FlexDirection.Row;
            row.style.alignItems = Align.Center;
            row.style.minHeight = 20f;
            row.style.marginTop = 1f;
            row.style.marginBottom = 1f;
            return row;
        }

        private static void StyleActionButton(Button button)
        {
            button.style.flexGrow = 1f;
            button.style.flexBasis = 0f;
            button.style.minWidth = 0f;
            button.style.marginTop = 2f;
            button.style.marginBottom = 2f;
            button.style.marginLeft = 2f;
            button.style.marginRight = 2f;
            button.style.fontSize = 11f;
        }

        private static void StyleRowButton(Button button)
        {
            button.AddToClassList("yky-button--small");
            button.style.minWidth = 56f;
            button.style.marginTop = 0f;
            button.style.marginBottom = 0f;
            button.style.marginLeft = 4f;
            button.style.marginRight = 0f;
            button.style.flexShrink = 0f;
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
