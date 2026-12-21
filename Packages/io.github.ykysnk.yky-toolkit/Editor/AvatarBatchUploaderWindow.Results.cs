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
        // ---------- results ----------

        private void WireResultsCard(VisualElement tree)
        {
            _resultsSummaryLabel = tree.Q<Label>("resultsSummary");

            _copyLogButton = tree.Q<Button>("copyLogButton");
            if (_copyLogButton != null) _copyLogButton.clicked += CopyLog;

            _resultsListView = tree.Q<ListView>("resultsListView");
            if (_resultsListView != null)
            {
                _resultsListView.itemsSource = _displayedResults;
                _resultsListView.fixedItemHeight = ResultRowHeight;
                _resultsListView.virtualizationMethod = CollectionVirtualizationMethod.FixedHeight;
                _resultsListView.showAlternatingRowBackgrounds = AlternatingRowBackground.None;
                _resultsListView.makeItem = CreateResultRow;
                _resultsListView.bindItem = BindResultRow;
            }

            _resultsEmptyLabel = tree.Q<Label>("resultsEmpty");
        }

        private static VisualElement CreateResultRow()
        {
            var row = new VisualElement();
            row.AddToClassList("abu-result-row");

            var badge = new Label { name = "status" };
            badge.AddToClassList("abu-result-status");
            row.Add(badge);

            var content = new VisualElement { name = "content" };
            content.AddToClassList("abu-result-content");

            var title = new Label { name = "title" };
            title.AddToClassList("abu-result-title");
            content.Add(title);

            var detail = new Label { name = "detail" };
            detail.AddToClassList("abu-result-detail");
            content.Add(detail);
            row.Add(content);

            return row;
        }

        private void BindResultRow(VisualElement element, int index)
        {
            var badge = element.Q<Label>("status");
            var title = element.Q<Label>("title");
            var detail = element.Q<Label>("detail");

            if (index < 0 || index >= _displayedResults.Count)
            {
                element.tooltip = string.Empty;
                if (badge != null) badge.text = string.Empty;
                if (title != null) title.text = string.Empty;
                if (detail != null) detail.text = string.Empty;
                return;
            }

            var result = _displayedResults[index];
            var kind = ClassifyResult(result);
            var color = ResultKindColor(kind);

            if (badge != null)
            {
                badge.text = ResultKindLabel(kind);
                badge.style.color = color;
                badge.style.backgroundColor = new Color(color.r, color.g, color.b, 0.18f);
            }

            var avatarName = string.IsNullOrEmpty(result.avatarName) ? result.entryId : result.avatarName;
            var platform = PlatformDisplayName(result.platform);
            if (title != null)
                title.text = AvatarUploaderText.Lf("label.avatar_uploader.result.item_title", "{0} · {1}",
                    avatarName, platform);

            var blueprint = result.blueprintId ?? string.Empty;
            var message = result.message ?? string.Empty;
            string detailText;
            if (kind == ResultKind.Success)
            {
                if (!string.IsNullOrEmpty(blueprint))
                    detailText = AvatarUploaderText.Lf("label.avatar_uploader.result.blueprint",
                        "Blueprint: {0}", blueprint);
                else
                    detailText = message;
                if (!string.IsNullOrEmpty(blueprint) && !string.IsNullOrEmpty(message))
                    detailText += " · " + message;
            }
            else
            {
                detailText = !string.IsNullOrEmpty(message)
                    ? message
                    : AvatarUploaderText.L("label.avatar_uploader.result.unknown_error", "Unknown error");
            }

            if (detail != null) detail.text = detailText;
            element.tooltip = detailText;
        }

        private void UpdateResults()
        {
            var latest = AvatarBatchUploadService.Results;
            if (ResultsChanged(latest))
            {
                _displayedResults.Clear();
                if (latest != null)
                    foreach (var result in latest)
                        if (result != null)
                            _displayedResults.Add(result);

                if (_resultsListView != null)
                {
                    _resultsListView.itemsSource = _displayedResults;
                    _resultsListView.Rebuild();
                }
            }

            var succeeded = 0;
            var failed = 0;
            var skipped = 0;
            var cancelled = 0;
            foreach (var result in _displayedResults)
            {
                switch (ClassifyResult(result))
                {
                    case ResultKind.Success:
                        succeeded++;
                        break;
                    case ResultKind.Failed:
                        failed++;
                        break;
                    case ResultKind.Cancelled:
                        cancelled++;
                        break;
                    default:
                        skipped++;
                        break;
                }
            }

            var hasResults = _displayedResults.Count > 0;
            if (_resultsSummaryLabel != null)
            {
                _resultsSummaryLabel.text = hasResults
                    ? AvatarUploaderText.Lf("label.avatar_uploader.results.summary",
                        "Results: {0} succeeded, {1} failed, {2} skipped, {3} cancelled",
                        succeeded, failed, skipped, cancelled)
                    : AvatarUploaderText.L("label.avatar_uploader.results.title", "Results");
            }

            if (_resultsListView != null)
                _resultsListView.style.display = hasResults ? DisplayStyle.Flex : DisplayStyle.None;
            if (_resultsEmptyLabel != null)
                _resultsEmptyLabel.style.display = hasResults ? DisplayStyle.None : DisplayStyle.Flex;
            if (_copyLogButton != null) _copyLogButton.SetEnabled(hasResults);
        }

        private bool ResultsChanged(IReadOnlyList<AvatarUploadItemResult> latest)
        {
            if (latest == null) return _displayedResults.Count > 0;
            if (latest.Count != _displayedResults.Count) return true;

            for (var i = 0; i < latest.Count; i++)
            {
                var next = latest[i];
                var current = _displayedResults[i];
                if (ReferenceEquals(next, current)) continue;
                if (next == null) return true;
                if (!string.Equals(next.entryId, current.entryId, StringComparison.Ordinal) ||
                    !string.Equals(next.avatarName, current.avatarName, StringComparison.Ordinal) ||
                    next.platform != current.platform ||
                    next.success != current.success ||
                    next.skipped != current.skipped ||
                    !string.Equals(next.message, current.message, StringComparison.Ordinal) ||
                    !string.Equals(next.blueprintId, current.blueprintId, StringComparison.Ordinal))
                    return true;
            }

            return false;
        }

        private static ResultKind ClassifyResult(AvatarUploadItemResult result)
        {
            if (result.success) return ResultKind.Success;
            var message = result.message;
            if (!string.IsNullOrEmpty(message) &&
                (message.IndexOf("cancel", StringComparison.OrdinalIgnoreCase) >= 0 ||
                 message.IndexOf("abort", StringComparison.OrdinalIgnoreCase) >= 0))
                return ResultKind.Cancelled;
            return result.skipped ? ResultKind.Skipped : ResultKind.Failed;
        }

        private static Color ResultKindColor(ResultKind kind) => kind switch
        {
            ResultKind.Success => SuccessColor,
            ResultKind.Cancelled => WarningColor,
            ResultKind.Skipped => MutedColor,
            _ => ErrorColor
        };

        private static string ResultKindLabel(ResultKind kind) => kind switch
        {
            ResultKind.Success => AvatarUploaderText.L("label.avatar_uploader.result.success", "Success"),
            ResultKind.Cancelled => AvatarUploaderText.L("label.avatar_uploader.result.cancelled", "Cancelled"),
            ResultKind.Skipped => AvatarUploaderText.L("label.avatar_uploader.result.skipped", "Skipped"),
            _ => AvatarUploaderText.L("label.avatar_uploader.result.failed", "Failed")
        };

        private void CopyLog()
        {
            if (_displayedResults.Count == 0)
            {
                SetActionStatus(AvatarUploaderText.L("label.avatar_uploader.status.no_log",
                    "There is no upload log to copy yet."));
                return;
            }

            var builder = new StringBuilder();
            builder.AppendLine(AvatarUploaderText.L("label.avatar_uploader.log.title", "Avatar Batch Upload Log"));
            builder.AppendLine(AvatarUploaderText.Lf("label.avatar_uploader.log.generated", "Generated: {0}",
                DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture)));
            builder.AppendLine();

            foreach (var result in _displayedResults)
            {
                var kind = ClassifyResult(result);
                var avatarName = string.IsNullOrEmpty(result.avatarName) ? result.entryId : result.avatarName;
                var platform = PlatformDisplayName(result.platform);
                var message = result.message ?? string.Empty;
                var blueprint = result.blueprintId ?? string.Empty;

                switch (kind)
                {
                    case ResultKind.Success:
                        var successSuffix = string.IsNullOrEmpty(blueprint)
                            ? string.Empty
                            : AvatarUploaderText.Lf("label.avatar_uploader.log.blueprint_suffix",
                                " - Blueprint: {0}", blueprint);
                        builder.AppendLine(AvatarUploaderText.Lf("label.avatar_uploader.log.line_success",
                            "[Success] {0} ({1}){2}", avatarName, platform, successSuffix));
                        break;
                    case ResultKind.Cancelled:
                        builder.AppendLine(AvatarUploaderText.Lf("label.avatar_uploader.log.line_cancelled",
                            "[Cancelled] {0} ({1}){2}", avatarName, platform, FormatLogMessageSuffix(message)));
                        break;
                    case ResultKind.Skipped:
                        builder.AppendLine(AvatarUploaderText.Lf("label.avatar_uploader.log.line_skipped",
                            "[Skipped] {0} ({1}){2}", avatarName, platform, FormatLogMessageSuffix(message)));
                        break;
                    default:
                        builder.AppendLine(AvatarUploaderText.Lf("label.avatar_uploader.log.line_failed",
                            "[Failed] {0} ({1}): {2}", avatarName, platform,
                            string.IsNullOrEmpty(message)
                                ? AvatarUploaderText.L("label.avatar_uploader.result.unknown_error", "Unknown error")
                                : message));
                        break;
                }
            }

            EditorGUIUtility.systemCopyBuffer = builder.ToString();
            SetActionStatus(AvatarUploaderText.L("label.avatar_uploader.status.copied",
                "Upload log copied to clipboard."));
        }

        private static string FormatLogMessageSuffix(string message) =>
            string.IsNullOrEmpty(message) ? string.Empty : ": " + message;

    }
}
#endif
