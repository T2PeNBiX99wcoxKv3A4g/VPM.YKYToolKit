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

        private void WireUploadColumn(VisualElement tree)
        {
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

            var platformRow = tree.Q<VisualElement>("platformRow");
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
                platformRow?.Add(row.Button);
            }
            if (_platformRows.Count > 0)
                _platformRows[_platformRows.Count - 1].Button.AddToClassList("abu-platform-button--last");

            _platformSummaryLabel = tree.Q<Label>("platformSummary");
            UpdatePlatformSummary();

            _platformHintLabel = tree.Q<Label>("platformHint");
            if (_platformHintLabel != null)
                _platformHintLabel.style.display = supportedPlatforms.Count < AllPlatforms.Length
                    ? DisplayStyle.Flex
                    : DisplayStyle.None;

            _continueOnErrorToggle = tree.Q<Toggle>("continueOnErrorToggle");
            if (_continueOnErrorToggle != null) _continueOnErrorToggle.value = true;

            _rollbackToggle = tree.Q<Toggle>("rollbackToggle");
            if (_rollbackToggle != null) _rollbackToggle.value = true;

            _retryField = tree.Q<IntegerField>("retryField");
            var retryTooltip = AvatarUploaderText.L("label.avatar_uploader.options.retry_tooltip",
                "Number of retries for a failed avatar upload (0-10)");
            if (tree.Q<Label>("retryLabel") is { } retryLabel) retryLabel.tooltip = retryTooltip;
            if (_retryField != null)
            {
                _retryField.value = 2;
                _retryField.tooltip = retryTooltip;
            }

            _delayField = tree.Q<FloatField>("delayField");
            var delayTooltip = AvatarUploaderText.L("label.avatar_uploader.options.delay_tooltip",
                "Delay in seconds between uploads and retries");
            if (tree.Q<Label>("delayLabel") is { } delayLabel) delayLabel.tooltip = delayTooltip;
            if (_delayField != null)
            {
                _delayField.value = 1f;
                _delayField.tooltip = delayTooltip;
            }

            _deferRetriesToggle = tree.Q<Toggle>("deferRetriesToggle");
            if (_deferRetriesToggle != null) _deferRetriesToggle.value = true;

            _autoCaptureToggle = tree.Q<Toggle>("autoCaptureToggle");
            if (_autoCaptureToggle != null) _autoCaptureToggle.value = true;

            _startButton = tree.Q<Button>("startButton");
            if (_startButton != null)
            {
                _startButton.text = AvatarUploaderText.Lf("label.avatar_uploader.action.start", "Upload {0} Avatars", 0);
                _startButton.clicked += StartUpload;
            }

            _progressFill = tree.Q<VisualElement>("progressFill");
            if (_progressFill != null) _progressFill.style.backgroundColor = YkyTheme.Accent;
            _progressMessageLabel = tree.Q<Label>("progressMessage");
            _progressDetailLabel = tree.Q<Label>("progressDetail");
            _progressCountLabel = tree.Q<Label>("progressCount");

            _abortButtonsRow = tree.Q<VisualElement>("abortButtonsRow");
            _abortAfterCurrentButton = tree.Q<Button>("abortAfterCurrent");
            if (_abortAfterCurrentButton != null) _abortAfterCurrentButton.clicked += RequestAbortAfterCurrent;
            _abortImmediateButton = tree.Q<Button>("abortImmediate");
            if (_abortImmediateButton != null) _abortImmediateButton.clicked += RequestAbortImmediate;
        }

        private Button CreatePlatformButton(AvatarUploadPlatform platform, bool supported)
        {
            var displayName = PlatformDisplayName(platform);
            var button = new Button();
            button.AddToClassList("abu-platform-button");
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
                if (IsEntrySelected(entry) && !string.IsNullOrEmpty(entry.id) && !entryIds.Contains(entry.id))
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
