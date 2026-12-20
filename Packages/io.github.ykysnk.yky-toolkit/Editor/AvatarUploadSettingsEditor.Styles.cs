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
        // ---------- style fields ----------

        private void OnStylesChanged()
        {
            if (!_built) return;
            EditorApplication.delayCall += () =>
            {
                if (this == null || !_built || _root == null) return;
                RefreshStyleFields();
            };
        }

        private void RefreshStyleFields()
        {
            if (_settings == null) return;
            _updatingStylePopups = true;
            try
            {
                BuildStyleOptions(_settings.primaryStyleId, out _primaryStyleLabels, out _primaryStyleIds);
                if (_primaryStylePopup != null)
                {
                    _primaryStylePopup.choices = new List<string>(_primaryStyleLabels);
                    var primaryLabel = StyleLabelForId(_settings.primaryStyleId, _primaryStyleLabels, _primaryStyleIds);
                    _primaryStylePopup.SetValueWithoutNotify(primaryLabel);
                    _primaryStylePopup.SetEnabled(true);
                }

                BuildStyleOptions(_settings.secondaryStyleId, out _secondaryStyleLabels, out _secondaryStyleIds);
                if (_secondaryStylePopup != null)
                {
                    _secondaryStylePopup.choices = new List<string>(_secondaryStyleLabels);
                    var secondaryLabel = StyleLabelForId(_settings.secondaryStyleId, _secondaryStyleLabels, _secondaryStyleIds);
                    _secondaryStylePopup.SetValueWithoutNotify(secondaryLabel);
                    _secondaryStylePopup.SetEnabled(!string.IsNullOrEmpty(_settings.primaryStyleId));
                }
            }
            finally
            {
                _updatingStylePopups = false;
            }

            if (_refreshStylesButton != null) _refreshStylesButton.SetEnabled(!AvatarUploadStyleCatalog.Loading);
            if (_stylesLoadingLabel != null)
                _stylesLoadingLabel.style.display = AvatarUploadStyleCatalog.Loading
                    ? DisplayStyle.Flex
                    : DisplayStyle.None;
            if (_secondaryHint != null)
            {
                _secondaryHint.text = T("label.style.secondary_hint",
                    "Select a Primary Style first to choose a Secondary Style.");
                _secondaryHint.style.display = string.IsNullOrEmpty(_settings.primaryStyleId)
                    ? DisplayStyle.Flex
                    : DisplayStyle.None;
            }
        }

        private void OnPrimaryStyleChanged(ChangeEvent<string> evt)
        {
            if (_updatingStylePopups || _settings == null) return;
            var index = _primaryStyleLabels.IndexOf(evt.newValue);
            if (index < 0 || index >= _primaryStyleIds.Count) return;
            var newId = _primaryStyleIds[index];

            ApplyChange(so =>
            {
                so.FindProperty("primaryStyleId").stringValue = newId;
                if (string.IsNullOrEmpty(newId))
                    so.FindProperty("secondaryStyleId").stringValue = string.Empty;
            });
            // Reload from the serialized object so the cleared secondary style is reflected immediately.
            serializedObject.Update();
            RefreshStyleFields();
        }

        private void OnSecondaryStyleChanged(ChangeEvent<string> evt)
        {
            if (_updatingStylePopups || _settings == null) return;
            var index = _secondaryStyleLabels.IndexOf(evt.newValue);
            if (index < 0 || index >= _secondaryStyleIds.Count) return;
            if (string.IsNullOrEmpty(_settings.primaryStyleId))
            {
                RefreshStyleFields();
                return;
            }
            var newId = _secondaryStyleIds[index];
            ApplyChange(so => so.FindProperty("secondaryStyleId").stringValue = newId);
        }

        private static void BuildStyleOptions(string? currentId, out List<string> labels, out List<string> ids)
        {
            labels = new List<string> { T("label.style.not_specified", "Not Specified") };
            ids = new List<string> { string.Empty };
            var normalizedId = currentId ?? string.Empty;

            foreach (var style in AvatarUploadStyleCatalog.Styles)
            {
                var styleId = style.ID ?? string.Empty;
                if (styleId.Length == 0) continue;
                if (ids.Contains(styleId)) continue;
                ids.Add(styleId);
                labels.Add(string.IsNullOrWhiteSpace(style.StyleName) ? styleId : style.StyleName);
            }

            if (normalizedId.Length > 0 && !ids.Contains(normalizedId))
            {
                ids.Add(normalizedId);
                labels.Add(Tf("label.style.unknown", "(Unknown) {0}", normalizedId));
            }
        }

        private static string StyleLabelForId(string? currentId, List<string> labels, List<string> ids)
        {
            var normalizedId = currentId ?? string.Empty;
            var index = ids.IndexOf(normalizedId);
            if (index < 0) index = 0;
            return index < labels.Count ? labels[index] : labels[0];
        }

    }
}
#endif
