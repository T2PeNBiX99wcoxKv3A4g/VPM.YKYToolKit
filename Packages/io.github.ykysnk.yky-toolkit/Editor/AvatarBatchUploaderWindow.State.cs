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
        // ---------- service state ----------

        private void SyncServiceState()
        {
            if (!_uiBuilt) return;

            _serviceDirty = false;
            _lastSyncTime = EditorApplication.timeSinceStartup;

            var status = AvatarBatchUploadService.Status;
            var busy = IsBatchBusy();
            if (_lastObservedBusy && !busy)
            {
                // The upload finished while the window was open; pick up registry changes such as saved blueprint IDs.
                LoadRegistry();
            }
            _lastObservedBusy = busy;

            UpdateHeaderState();
            UpdateProgress(busy, status);
            UpdateResults();
            UpdateActionState();
        }

        private void UpdateHeaderState()
        {
            var loggedIn = AvatarBatchUploadService.IsLoggedIn;
            if (_loginLabel != null)
            {
                _loginLabel.text = loggedIn
                    ? AvatarUploaderText.L("label.avatar_uploader.header.login.signed_in", "VRChat: Signed in")
                    : AvatarUploaderText.L("label.avatar_uploader.header.login.signed_out", "VRChat: Not signed in");
                _loginLabel.style.color = loggedIn ? SuccessColor : WarningColor;
            }

            var rawTarget = AvatarBatchUploadService.ActiveBuildTargetPlatformName ?? string.Empty;
            var targetDisplay = string.IsNullOrWhiteSpace(rawTarget)
                ? AvatarUploaderText.L("label.avatar_uploader.header.build_target_unknown", "Unknown")
                : rawTarget;
            if (_buildTargetLabel != null)
                _buildTargetLabel.text = AvatarUploaderText.Lf("label.avatar_uploader.header.build_target",
                    "Active build target: {0}", targetDisplay);

            var panelOpen = AvatarBatchUploadService.IsControlPanelOpen;
            if (_controlPanelLabel != null)
            {
                _controlPanelLabel.text = panelOpen
                    ? AvatarUploaderText.L("label.avatar_uploader.header.control_panel.open", "Control panel: Open")
                    : AvatarUploaderText.L("label.avatar_uploader.header.control_panel.closed",
                        "Control panel: Closed");
                _controlPanelLabel.style.color = panelOpen ? SuccessColor : MutedColor;
            }

            var warnings = new List<string>();
            if (!loggedIn)
                warnings.Add(AvatarUploaderText.L("label.avatar_uploader.warning.not_logged_in",
                    "You are not signed in to VRChat. You can still start the upload; sign in through the VRChat SDK control panel if uploads fail."));

            var anySupported = false;
            foreach (var platform in AllPlatforms)
            {
                if (!AvatarBatchUploadService.PlatformSupported(platform)) continue;
                anySupported = true;
                break;
            }

            if (!anySupported)
            {
                warnings.Add(AvatarUploaderText.L("label.avatar_uploader.warning.no_platforms",
                    "No supported upload platform was found. Install Windows, Android or iOS build support for this Unity version."));
            }
            else
            {
                var activePlatform = ParseActivePlatform(rawTarget);
                if (activePlatform.HasValue && !AvatarBatchUploadService.PlatformSupported(activePlatform.Value))
                    warnings.Add(AvatarUploaderText.Lf("label.avatar_uploader.warning.active_platform_unsupported",
                        "The active build target {0} is not supported. Install its build support module or switch platforms.",
                        PlatformDisplayName(activePlatform.Value)));
            }

            if (_warningLabel != null)
            {
                _warningLabel.text = string.Join("\n", warnings);
                _warningLabel.style.display = warnings.Count > 0 ? DisplayStyle.Flex : DisplayStyle.None;
            }
        }

        private void UpdateProgress(bool busy, AvatarBatchUploadStatus status)
        {
            var progress = Mathf.Clamp01(AvatarBatchUploadService.Progress);
            if (_progressFill != null)
            {
                _progressFill.style.width = Length.Percent(progress * 100f);
                _progressFill.style.backgroundColor = status switch
                {
                    AvatarBatchUploadStatus.Completed => SuccessColor,
                    AvatarBatchUploadStatus.Failed => ErrorColor,
                    _ => YkyTheme.Accent
                };
            }

            if (_progressCountLabel != null)
                _progressCountLabel.text = AvatarUploaderText.Lf("label.avatar_uploader.progress.count", "{0} / {1}",
                    AvatarBatchUploadService.CompletedCount, AvatarBatchUploadService.TotalCount);

            string message;
            var detail = string.Empty;
            if (busy)
            {
                var currentMessage = AvatarBatchUploadService.CurrentMessage ?? string.Empty;
                if (!string.IsNullOrWhiteSpace(currentMessage))
                {
                    message = currentMessage;
                }
                else
                {
                    message = status == AvatarBatchUploadStatus.Cancelling
                        ? AvatarUploaderText.L("label.avatar_uploader.progress.cancelling", "Cancelling...")
                        : AvatarUploaderText.L("label.avatar_uploader.progress.running", "Uploading...");
                }

                var avatar = AvatarBatchUploadService.CurrentAvatarName ?? string.Empty;
                var platform = AvatarBatchUploadService.CurrentPlatformDisplayName ?? string.Empty;
                if (!string.IsNullOrEmpty(avatar) && !string.IsNullOrEmpty(platform))
                    detail = AvatarUploaderText.Lf("label.avatar_uploader.progress.current", "{0} · {1}", avatar,
                        platform);
                else if (!string.IsNullOrEmpty(avatar))
                    detail = avatar;
                else
                    detail = platform;
            }
            else
            {
                message = status switch
                {
                    AvatarBatchUploadStatus.Completed => AvatarUploaderText.L(
                        "label.avatar_uploader.progress.completed", "Upload finished."),
                    AvatarBatchUploadStatus.Failed => AvatarUploaderText.L(
                        "label.avatar_uploader.progress.failed", "Upload finished with errors."),
                    AvatarBatchUploadStatus.Cancelling => AvatarUploaderText.L(
                        "label.avatar_uploader.progress.cancelling", "Cancelling..."),
                    _ => AvatarUploaderText.L("label.avatar_uploader.progress.idle", "Ready to upload.")
                };
            }

            if (_progressMessageLabel != null) _progressMessageLabel.text = message;
            if (_progressDetailLabel != null)
            {
                _progressDetailLabel.text = detail;
                _progressDetailLabel.style.display = string.IsNullOrEmpty(detail)
                    ? DisplayStyle.None
                    : DisplayStyle.Flex;
            }
        }

        private void UpdateActionState()
        {
            if (_startButton == null) return;

            var busy = IsBatchBusy();
            var interactive = !busy;
            var selectedPlatforms = GetSelectedPlatforms();

            if (_refreshButton != null) _refreshButton.SetEnabled(interactive && !AvatarUploadRegistryStore.IsRefreshing);
            if (_addSettingsButton != null) _addSettingsButton.SetEnabled(interactive);
            foreach (var chip in _tagFilterButtons)
                if (chip != null) chip.SetEnabled(interactive);
            if (_searchField != null) _searchField.SetEnabled(interactive);
            if (_newTagField != null) _newTagField.SetEnabled(interactive);
            if (_addTagButton != null) _addTagButton.SetEnabled(interactive);
            if (_exportTagsButton != null) _exportTagsButton.SetEnabled(interactive);
            if (_importTagsButton != null) _importTagsButton.SetEnabled(interactive);
            if (_continueOnErrorToggle != null) _continueOnErrorToggle.SetEnabled(interactive);
            if (_rollbackToggle != null) _rollbackToggle.SetEnabled(interactive);
            if (_deferRetriesToggle != null) _deferRetriesToggle.SetEnabled(interactive);
            if (_autoCaptureToggle != null) _autoCaptureToggle.SetEnabled(interactive);
            if (_retryField != null) _retryField.SetEnabled(interactive);
            if (_delayField != null) _delayField.SetEnabled(interactive);
            foreach (var deleteButton in _tagDeleteButtons)
                if (deleteButton != null) deleteButton.SetEnabled(interactive);

            var anyUnsupported = false;
            foreach (var row in _platformRows)
            {
                var supported = AvatarBatchUploadService.PlatformSupported(row.Platform);
                row.Supported = supported;
                if (!supported) anyUnsupported = true;
                row.Button.SetEnabled(interactive && supported);
                ApplyPlatformButtonStyle(row);
            }
            if (_platformHintLabel != null)
                _platformHintLabel.style.display = anyUnsupported ? DisplayStyle.Flex : DisplayStyle.None;
            UpdatePlatformSummary();

            var count = CountSelectedFilteredEntries();
            var hasFilteredEntries = _filteredEntries.Count > 0;
            var canStart = interactive && _registryLoaded && count > 0 && selectedPlatforms.Count > 0;
            _startButton.SetEnabled(canStart);
            if (_selectAllToggle != null) _selectAllToggle.SetEnabled(interactive && hasFilteredEntries);
            if (_entryList != null)
                _entryList.Query<Toggle>("select").ForEach(toggle => toggle.SetEnabled(interactive));
            if (busy)
            {
                _startButton.text = AvatarUploaderText.L("label.avatar_uploader.action.uploading", "Uploading...");
                _startButton.tooltip = AvatarUploaderText.L("label.avatar_uploader.action.start_blocked_busy",
                    "An upload is already running.");
            }
            else
            {
                _startButton.text = selectedPlatforms.Count > 0
                    ? AvatarUploaderText.Lf("label.avatar_uploader.action.start_with_platforms",
                        "Upload {0} Avatars · {1}", count, JoinPlatformNames(selectedPlatforms))
                    : AvatarUploaderText.Lf("label.avatar_uploader.action.start", "Upload {0} Avatars", count);
                _startButton.tooltip = count == 0
                    ? hasFilteredEntries
                        ? AvatarUploaderText.L("label.avatar_uploader.action.start_blocked_no_selection",
                            "Select at least one avatar to upload.")
                        : AvatarUploaderText.L("label.avatar_uploader.action.start_blocked_no_entries",
                            "No avatars match the current filter.")
                    : selectedPlatforms.Count == 0
                        ? AvatarUploaderText.L("label.avatar_uploader.action.start_blocked_no_platforms",
                            "Select at least one supported platform.")
                        : AvatarUploaderText.L("label.avatar_uploader.action.start_tooltip",
                            "Upload the selected avatars from the current list to the selected platforms");
            }

            var abortRequested = AvatarBatchUploadService.AbortRequested;
            var immediateAbortRequested = AvatarBatchUploadService.ImmediateAbortRequested;
            if (_abortButtonsRow != null)
                _abortButtonsRow.style.display = busy ? DisplayStyle.Flex : DisplayStyle.None;
            if (_abortAfterCurrentButton != null)
            {
                _abortAfterCurrentButton.style.display = busy ? DisplayStyle.Flex : DisplayStyle.None;
                _abortAfterCurrentButton.SetEnabled(busy && !abortRequested && !immediateAbortRequested);
            }
            if (_abortImmediateButton != null)
            {
                _abortImmediateButton.style.display = busy ? DisplayStyle.Flex : DisplayStyle.None;
                _abortImmediateButton.SetEnabled(busy && !immediateAbortRequested);
            }

            var hasSelection = FindSelectedEntry() != null;
            if (_pingButton != null) _pingButton.SetEnabled(interactive && hasSelection);
        }

        private static string JoinPlatformNames(List<AvatarUploadPlatform> platforms)
        {
            var names = new List<string>(platforms.Count);
            foreach (var platform in platforms)
                names.Add(PlatformDisplayName(platform));
            return string.Join(", ", names);
        }

        // ---------- helpers ----------

        private void SetActionStatus(string text)
        {
            if (_actionStatusLabel == null) return;
            _actionStatusLabel.text = text;
            _actionStatusLabel.style.display = string.IsNullOrEmpty(text) ? DisplayStyle.None : DisplayStyle.Flex;
        }

        [MenuItem("Tools/YKYToolkit/Avatar Batch Uploader", false, Util.Three)]
        private static void ShowWindow()
        {
            var window = GetWindow<AvatarBatchUploaderWindow>();
            window.titleContent = ToolkitIcons.Content(AvatarUploaderText.L(TitleKey, TitleFallback), IconName);
            window.minSize = new Vector2(940f, 640f);
        }
    }
}
#endif
