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
        // ---------- cards ----------

        private void BindBasicCard(VisualElement tree)
        {
            var nameField = tree.Q<TextField>("avatarName");
            if (nameField != null)
            {
                nameField.label = T("label.avatar_name", "Avatar Name");
                nameField.SetValueWithoutNotify(_settings!.avatarName ?? string.Empty);
                nameField.RegisterValueChangedCallback(evt =>
                {
                    var value = evt.newValue ?? string.Empty;
                    ApplyChange(so => so.FindProperty("avatarName").stringValue = value);
                    RefreshDerivedFields();
                });
            }

            _nameHint = tree.Q<Label>("nameHint");

            _visibilityLabels = new List<string>
            {
                T("label.visibility.private", "Private"),
                T("label.visibility.public", "Public")
            };
            var visibilityIndex = _settings!.visibility == AvatarUploadVisibility.Public ? 1 : 0;
            var visibilityPopup = new PopupField<string>(T("label.visibility", "Visibility"),
                _visibilityLabels, Mathf.Clamp(visibilityIndex, 0, _visibilityLabels.Count - 1));
            visibilityPopup.AddToClassList("yky-upload-settings__popup");
            visibilityPopup.RegisterValueChangedCallback(evt =>
            {
                var index = _visibilityLabels.IndexOf(evt.newValue);
                if (index < 0) return;
                ApplyChange(so => so.FindProperty("visibility").enumValueIndex = Mathf.Clamp(index, 0, 1));
            });
            tree.Q<VisualElement>("visibilityHost")?.Add(visibilityPopup);

            BindPlatformToggle(tree.Q<Toggle>("supportWindows"), "supportWindows", _settings!.supportWindows);
            BindPlatformToggle(tree.Q<Toggle>("supportAndroid"), "supportAndroid", _settings.supportAndroid);
            BindPlatformToggle(tree.Q<Toggle>("supportIOS"), "supportIOS", _settings.supportIOS);

            var primaryStyleLabel = T("label.style.not_specified", "Not Specified");
            _primaryStylePopup = new PopupField<string>(T("label.primary_style", "Primary Style"),
                new List<string> { primaryStyleLabel }, 0);
            _primaryStylePopup.AddToClassList("yky-upload-settings__popup");
            _primaryStylePopup.AddToClassList("yky-upload-settings__popup--first");
            _primaryStylePopup.RegisterValueChangedCallback(OnPrimaryStyleChanged);
            tree.Q<VisualElement>("primaryStyleHost")?.Add(_primaryStylePopup);

            _secondaryStylePopup = new PopupField<string>(T("label.secondary_style", "Secondary Style"),
                new List<string> { primaryStyleLabel }, 0);
            _secondaryStylePopup.AddToClassList("yky-upload-settings__popup");
            _secondaryStylePopup.RegisterValueChangedCallback(OnSecondaryStyleChanged);
            tree.Q<VisualElement>("secondaryStyleHost")?.Add(_secondaryStylePopup);

            _secondaryHint = tree.Q<Label>("secondaryHint");

            _refreshStylesButton = tree.Q<Button>("refreshStyles");
            if (_refreshStylesButton != null)
                _refreshStylesButton.clicked += () => AvatarUploadStyleCatalog.RequestRefresh();

            _stylesLoadingLabel = tree.Q<Label>("stylesLoading");
            if (_stylesLoadingLabel != null)
                _stylesLoadingLabel.text = T("label.style.loading", "Loading VRChat avatar styles...");
        }

        private void BindContentWarningsCard(VisualElement tree)
        {
            _contentWarningsFoldout = tree.Q<Foldout>("contentWarningsFoldout");
            var toggleContainer = tree.Q<VisualElement>("contentWarningToggles");

            var warnings = AvatarUploaderMetadata.ContentWarnings;
            _contentWarningToggles = new Toggle[warnings.Length];
            for (var i = 0; i < warnings.Length; i++)
            {
                var warning = warnings[i].Warning;
                var label = warnings[i].Label;
                var toggle = new Toggle
                {
                    text = label,
                    value = (_settings!.contentWarnings & warning) != 0
                };
                toggle.AddToClassList("yky-upload-settings__warning-toggle");
                toggle.RegisterValueChangedCallback(evt =>
                {
                    var selected = evt.newValue;
                    ApplyChange(so =>
                    {
                        var prop = so.FindProperty("contentWarnings");
                        var flags = (AvatarContentWarning)prop.intValue;
                        if (selected) flags |= warning;
                        else flags &= ~warning;
                        prop.intValue = (int)flags;
                    });
                    RefreshDerivedFields();
                });
                _contentWarningToggles[i] = toggle;
                toggleContainer?.Add(toggle);
            }
        }

        private void BindContentCard(VisualElement tree)
        {
            _vrchatTagsCountLabel = tree.Q<Label>("vrchatTagsCount");
            _vrchatTagRows = tree.Q<VisualElement>("vrchatTagRows");
            _vrchatTagInput = tree.Q<TextField>("vrchatTagInput");
            if (_vrchatTagInput != null)
            {
                _vrchatTagInput.SetValueWithoutNotify(_newVrchatTag);
                _vrchatTagInput.RegisterValueChangedCallback(evt =>
                {
                    _newVrchatTag = evt.newValue ?? string.Empty;
                    RefreshAddButtonStates();
                });
                _vrchatTagInput.RegisterCallback<KeyDownEvent>(evt =>
                {
                    if (evt.keyCode != KeyCode.Return && evt.keyCode != KeyCode.KeypadEnter) return;
                    evt.StopPropagation();
                    AddVrchatTagFromInput();
                });
            }
            _vrchatTagAddButton = tree.Q<Button>("vrchatTagAdd");
            if (_vrchatTagAddButton != null) _vrchatTagAddButton.clicked += AddVrchatTagFromInput;

            _projectAssignedRows = tree.Q<VisualElement>("projectAssignedRows");
            _projectAvailableRows = tree.Q<VisualElement>("projectAvailableRows");
            _projectTagInput = tree.Q<TextField>("projectTagInput");
            if (_projectTagInput != null)
            {
                _projectTagInput.SetValueWithoutNotify(_newProjectTag);
                _projectTagInput.RegisterValueChangedCallback(evt =>
                {
                    _newProjectTag = evt.newValue ?? string.Empty;
                    RefreshAddButtonStates();
                });
                _projectTagInput.RegisterCallback<KeyDownEvent>(evt =>
                {
                    if (evt.keyCode != KeyCode.Return && evt.keyCode != KeyCode.KeypadEnter) return;
                    evt.StopPropagation();
                    AddProjectTagFromInput();
                });
            }
            _projectTagAddButton = tree.Q<Button>("projectTagAdd");
            if (_projectTagAddButton != null) _projectTagAddButton.clicked += AddProjectTagFromInput;

            var descriptionField = tree.Q<TextField>("descriptionField");
            if (descriptionField != null)
            {
                descriptionField.SetValueWithoutNotify(_settings!.description ?? string.Empty);
                descriptionField.RegisterValueChangedCallback(evt =>
                {
                    var value = evt.newValue ?? string.Empty;
                    ApplyChange(so => so.FindProperty("description").stringValue = value);
                });
            }
        }

    }
}
#endif
