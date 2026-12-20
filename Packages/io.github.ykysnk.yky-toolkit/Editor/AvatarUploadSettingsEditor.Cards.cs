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
        // ---------- cards ----------

        private VisualElement CreateBasicCard()
        {
            var card = CreateCard();

            var nameField = new TextField(T("label.avatar_name", "Avatar Name"))
            {
                value = _settings!.avatarName ?? string.Empty
            };
            nameField.style.marginTop = 2f;
            nameField.style.marginBottom = 2f;
            nameField.RegisterValueChangedCallback(evt =>
            {
                var value = evt.newValue ?? string.Empty;
                ApplyChange(so => so.FindProperty("avatarName").stringValue = value);
                RefreshDerivedFields();
            });
            card.Add(nameField);

            _nameHint = CreateHintLabel();
            _nameHint.style.marginLeft = 2f;
            _nameHint.style.marginBottom = 4f;
            card.Add(_nameHint);

            _visibilityLabels = new List<string>
            {
                T("label.visibility.private", "Private"),
                T("label.visibility.public", "Public")
            };
            var visibilityIndex = _settings.visibility == AvatarUploadVisibility.Public ? 1 : 0;
            var visibilityPopup = new PopupField<string>(T("label.visibility", "Visibility"),
                _visibilityLabels, Mathf.Clamp(visibilityIndex, 0, _visibilityLabels.Count - 1));
            visibilityPopup.style.marginTop = 2f;
            visibilityPopup.style.marginBottom = 2f;
            visibilityPopup.RegisterValueChangedCallback(evt =>
            {
                var index = _visibilityLabels.IndexOf(evt.newValue);
                if (index < 0) return;
                ApplyChange(so => so.FindProperty("visibility").enumValueIndex = Mathf.Clamp(index, 0, 1));
            });
            card.Add(visibilityPopup);

            var platformTitle = CreateSectionTitle(T("label.upload_platforms", "Upload Platforms"), out _, out _);
            platformTitle.style.marginTop = 8f;
            card.Add(platformTitle);

            var platformRow = new VisualElement();
            platformRow.style.flexDirection = FlexDirection.Row;
            platformRow.style.flexWrap = Wrap.Wrap;
            platformRow.style.alignItems = Align.Center;
            platformRow.style.marginTop = 0f;
            platformRow.style.marginBottom = 2f;
            AddPlatformToggle(platformRow, "supportWindows", T("label.support_windows", "Windows"),
                _settings.supportWindows);
            AddPlatformToggle(platformRow, "supportAndroid", T("label.support_android", "Android"),
                _settings.supportAndroid);
            AddPlatformToggle(platformRow, "supportIOS", T("label.support_ios", "iOS"), _settings.supportIOS);
            card.Add(platformRow);
            card.Add(CreateHintLabel(T("label.upload_platforms.help",
                "Avatars are skipped when uploading to a platform that is not enabled here.")));

            _primaryStylePopup = new PopupField<string>(T("label.primary_style", "Primary Style"),
                new List<string> { T("label.style.not_specified", "Not Specified") }, 0);
            _primaryStylePopup.style.marginTop = 6f;
            _primaryStylePopup.style.marginBottom = 2f;
            _primaryStylePopup.RegisterValueChangedCallback(OnPrimaryStyleChanged);
            card.Add(_primaryStylePopup);

            _secondaryStylePopup = new PopupField<string>(T("label.secondary_style", "Secondary Style"),
                new List<string> { T("label.style.not_specified", "Not Specified") }, 0);
            _secondaryStylePopup.style.marginTop = 2f;
            _secondaryStylePopup.style.marginBottom = 2f;
            _secondaryStylePopup.RegisterValueChangedCallback(OnSecondaryStyleChanged);
            card.Add(_secondaryStylePopup);

            _secondaryHint = CreateHintLabel();
            _secondaryHint.style.marginLeft = 2f;
            card.Add(_secondaryHint);

            var styleActions = new VisualElement();
            styleActions.style.flexDirection = FlexDirection.Row;
            styleActions.style.alignItems = Align.Center;
            styleActions.style.marginTop = 4f;
            _refreshStylesButton = new Button(() => AvatarUploadStyleCatalog.RequestRefresh())
            {
                text = T("label.style.refresh", "Refresh Styles")
            };
            _refreshStylesButton.style.marginLeft = 0f;
            _refreshStylesButton.style.marginRight = 6f;
            styleActions.Add(_refreshStylesButton);

            _stylesLoadingLabel = CreateHintLabel();
            _stylesLoadingLabel.text = T("label.style.loading", "Loading VRChat avatar styles...");
            _stylesLoadingLabel.style.marginLeft = 0f;
            _stylesLoadingLabel.style.marginRight = 0f;
            _stylesLoadingLabel.style.flexShrink = 1f;
            styleActions.Add(_stylesLoadingLabel);
            card.Add(styleActions);

            return card;
        }

        private VisualElement CreateContentWarningsCard()
        {
            var card = new VisualElement();
            card.AddToClassList("yky-foldout-card");

            _contentWarningsFoldout = new Foldout
            {
                text = T("label.content_warnings", "Content Warnings"),
                value = false
            };
            _contentWarningsFoldout.style.marginTop = 0f;
            _contentWarningsFoldout.style.marginBottom = 0f;
            _contentWarningsFoldout.style.marginLeft = 0f;
            _contentWarningsFoldout.style.marginRight = 0f;

            var warningsHelp = CreateHintLabel(T("label.content_warnings.help",
                "Content warning tags are uploaded to VRChat with the avatar metadata."));
            warningsHelp.style.marginLeft = 0f;
            _contentWarningsFoldout.contentContainer.Add(warningsHelp);

            var toggleContainer = new VisualElement();
            toggleContainer.style.marginTop = 2f;
            toggleContainer.style.marginLeft = 2f;
            var warnings = AvatarUploaderMetadata.ContentWarnings;
            _contentWarningToggles = new Toggle[warnings.Length];
            for (var i = 0; i < warnings.Length; i++)
            {
                var warning = warnings[i].Warning;
                var label = warnings[i].Label;
                var toggle = new Toggle(label)
                {
                    value = (_settings!.contentWarnings & warning) != 0
                };
                toggle.style.marginTop = 0f;
                toggle.style.marginBottom = 1f;
                toggle.style.marginLeft = 0f;
                toggle.style.marginRight = 0f;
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
                toggleContainer.Add(toggle);
            }
            _contentWarningsFoldout.contentContainer.Add(toggleContainer);
            card.Add(_contentWarningsFoldout);
            return card;
        }

        private VisualElement CreateContentCard()
        {
            var card = CreateCard();

            card.Add(CreateSectionTitle(T("label.vrchat_tags", "VRChat Tags"), out var tagsTitleRow,
                out _vrchatTagsCountLabel));
            _vrchatTagsCountLabel!.style.fontSize = 10f;
            _vrchatTagsCountLabel.style.color = MutedColor;
            _vrchatTagsCountLabel.style.marginLeft = 6f;
            tagsTitleRow.Add(_vrchatTagsCountLabel);
            card.Add(CreateHintLabel(T("label.vrchat_tags.help",
                "Author tags are uploaded to VRChat as author_tag_<name>. Spaces become underscores.")));

            _vrchatTagRows = new VisualElement();
            _vrchatTagRows.style.marginTop = 2f;
            card.Add(_vrchatTagRows);

            var vrchatInputRow = CreateInputRow();
            _vrchatTagInput = new TextField
            {
                value = _newVrchatTag
            };
            _vrchatTagInput.AddToClassList("yky-input");
            _vrchatTagInput.style.flexGrow = 1f;
            _vrchatTagInput.style.flexShrink = 1f;
            _vrchatTagInput.style.marginTop = 0f;
            _vrchatTagInput.style.marginBottom = 0f;
            _vrchatTagInput.style.marginLeft = 0f;
            _vrchatTagInput.style.marginRight = 6f;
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
            vrchatInputRow.Add(_vrchatTagInput);

            _vrchatTagAddButton = new Button(AddVrchatTagFromInput)
            {
                text = T("label.add", "Add")
            };
            _vrchatTagAddButton.style.minWidth = 58f;
            _vrchatTagAddButton.style.marginLeft = 0f;
            _vrchatTagAddButton.style.marginRight = 0f;
            vrchatInputRow.Add(_vrchatTagAddButton);
            card.Add(vrchatInputRow);

            card.Add(CreateDivider());

            card.Add(CreateSectionTitle(T("label.project_tags", "Project Tags"), out _, out _));
            card.Add(CreateHintLabel(T("label.project_tags.help",
                "Project tags are local categories saved in this project. They filter the batch uploader and are not uploaded to VRChat.")));

            var assignedHeader = new Label(T("label.project_tags.assigned", "Tags on this avatar"));
            assignedHeader.style.fontSize = 10f;
            assignedHeader.style.color = MutedColor;
            assignedHeader.style.marginTop = 4f;
            assignedHeader.style.marginBottom = 2f;
            card.Add(assignedHeader);

            _projectAssignedRows = new VisualElement();
            card.Add(_projectAssignedRows);

            var availableHeader = new Label(T("label.project_tags.available", "Project tags"));
            availableHeader.style.fontSize = 10f;
            availableHeader.style.color = MutedColor;
            availableHeader.style.marginTop = 6f;
            availableHeader.style.marginBottom = 2f;
            card.Add(availableHeader);

            _projectAvailableRows = new VisualElement();
            card.Add(_projectAvailableRows);

            var projectInputRow = CreateInputRow();
            _projectTagInput = new TextField
            {
                value = _newProjectTag
            };
            _projectTagInput.style.flexGrow = 1f;
            _projectTagInput.style.flexShrink = 1f;
            _projectTagInput.style.marginTop = 0f;
            _projectTagInput.style.marginBottom = 0f;
            _projectTagInput.style.marginLeft = 0f;
            _projectTagInput.style.marginRight = 6f;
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
            projectInputRow.Add(_projectTagInput);

            _projectTagAddButton = new Button(AddProjectTagFromInput)
            {
                text = T("label.project_tags.add", "Add Project Tag")
            };
            _projectTagAddButton.style.marginLeft = 0f;
            _projectTagAddButton.style.marginRight = 0f;
            projectInputRow.Add(_projectTagAddButton);
            card.Add(projectInputRow);

            card.Add(CreateDivider());

            card.Add(CreateSectionTitle(T("label.description", "Description"), out _, out _));
            var descriptionField = new TextField
            {
                value = _settings!.description ?? string.Empty,
                multiline = true
            };
            descriptionField.style.minHeight = 72f;
            descriptionField.style.marginTop = 2f;
            descriptionField.style.marginBottom = 2f;
            descriptionField.style.marginLeft = 0f;
            descriptionField.style.marginRight = 0f;
            descriptionField.RegisterValueChangedCallback(evt =>
            {
                var value = evt.newValue ?? string.Empty;
                ApplyChange(so => so.FindProperty("description").stringValue = value);
            });
            card.Add(descriptionField);

            return card;
        }

    }
}
#endif
