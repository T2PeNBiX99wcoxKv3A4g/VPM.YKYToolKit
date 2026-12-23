using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Text;
using System.Threading;
using Cysharp.Threading.Tasks;
using io.github.ykysnk.Localization.Editor;
using io.github.ykysnk.utils;
using UnityEditor;
using UnityEditor.UIElements;
using UnityEngine;
using UnityEngine.UIElements;
using Object = UnityEngine.Object;
using Progress = UnityEditor.Progress;

namespace io.github.ykysnk.ykyToolkit.Editor
{
    internal sealed partial class ScriptBrowserWindow : EditorWindow
    {
        private void OnFolderSelectionChanged()
        {
            if (_suppressSelection) return;
            var index = _folderList != null ? _folderList.selectedIndex : -1;
            if (index < 0 || index >= _visibleFolderRows.Count) return;
            var folder = _visibleFolderRows[index].FolderPath;
            if (folder.Equals(_selectedFolderPath, StringComparison.OrdinalIgnoreCase)) return;
            _selectedFolderPath = folder;
            ApplyFilter(true);
        }

        private void OnScriptSelectionChanged()
        {
            if (_suppressSelection) return;
            var index = _scriptList != null ? _scriptList.selectedIndex : -1;
            if (index < 0 || index >= _visibleEntries.Count)
            {
                _selectedEntry = null;
                _selectedAssetPath = string.Empty;
                UpdateDetail(null);
                return;
            }

            var entry = _visibleEntries[index];
            _selectedEntry = entry;
            _selectedAssetPath = entry.AssetPath;
            UpdateDetail(entry);
        }

        private void OnScopeChanged(string value)
        {
            var index = _scopeChoices.IndexOf(value);
            if (index < 0 || index == _scopeIndex) return;
            _scopeIndex = index;
            if (!IsSourceVisible(_scopeIndex, SourceOfFolder(_selectedFolderPath)))
                _selectedFolderPath = DefaultFolderForScope();
            UpdateVisibleFolders();
            ApplyFilter(true);
        }

        private void OnSearchChanged(string text)
        {
            _pendingQuery = string.IsNullOrEmpty(text) ? string.Empty : text.Trim();
            if (_clearSearchButton != null) _clearSearchButton.SetEnabled(_pendingQuery.Length > 0);
            _searchApplyAt = EditorApplication.timeSinceStartup + 0.15;
            if (_searchDebounceActive) return;
            _searchDebounceActive = true;
            EditorApplication.update += ApplyPendingSearch;
        }

        private void ApplyPendingSearch()
        {
            if (!_searchDebounceActive) return;
            if (EditorApplication.timeSinceStartup < _searchApplyAt) return;
            _searchDebounceActive = false;
            EditorApplication.update -= ApplyPendingSearch;
            CommitSearch();
        }

        private void CommitSearch()
        {
            var query = _pendingQuery;
            if (string.Equals(_query, query, StringComparison.Ordinal)) return;
            _query = query;
            ApplyFilter(false);
        }

        private void ClearSearch()
        {
            if (_searchField != null) _searchField.SetValueWithoutNotify(string.Empty);
            _pendingQuery = string.Empty;
            if (_clearSearchButton != null) _clearSearchButton.SetEnabled(false);
            _searchDebounceActive = false;
            EditorApplication.update -= ApplyPendingSearch;
            CommitSearch();
        }

        private string DefaultFolderForScope() => _scopeIndex switch
        {
            0 => "Assets",
            1 => "Packages",
            _ => string.Empty
        };

        private static ScriptBrowserSource SourceOfFolder(string folderPath) =>
            folderPath.StartsWith("Packages", StringComparison.OrdinalIgnoreCase)
                ? ScriptBrowserSource.Packages
                : ScriptBrowserSource.Assets;

        private static bool IsSourceVisible(int scopeIndex, ScriptBrowserSource source) => scopeIndex switch
        {
            0 => source == ScriptBrowserSource.Assets,
            1 => source == ScriptBrowserSource.Packages,
            _ => true
        };

        private void UpdateVisibleFolders()
        {
            _visibleFolderRows.Clear();
            if (_scopeIndex == 2 && _combinedFolderNode != null) _visibleFolderRows.Add(_combinedFolderNode);
            foreach (var node in _folderRows)
                if (IsSourceVisible(_scopeIndex, node.Source))
                    _visibleFolderRows.Add(node);

            var index = -1;
            for (var i = 0; i < _visibleFolderRows.Count; i++)
            {
                if (!_visibleFolderRows[i].FolderPath.Equals(_selectedFolderPath, StringComparison.OrdinalIgnoreCase))
                    continue;
                index = i;
                break;
            }

            if (index < 0)
            {
                var fallback = DefaultFolderForScope();
                _selectedFolderPath = fallback;
                for (var i = 0; i < _visibleFolderRows.Count; i++)
                {
                    if (!_visibleFolderRows[i].FolderPath.Equals(fallback, StringComparison.OrdinalIgnoreCase))
                        continue;
                    index = i;
                    break;
                }

                if (index < 0 && _visibleFolderRows.Count > 0)
                {
                    index = 0;
                    _selectedFolderPath = _visibleFolderRows[0].FolderPath;
                }
            }

            _suppressSelection = true;
            if (_folderList != null)
            {
                _folderList.itemsSource = _visibleFolderRows;
                _folderList.Rebuild();
                _folderList.selectedIndex = index;
            }

            _suppressSelection = false;
        }

        private void Rescan()
        {
            if (_scriptList == null || _scanning) return;

            var projectRoot = Directory.GetParent(Application.dataPath)?.FullName ?? string.Empty;
            _scanner = new ScriptBrowserScanner();
            _scanCancel = new CancellationTokenSource();
            var token = _scanCancel.Token;
            var scanner = _scanner;
            var cancel = _scanCancel;

            _scanning = true;
            _scanStopwatch.Restart();
            if (_refreshButton != null) _refreshButton.SetEnabled(false);
            UpdateEmptyState();

            var collectingText = ScriptBrowserText.L("label.script_browser.status.collecting",
                "Collecting script files from Assets/ and Packages/...");
            var scanningFormat = ScriptBrowserText.L("label.script_browser.status.scanning_file",
                "Analyzing {0} ({1}/{2})");
            if (_statusLabel != null) _statusLabel.text = collectingText;

            var progressTitle = ScriptBrowserText.L(TitleKey, TitleFallback);
            _scanProgressId = Progress.Start(progressTitle, collectingText, Progress.Options.Managed);
            var progressId = _scanProgressId;
            var progressGate = new ScanProgressGate(progressId);
            _scanProgressGate = progressGate;
            if (progressId >= 0)
            {
                Progress.RegisterCancelCallback(progressId, () =>
                {
                    if (cancel.IsCancellationRequested || EditorApplication.isCompiling ||
                        EditorApplication.isUpdating) return false;
                    cancel.Cancel();
                    return true;
                });
            }

            _scanTaskPending = true;
            _scanTask = UniTask.RunOnThreadPool(
                () => ScanInBackground(scanner, projectRoot, token, progressGate, collectingText, scanningFormat),
                configureAwait: false);
            EditorApplication.update += PollScanTask;
        }

        private static ScriptBrowserScanResult ScanInBackground(ScriptBrowserScanner scanner, string projectRoot,
            CancellationToken token, ScanProgressGate progressGate, string collectingText, string scanningFormat)
        {
            var previousPriority = System.Threading.ThreadPriority.Normal;
            var priorityChanged = false;
            try
            {
                previousPriority = Thread.CurrentThread.Priority;
                Thread.CurrentThread.Priority = System.Threading.ThreadPriority.BelowNormal;
                priorityChanged = true;
            }
            catch (Exception)
            {
                // Thread priority is best-effort on some runtimes.
            }

            try
            {
                return scanner.Scan(projectRoot, token, (stage, current, total, path) =>
                {
                    if (!progressGate.Active) return;
                    var progressId = progressGate.ProgressId;
                    if (progressId < 0) return;
                    if (stage == 0)
                    {
                        try
                        {
                            if (progressGate.Active) Progress.Report(progressId, 0.03f, collectingText);
                        }
                        catch (Exception)
                        {
                        }

                        return;
                    }

                    string description;
                    try
                    {
                        description = string.Format(CultureInfo.InvariantCulture, scanningFormat, path, current, total);
                    }
                    catch (FormatException)
                    {
                        description = string.Format(CultureInfo.InvariantCulture, "Analyzing {0} ({1}/{2})",
                            path, current, total);
                    }

                    var value = total > 0 ? (float)current / total : 0f;
                    try
                    {
                        if (progressGate.Active)
                            Progress.Report(progressId, Mathf.Clamp01(value), description);
                    }
                    catch (Exception)
                    {
                    }
                });
            }
            finally
            {
                if (priorityChanged)
                {
                    try
                    {
                        Thread.CurrentThread.Priority = previousPriority;
                    }
                    catch (Exception)
                    {
                    }
                }
            }
        }

        private void CancelScanProgress()
        {
            var gate = _scanProgressGate;
            _scanProgressGate = null;
            if (gate != null) gate.Active = false;

            var progressId = _scanProgressId;
            _scanProgressId = -1;
            if (progressId < 0) return;
            try
            {
                Progress.UnregisterCancelCallback(progressId);
            }
            catch (Exception)
            {
            }

            try
            {
                Progress.Finish(progressId, Progress.Status.Canceled);
            }
            catch (Exception)
            {
            }
        }

        private void PollScanTask()
        {
            if (!_scanTaskPending) return;

            var status = _scanTask.Status;
            if (status == UniTaskStatus.Pending) return;

            EditorApplication.update -= PollScanTask;
            _scanTaskPending = false;
            var task = _scanTask;
            var scanner = _scanner;
            _scanner = null;
            _scanning = false;
            _scanStopwatch.Stop();
            var elapsed = _scanStopwatch.Elapsed.TotalSeconds;

            if (_scanCancel != null)
            {
                _scanCancel.Dispose();
                _scanCancel = null;
            }

            if (_refreshButton != null) _refreshButton.SetEnabled(true);
            UpdateEmptyState();

            ScriptBrowserScanResult result;
            if (status == UniTaskStatus.Succeeded)
            {
                result = task.GetAwaiter().GetResult();
            }
            else
            {
                var failed = status == UniTaskStatus.Faulted;
                result = new ScriptBrowserScanResult { Cancelled = true, Failed = failed };
                try
                {
                    task.GetAwaiter().GetResult();
                }
                catch (OperationCanceledException)
                {
                }
                catch (Exception e)
                {
                    Utils.LogError(nameof(ScriptBrowserWindow), $"Script scan failed: {e}");
                }
            }

            var gate = _scanProgressGate;
            _scanProgressGate = null;
            if (gate != null) gate.Active = false;

            var progressId = _scanProgressId;
            _scanProgressId = -1;
            if (progressId >= 0)
            {
                try
                {
                    Progress.UnregisterCancelCallback(progressId);
                }
                catch (Exception)
                {
                }

                try
                {
                    var progressStatus = result.Failed
                        ? Progress.Status.Failed
                        : result.Cancelled
                            ? Progress.Status.Canceled
                            : Progress.Status.Succeeded;
                    Progress.Finish(progressId, progressStatus);
                }
                catch (Exception)
                {
                }
            }

            if (scanner != null)
            {
                foreach (var warning in scanner.Warnings)
                    Utils.LogWarning(nameof(ScriptBrowserScanner), warning);
                foreach (var error in scanner.Errors)
                    Utils.LogError(nameof(ScriptBrowserScanner), error);
            }

            ApplyScanResult(result, elapsed);
        }

        private void ApplyScanResult(ScriptBrowserScanResult result, double elapsedSeconds)
        {
            _result = result;
            _hasScanned = true;
            _allEntries.Clear();
            _allEntries.AddRange(result.Entries);
            _folderRows.Clear();
            _folderRows.AddRange(result.FolderRows);
            _combinedFolderNode = new ScriptBrowserFolderNode(ScriptBrowserSource.Assets, string.Empty,
                string.Empty, 0)
            {
                ScriptCount = result.ScriptCount,
                TotalLines = result.TotalLines
            };

            if (_countsLabel != null)
                _countsLabel.text = ScriptBrowserText.Lf("label.script_browser.summary.scan_format",
                    "Assets: {0} scripts, {1} folders, {2} lines | Packages: {3} scripts, {4} folders, {5} lines | Total: {6} scripts, {7} folders, {8} lines",
                    result.AssetsScriptCount, result.AssetsFolderCount, result.AssetsTotalLines,
                    result.PackagesScriptCount, result.PackagesFolderCount, result.PackagesTotalLines,
                    result.ScriptCount, result.FolderCount, result.TotalLines);

            if (_statusLabel != null)
            {
                if (result.Failed)
                {
                    _statusLabel.text = ScriptBrowserText.L("label.script_browser.status.failed",
                        "Scan failed. See the Console for details.");
                }
                else if (result.Cancelled)
                {
                    _statusLabel.text = ScriptBrowserText.L("label.script_browser.status.cancelled",
                        "Scan cancelled; showing partial results.");
                }
                else if (result.SkippedCount > 0)
                {
                    _statusLabel.text = ScriptBrowserText.Lf("label.script_browser.status.done_with_skips_format",
                        "Scanned {0} scripts in {1:0.00} s ({2} skipped).", result.ScriptCount,
                        elapsedSeconds, result.SkippedCount);
                }
                else
                {
                    _statusLabel.text = ScriptBrowserText.Lf("label.script_browser.status.done_format",
                        "Scanned {0} scripts in {1:0.00} s.", result.ScriptCount, elapsedSeconds);
                }
            }

            UpdateVisibleFolders();
            ApplyFilter(true);
        }

        private void ApplyFilter(bool selectFirstIfNone)
        {
            _searchTokens.Clear();
            if (!string.IsNullOrEmpty(_query))
            {
                var tokens = _query.Split(new[] { ' ', '\t', '\n', '\r' }, StringSplitOptions.RemoveEmptyEntries);
                foreach (var token in tokens) _searchTokens.Add(token.ToLowerInvariant());
            }

            var cts = new CancellationTokenSource();
            var previous = _filterCancel;
            _filterCancel = cts;
            if (previous != null)
                previous.Cancel();

            var version = ++_filterVersion;
            var entriesSnapshot = new List<ScriptBrowserEntry>(_allEntries);
            var searchTokens = _searchTokens.ToArray();
            var folderPath = _selectedFolderPath;
            var scopeIndex = _scopeIndex;
            ApplyFilterAsync(entriesSnapshot, folderPath, scopeIndex, searchTokens, selectFirstIfNone, version, cts)
                .Forget();
        }

        private async UniTaskVoid ApplyFilterAsync(List<ScriptBrowserEntry> entries, string folderPath, int scopeIndex,
            string[] searchTokens, bool selectFirstIfNone, int version, CancellationTokenSource cts)
        {
            ScriptBrowserFilterResult result;
            try
            {
                var token = cts.Token;
                result = await UniTask.RunOnThreadPool(
                    () => FilterEntries(entries, folderPath, scopeIndex, searchTokens, token),
                    configureAwait: true, cancellationToken: token);
            }
            catch (OperationCanceledException)
            {
                return;
            }
            catch (Exception e)
            {
                Utils.LogError(nameof(ScriptBrowserWindow), $"Script filter failed: {e}");
                return;
            }
            finally
            {
                if (!ReferenceEquals(_filterCancel, cts))
                {
                    try
                    {
                        cts.Dispose();
                    }
                    catch (Exception)
                    {
                    }
                }
            }

            if (this == null || version != _filterVersion) return;
            ApplyFilterResult(result, selectFirstIfNone);
        }

        private void ApplyFilterResult(ScriptBrowserFilterResult result, bool selectFirstIfNone)
        {
            ScriptBrowserEntry? selection = null;
            if (!string.IsNullOrEmpty(_selectedAssetPath))
            {
                foreach (var entry in result.Entries)
                {
                    if (!entry.AssetPath.Equals(_selectedAssetPath, StringComparison.OrdinalIgnoreCase)) continue;
                    selection = entry;
                    break;
                }
            }

            if (selection == null && selectFirstIfNone && result.Entries.Count > 0) selection = result.Entries[0];
            _selectedEntry = selection;
            _selectedAssetPath = selection != null ? selection.AssetPath : string.Empty;

            foreach (var oldEntry in _visibleEntries)
            {
                oldEntry.SearchMatchLine = null;
                oldEntry.SearchMatchLineNumber = 0;
            }

            _visibleEntries.Clear();
            _visibleEntries.AddRange(result.Entries);
            foreach (var match in result.Matches)
            {
                match.Key.SearchMatchLine = match.Value.Line;
                match.Key.SearchMatchLineNumber = match.Value.LineNumber;
            }

            _suppressSelection = true;
            if (_scriptList != null)
            {
                _scriptList.itemsSource = _visibleEntries;
                _scriptList.Rebuild();
                _scriptList.selectedIndex = selection != null ? _visibleEntries.IndexOf(selection) : -1;
            }

            _suppressSelection = false;

            UpdateResultCount();
            UpdateEmptyState();
            UpdateDetail(selection);
        }

        private static ScriptBrowserFilterResult FilterEntries(List<ScriptBrowserEntry> entries, string folderPath,
            int scopeIndex, string[] searchTokens, CancellationToken token)
        {
            var result = new ScriptBrowserFilterResult();
            for (var i = 0; i < entries.Count; i++)
            {
                if ((i & 63) == 0) token.ThrowIfCancellationRequested();
                var entry = entries[i];
                if (!IsSourceVisible(scopeIndex, entry.Source)) continue;
                if (!IsInSelectedFolder(folderPath, entry)) continue;
                if (!MatchesQuery(entry, searchTokens, out var matchLine, out var matchLineNumber)) continue;

                result.Entries.Add(entry);
                if (matchLine != null)
                    result.Matches[entry] = new ScriptBrowserMatch(matchLine, matchLineNumber);
            }

            return result;
        }

        private static bool IsInSelectedFolder(string folderPath, ScriptBrowserEntry entry)
        {
            if (string.IsNullOrEmpty(folderPath)) return true;
            if (entry.FolderPath.Equals(folderPath, StringComparison.OrdinalIgnoreCase)) return true;
            return entry.FolderPath.StartsWith(folderPath + "/", StringComparison.OrdinalIgnoreCase);
        }

        private static bool MatchesQuery(ScriptBrowserEntry entry, string[] searchTokens, out string? matchLine,
            out int matchLineNumber)
        {
            matchLine = null;
            matchLineNumber = 0;
            if (searchTokens.Length == 0) return true;

            string? foundLine = null;
            var foundLineNumber = 0;
            foreach (var token in searchTokens)
            {
                if (entry.SearchHaystack.IndexOf(token, StringComparison.Ordinal) >= 0) continue;
                if (token.Length >= 2 && entry.RawSource != null)
                {
                    var source = entry.RawSource;
                    var index = source.IndexOf(token, StringComparison.OrdinalIgnoreCase);
                    if (index >= 0)
                    {
                        if (foundLine == null)
                        {
                            FindSourceMatch(source, index, out var line, out var lineNumber);
                            foundLine = line;
                            foundLineNumber = lineNumber;
                        }

                        continue;
                    }
                }

                return false;
            }

            matchLine = foundLine;
            matchLineNumber = foundLineNumber;
            return true;
        }

        private static void FindSourceMatch(string source, int index, out string line, out int lineNumber)
        {
            var lineStart = source.LastIndexOf('\n', Math.Max(0, index - 1)) + 1;
            var lineEnd = source.IndexOf('\n', index);
            if (lineEnd < 0) lineEnd = source.Length;

            lineNumber = 1;
            for (var i = 0; i < index; i++)
                if (source[i] == '\n') lineNumber++;

            var windowStart = Math.Max(lineStart, index - 80);
            var windowEnd = Math.Min(lineEnd, index + 140);
            var text = source.Substring(windowStart, windowEnd - windowStart).Trim();
            if (windowStart > lineStart) text = "..." + text;
            if (windowEnd < lineEnd) text += "...";
            if (text.Length > 220) text = text.Substring(0, 217) + "...";
            line = text;
        }

        private void UpdateResultCount()
        {
            if (_resultCountLabel == null) return;
            var assets = _result != null ? _result.AssetsScriptCount : 0;
            var packages = _result != null ? _result.PackagesScriptCount : 0;
            _resultCountLabel.text = ScriptBrowserText.Lf("label.script_browser.summary.results_format",
                "{0} shown / {1} scripts (Assets: {2} | Packages: {3})", _visibleEntries.Count, _allEntries.Count,
                assets, packages);
        }

        private void UpdateEmptyState()
        {
            if (_scriptList == null || _emptyListLabel == null) return;
            if (_scanning)
            {
                var scanningText = ScriptBrowserText.L("label.script_browser.status.scanning_banner",
                    "Scanning in progress — see the Unity progress bar in the bottom-right corner.");
                if (_folderList != null) _folderList.style.display = DisplayStyle.Flex;
                if (_folderScanningLabel != null)
                {
                    _folderScanningLabel.style.display = DisplayStyle.Flex;
                    _folderScanningLabel.text = scanningText;
                    _folderScanningLabel.AddToClassList("script-browser__scanning-label");
                }

                _scriptList.style.display = DisplayStyle.Flex;
                _emptyListLabel.style.display = DisplayStyle.Flex;
                _emptyListLabel.text = scanningText;
                _emptyListLabel.AddToClassList("script-browser__scanning-label");
                return;
            }

            if (_folderList != null) _folderList.style.display = DisplayStyle.Flex;
            if (_folderScanningLabel != null)
            {
                _folderScanningLabel.style.display = DisplayStyle.None;
                _folderScanningLabel.RemoveFromClassList("script-browser__scanning-label");
            }

            _emptyListLabel.RemoveFromClassList("script-browser__scanning-label");
            var hasVisible = _visibleEntries.Count > 0;
            _scriptList.style.display = hasVisible ? DisplayStyle.Flex : DisplayStyle.None;
            _emptyListLabel.style.display = hasVisible ? DisplayStyle.None : DisplayStyle.Flex;
            if (hasVisible) return;

            if (!_hasScanned)
                _emptyListLabel.text = ScriptBrowserText.L("label.script_browser.empty.initial",
                    "No scripts scanned yet. Click Rescan to scan Assets/ and Packages/.");
            else if (_allEntries.Count == 0)
                _emptyListLabel.text = ScriptBrowserText.L("label.script_browser.empty.no_scripts",
                    "No .cs scripts were found under Assets/ or Packages/.");
            else
                _emptyListLabel.text = ScriptBrowserText.L("label.script_browser.empty.no_results",
                    "No scripts match the current folder and search filters.");
        }

        private sealed class ScanProgressGate
        {
            internal ScanProgressGate(int progressId)
            {
                ProgressId = progressId;
            }

            internal int ProgressId { get; }
            internal volatile bool Active = true;
        }

        private sealed class ScriptBrowserFilterResult
        {
            internal List<ScriptBrowserEntry> Entries { get; } = new();
            internal Dictionary<ScriptBrowserEntry, ScriptBrowserMatch> Matches { get; } = new();
        }

        private readonly struct ScriptBrowserMatch
        {
            internal ScriptBrowserMatch(string line, int lineNumber)
            {
                Line = line;
                LineNumber = lineNumber;
            }

            internal string Line { get; }
            internal int LineNumber { get; }
        }
    }
}
