#if YKYTOOLKIT_VRC_AVATARS
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using io.github.ykysnk.Localization.Editor;
using io.github.ykysnk.utils;
using UnityEditor;
using UnityEditor.UIElements;
using UnityEngine;
using UnityEngine.UIElements;

namespace io.github.ykysnk.ykyToolkit.Editor
{
    internal sealed partial class AvatarBatchUploaderWindow : EditorWindow
    {
        // ---------- upload column ----------

        private VisualElement CreateUploadColumn()
        {
            var right = new VisualElement();
            right.style.width = 300f;
            right.style.flexShrink = 0f;
            right.style.flexDirection = FlexDirection.Column;
            right.style.minHeight = 0f;

            var card = new VisualElement();
            card.AddToClassList("yky-card");
            card.style.flexDirection = FlexDirection.Column;
            card.style.flexShrink = 0f;
            card.style.marginTop = 0f;
            card.style.marginBottom = 0f;

            card.Add(CreateCardTitle("label.avatar_uploader.targets.title", "Upload Targets", true));

            var supportedPlatforms = new List<AvatarUploadPlatform>();
            foreach (var platform in AllPlatforms)
                if (AvatarBatchUploadService.PlatformSupported(platform))
                    supportedPlatforms.Add(platform);

            var activeRaw = AvatarBatchUploadService.ActiveBuildTargetPlatformName ?? string.Empty;
            var activePlatform = ParseActivePlatform(activeRaw);
            var initial = new HashSet<AvatarUploadPlatform>();
            if (supportedPlatforms.Contains(AvatarUploadPlatform.Windows)) initial.Add(AvatarUploadPlatform.Windows);
            if (activePlatform.HasValue && supportedPlatforms.Contains(activePlatform.Value))
                initial.Add(activePlatform.Value);
            if (initial.Count == 0 && supportedPlatforms.Count > 0) initial.Add(supportedPlatforms[0]);

            var platformRow = new VisualElement();
            platformRow.style.flexDirection = FlexDirection.Row;
            platformRow.style.alignItems = Align.Center;
            platformRow.style.justifyContent = Justify.SpaceBetween;
            foreach (var platform in AllPlatforms)
            {
                var supported = supportedPlatforms.Contains(platform);
                var row = new PlatformToggle(platform, CreatePlatformButton(platform, supported))
                {
                    Selected = supported && initial.Contains(platform),
                    Supported = supported
                };
                ApplyPlatformButtonStyle(row);
                BindPlatformButton(row);
                _platformRows.Add(row);
                platformRow.Add(row.Button);
            }
            if (_platformRows.Count > 0)
                _platformRows[_platformRows.Count - 1].Button.style.marginRight = 0f;
            card.Add(platformRow);

            _platformSummaryLabel = new Label();
            _platformSummaryLabel.style.fontSize = 10f;
            _platformSummaryLabel.style.color = MutedColor;
            _platformSummaryLabel.style.whiteSpace = WhiteSpace.Normal;
            _platformSummaryLabel.style.marginTop = 2f;
            _platformSummaryLabel.style.marginBottom = 2f;
            _platformSummaryLabel.style.marginLeft = 0f;
            _platformSummaryLabel.style.marginRight = 0f;
            card.Add(_platformSummaryLabel);
            UpdatePlatformSummary();

            _platformHintLabel = new Label(AvatarUploaderText.L("label.avatar_uploader.targets.hint",
                "Disabled platforms have no Unity build support module installed."));
            _platformHintLabel.AddToClassList("yky-hint");
            _platformHintLabel.style.marginTop = 2f;
            _platformHintLabel.style.marginBottom = 2f;
            _platformHintLabel.style.whiteSpace = WhiteSpace.Normal;
            _platformHintLabel.style.display = supportedPlatforms.Count < AllPlatforms.Length
                ? DisplayStyle.Flex
                : DisplayStyle.None;
            card.Add(_platformHintLabel);

            card.Add(CreateCardTitle("label.avatar_uploader.options.title", "Options", false));

            _continueOnErrorToggle = new Toggle(AvatarUploaderText.L("label.avatar_uploader.options.continue_on_error",
                "Continue on error"))
            {
                value = true
            };
            _continueOnErrorToggle.tooltip = AvatarUploaderText.L(
                "label.avatar_uploader.options.continue_on_error_tooltip",
                "Keep uploading the remaining avatars when one avatar fails");
            _continueOnErrorToggle.style.marginTop = 0f;
            _continueOnErrorToggle.style.marginBottom = 0f;
            card.Add(_continueOnErrorToggle);

            _rollbackToggle = new Toggle(AvatarUploaderText.L("label.avatar_uploader.options.rollback_platform",
                "Rollback build platform"))
            {
                value = true
            };
            _rollbackToggle.tooltip = AvatarUploaderText.L("label.avatar_uploader.options.rollback_platform_tooltip",
                "Restore the active build target platform after the batch finishes");
            _rollbackToggle.style.marginTop = 0f;
            _rollbackToggle.style.marginBottom = 0f;
            card.Add(_rollbackToggle);

            var fieldsRow = new VisualElement();
            fieldsRow.style.flexDirection = FlexDirection.Row;
            fieldsRow.style.alignItems = Align.Center;
            fieldsRow.style.marginTop = 4f;

            var retryLabel = CreateFieldCaption("label.avatar_uploader.options.retry", "Retry count");
            retryLabel.tooltip = AvatarUploaderText.L("label.avatar_uploader.options.retry_tooltip",
                "Number of retries for a failed avatar upload (0-10)");
            fieldsRow.Add(retryLabel);

            _retryField = new IntegerField { value = 2 };
            _retryField.tooltip = retryLabel.tooltip;
            _retryField.style.width = 48f;
            _retryField.style.marginTop = 0f;
            _retryField.style.marginBottom = 0f;
            _retryField.style.marginLeft = 0f;
            _retryField.style.marginRight = 8f;
            _retryField.style.flexShrink = 0f;
            fieldsRow.Add(_retryField);

            var delayLabel = CreateFieldCaption("label.avatar_uploader.options.delay", "Delay (s)");
            delayLabel.tooltip = AvatarUploaderText.L("label.avatar_uploader.options.delay_tooltip",
                "Delay in seconds between uploads and retries");
            fieldsRow.Add(delayLabel);

            _delayField = new FloatField { value = 1f };
            _delayField.tooltip = delayLabel.tooltip;
            _delayField.style.width = 52f;
            _delayField.style.marginTop = 0f;
            _delayField.style.marginBottom = 0f;
            _delayField.style.marginLeft = 0f;
            _delayField.style.marginRight = 0f;
            _delayField.style.flexShrink = 0f;
            fieldsRow.Add(_delayField);
            card.Add(fieldsRow);

            _deferRetriesToggle = new Toggle(AvatarUploaderText.L(
                "label.avatar_uploader.options.defer_retries", "Defer failed avatars to retry pass"))
            {
                value = true
            };
            _deferRetriesToggle.tooltip = AvatarUploaderText.L(
                "label.avatar_uploader.options.defer_retries_tooltip",
                "Finish uploading every avatar once, then retry failed avatars in a second pass");
            _deferRetriesToggle.style.marginTop = 2f;
            _deferRetriesToggle.style.marginBottom = 0f;
            card.Add(_deferRetriesToggle);

            _autoCaptureToggle = new Toggle(AvatarUploaderText.L(
                "label.avatar_uploader.options.auto_capture_thumbnail", "Auto capture thumbnail on upload"))
            {
                value = true
            };
            _autoCaptureToggle.tooltip = AvatarUploaderText.L(
                "label.avatar_uploader.options.auto_capture_thumbnail_tooltip",
                "Automatically capture a fresh thumbnail from the assigned capture camera before uploading");
            _autoCaptureToggle.style.marginTop = 0f;
            _autoCaptureToggle.style.marginBottom = 0f;
            card.Add(_autoCaptureToggle);

            _startButton = new Button(StartUpload)
            {
                text = AvatarUploaderText.Lf("label.avatar_uploader.action.start", "Upload {0} Avatars", 0)
            };
            _startButton.AddToClassList("yky-button--primary");
            _startButton.style.height = 26f;
            _startButton.style.marginTop = 8f;
            _startButton.style.marginBottom = 6f;
            _startButton.style.marginLeft = 0f;
            _startButton.style.marginRight = 0f;
            _startButton.style.flexShrink = 0f;
            card.Add(_startButton);

            var track = new VisualElement();
            track.style.height = 8f;
            track.style.flexShrink = 0f;
            track.style.marginBottom = 6f;
            track.style.backgroundColor = new Color(1f, 1f, 1f, 0.14f);
            track.style.overflow = Overflow.Hidden;
            SetCornerRadius(track, 4f);

            _progressFill = new VisualElement();
            _progressFill.style.height = Length.Percent(100f);
            _progressFill.style.width = Length.Percent(0f);
            _progressFill.style.backgroundColor = YkyTheme.Accent;
            SetCornerRadius(_progressFill, 4f);
            track.Add(_progressFill);
            card.Add(track);

            _progressMessageLabel = new Label();
            _progressMessageLabel.style.fontSize = 11f;
            _progressMessageLabel.style.whiteSpace = WhiteSpace.Normal;
            _progressMessageLabel.style.marginTop = 0f;
            _progressMessageLabel.style.marginBottom = 2f;
            _progressMessageLabel.style.marginLeft = 0f;
            _progressMessageLabel.style.marginRight = 0f;
            card.Add(_progressMessageLabel);

            _progressDetailLabel = new Label();
            _progressDetailLabel.AddToClassList("yky-hint");
            _progressDetailLabel.style.marginTop = 0f;
            _progressDetailLabel.style.marginBottom = 2f;
            _progressDetailLabel.style.display = DisplayStyle.None;
            card.Add(_progressDetailLabel);

            var progressFooter = new VisualElement();
            progressFooter.style.flexDirection = FlexDirection.Row;
            progressFooter.style.alignItems = Align.Center;

            _progressCountLabel = new Label();
            _progressCountLabel.style.fontSize = 10f;
            _progressCountLabel.style.color = MutedColor;
            _progressCountLabel.style.marginTop = 0f;
            _progressCountLabel.style.marginBottom = 0f;
            _progressCountLabel.style.marginLeft = 0f;
            _progressCountLabel.style.marginRight = 0f;
            progressFooter.Add(_progressCountLabel);

            card.Add(progressFooter);

            _abortButtonsRow = new VisualElement();
            _abortButtonsRow.style.flexDirection = FlexDirection.Row;
            _abortButtonsRow.style.alignItems = Align.Center;
            _abortButtonsRow.style.marginTop = 2f;
            _abortButtonsRow.style.display = DisplayStyle.None;

            _abortAfterCurrentButton = new Button(RequestAbortAfterCurrent)
            {
                text = AvatarUploaderText.L("label.avatar_uploader.action.abort_after_current",
                    "Abort After Current")
            };
            _abortAfterCurrentButton.AddToClassList("yky-button--small");
            _abortAfterCurrentButton.tooltip = AvatarUploaderText.L(
                "label.avatar_uploader.action.abort_after_current_tooltip",
                "Finish uploading the current avatar, then stop the batch upload");
            _abortAfterCurrentButton.style.flexGrow = 1f;
            _abortAfterCurrentButton.style.flexBasis = 0f;
            _abortAfterCurrentButton.style.flexShrink = 1f;
            _abortAfterCurrentButton.style.minWidth = 0f;
            _abortAfterCurrentButton.style.marginTop = 0f;
            _abortAfterCurrentButton.style.marginBottom = 0f;
            _abortAfterCurrentButton.style.marginLeft = 0f;
            _abortAfterCurrentButton.style.marginRight = 3f;
            _abortAfterCurrentButton.style.display = DisplayStyle.None;
            _abortButtonsRow.Add(_abortAfterCurrentButton);

            _abortImmediateButton = new Button(RequestAbortImmediate)
            {
                text = AvatarUploaderText.L("label.avatar_uploader.action.abort_immediate", "Abort Immediately")
            };
            _abortImmediateButton.AddToClassList("yky-button--small");
            _abortImmediateButton.tooltip = AvatarUploaderText.L(
                "label.avatar_uploader.action.abort_immediate_tooltip",
                "Stop the batch upload at the next safe point without interrupting blocking SDK work");
            _abortImmediateButton.style.flexGrow = 1f;
            _abortImmediateButton.style.flexBasis = 0f;
            _abortImmediateButton.style.flexShrink = 1f;
            _abortImmediateButton.style.minWidth = 0f;
            _abortImmediateButton.style.marginTop = 0f;
            _abortImmediateButton.style.marginBottom = 0f;
            _abortImmediateButton.style.marginLeft = 3f;
            _abortImmediateButton.style.marginRight = 0f;
            _abortImmediateButton.style.display = DisplayStyle.None;
            _abortButtonsRow.Add(_abortImmediateButton);
            card.Add(_abortButtonsRow);

            right.Add(card);
            return right;
        }

        private static Label CreateCardTitle(string key, string fallback, bool first)
        {
            var label = new Label(AvatarUploaderText.L(key, fallback));
            label.AddToClassList("yky-section");
            label.style.marginTop = first ? 0f : 8f;
            label.style.marginBottom = 4f;
            return label;
        }

        private static Label CreateFieldCaption(string key, string fallback)
        {
            var label = new Label(AvatarUploaderText.L(key, fallback));
            label.style.fontSize = 10f;
            label.style.color = MutedColor;
            label.style.marginTop = 0f;
            label.style.marginBottom = 0f;
            label.style.marginLeft = 0f;
            label.style.marginRight = 4f;
            return label;
        }

        private Button CreatePlatformButton(AvatarUploadPlatform platform, bool supported)
        {
            var displayName = PlatformDisplayName(platform);
            var button = new Button();
            button.style.height = 26f;
            button.style.marginTop = 0f;
            button.style.marginBottom = 0f;
            button.style.marginLeft = 0f;
            button.style.marginRight = 6f;
            button.style.flexGrow = 1f;
            button.style.flexBasis = 0f;
            button.style.minWidth = 0f;
            button.style.paddingLeft = 4f;
            button.style.paddingRight = 4f;
            button.style.unityTextAlign = TextAnchor.MiddleCenter;
            button.tooltip = supported
                ? AvatarUploaderText.L("label.avatar_uploader.targets.toggle_tooltip",
                    "Click to include or exclude this platform from the upload")
                : AvatarUploaderText.Lf("label.avatar_uploader.targets.unsupported_tooltip",
                    "Build support for {0} is not installed.", displayName);
            return button;
        }

        private void BindPlatformButton(PlatformToggle row)
        {
            var button = row.Button;
            button.clicked += () => OnPlatformToggleClicked(row);
            button.RegisterCallback<MouseEnterEvent>(_ =>
            {
                if (!button.enabledSelf) return;
                SetPlatformButtonBorder(button, YkyTheme.Accent);
            });
            button.RegisterCallback<MouseLeaveEvent>(_ => ApplyPlatformButtonStyle(row));
        }

        private void OnPlatformToggleClicked(PlatformToggle row)
        {
            if (IsBatchBusy() || !row.Supported) return;
            row.Selected = !row.Selected;
            ApplyPlatformButtonStyle(row);
            UpdatePlatformSummary();
            UpdateActionState();
        }

        private static void ApplyPlatformButtonStyle(PlatformToggle row)
        {
            var button = row.Button;
            var displayName = PlatformDisplayName(row.Platform);
            if (row.Selected && row.Supported)
            {
                button.text = "✓ " + displayName;
                button.style.backgroundColor = YkyTheme.Accent;
                button.style.color = Color.white;
                button.style.unityFontStyleAndWeight = FontStyle.Bold;
                SetPlatformButtonBorder(button, YkyTheme.Accent);
            }
            else
            {
                button.text = displayName;
                button.style.backgroundColor = new Color(1f, 1f, 1f, 0.08f);
                button.style.color = row.Supported ? Color.white : MutedColor;
                button.style.unityFontStyleAndWeight = FontStyle.Normal;
                SetPlatformButtonBorder(button, new Color(1f, 1f, 1f, 0.18f));
            }

            button.style.opacity = row.Supported ? 1f : 0.55f;
        }

        private static void SetPlatformButtonBorder(Button button, Color color)
        {
            button.style.borderTopWidth = 1f;
            button.style.borderBottomWidth = 1f;
            button.style.borderLeftWidth = 1f;
            button.style.borderRightWidth = 1f;
            button.style.borderTopColor = color;
            button.style.borderBottomColor = color;
            button.style.borderLeftColor = color;
            button.style.borderRightColor = color;
        }

        private void UpdatePlatformSummary()
        {
            if (_platformSummaryLabel == null) return;
            var selectedNames = new List<string>();
            foreach (var row in _platformRows)
            {
                if (!row.Selected || !row.Supported) continue;
                selectedNames.Add(PlatformDisplayName(row.Platform));
            }

            _platformSummaryLabel.text = selectedNames.Count > 0
                ? AvatarUploaderText.Lf("label.avatar_uploader.targets.selected", "Selected: {0}",
                    string.Join(", ", selectedNames))
                : AvatarUploaderText.L("label.avatar_uploader.targets.selected_none", "Selected: (none)");
        }

        private static string PlatformDisplayName(AvatarUploadPlatform platform) => platform switch
        {
            AvatarUploadPlatform.Windows => AvatarUploaderText.L("label.avatar_uploader.targets.windows", "Windows"),
            AvatarUploadPlatform.Android => AvatarUploaderText.L("label.avatar_uploader.targets.android", "Android"),
            AvatarUploadPlatform.iOS => AvatarUploaderText.L("label.avatar_uploader.targets.ios", "iOS"),
            _ => platform.ToString()
        };

        private static AvatarUploadPlatform? ParseActivePlatform(string? name)
        {
            var text = (name ?? string.Empty).Trim();
            if (text.Length == 0) return null;
            if (text.IndexOf("windows", StringComparison.OrdinalIgnoreCase) >= 0) return AvatarUploadPlatform.Windows;
            if (text.IndexOf("android", StringComparison.OrdinalIgnoreCase) >= 0) return AvatarUploadPlatform.Android;
            if (text.IndexOf("ios", StringComparison.OrdinalIgnoreCase) >= 0) return AvatarUploadPlatform.iOS;
            return null;
        }

        private List<AvatarUploadPlatform> GetSelectedPlatforms()
        {
            var selected = new List<AvatarUploadPlatform>();
            foreach (var row in _platformRows)
            {
                if (!row.Selected) continue;
                if (!AvatarBatchUploadService.PlatformSupported(row.Platform)) continue;
                selected.Add(row.Platform);
            }
            return selected;
        }

        private static bool IsBatchBusy()
        {
            var status = AvatarBatchUploadService.Status;
            return AvatarBatchUploadService.IsUploading ||
                   status == AvatarBatchUploadStatus.Running ||
                   status == AvatarBatchUploadStatus.Cancelling;
        }

        private void StartUpload()
        {
            if (IsBatchBusy()) return;

            var entryIds = new List<string>();
            foreach (var entry in _filteredEntries)
                if (!string.IsNullOrEmpty(entry.id) && !entryIds.Contains(entry.id))
                    entryIds.Add(entry.id);

            var platforms = GetSelectedPlatforms();
            if (entryIds.Count == 0 || platforms.Count == 0) return;

            var retryCount = _retryField != null ? Mathf.Clamp(_retryField.value, 0, 10) : 2;
            var delayValue = _delayField != null ? _delayField.value : 1f;
            if (float.IsNaN(delayValue) || float.IsInfinity(delayValue)) delayValue = 1f;
            var delaySeconds = Mathf.Clamp(delayValue, 0f, 60f);

            var options = new AvatarBatchUploadOptions
            {
                entryIds = entryIds,
                platforms = platforms,
                continueUploadOnError = _continueOnErrorToggle == null || _continueOnErrorToggle.value,
                rollbackPlatform = _rollbackToggle == null || _rollbackToggle.value,
                retryCount = retryCount,
                delayMilliseconds = Mathf.RoundToInt(delaySeconds * 1000f),
                deferFailedRetries = _deferRetriesToggle == null || _deferRetriesToggle.value,
                autoCaptureThumbnail = _autoCaptureToggle == null || _autoCaptureToggle.value
            };

            try
            {
                AvatarBatchUploadService.Start(options);
                SetActionStatus(string.Empty);
            }
            catch (Exception e)
            {
                Utils.LogError(nameof(AvatarBatchUploaderWindow),
                    $"Failed to start batch upload: {e.Message}\n{e.StackTrace}");
                SetActionStatus(AvatarUploaderText.Lf("label.avatar_uploader.status.start_failed",
                    "Could not start upload: {0}", e.Message));
            }

            _serviceDirty = true;
            SyncServiceState();
        }

        private void RequestAbortAfterCurrent()
        {
            if (!IsBatchBusy()) return;
            try
            {
                AvatarBatchUploadService.RequestAbortAfterCurrent();
            }
            catch (Exception e)
            {
                Utils.LogError(nameof(AvatarBatchUploaderWindow),
                    $"Failed to request abort after current avatar: {e.Message}\n{e.StackTrace}");
                SetActionStatus(AvatarUploaderText.Lf("label.avatar_uploader.status.abort_failed",
                    "Could not request abort: {0}", e.Message));
            }

            _serviceDirty = true;
            SyncServiceState();
        }

        private void RequestAbortImmediate()
        {
            if (!IsBatchBusy()) return;
            try
            {
                AvatarBatchUploadService.RequestAbortImmediate();
            }
            catch (Exception e)
            {
                Utils.LogError(nameof(AvatarBatchUploaderWindow),
                    $"Failed to request immediate abort: {e.Message}\n{e.StackTrace}");
                SetActionStatus(AvatarUploaderText.Lf("label.avatar_uploader.status.abort_failed",
                    "Could not request abort: {0}", e.Message));
            }

            _serviceDirty = true;
            SyncServiceState();
        }

    }
}
#endif
