using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using io.github.ykysnk.Localization.Editor;
using io.github.ykysnk.utils;
using UnityEditor;
using UnityEditor.UIElements;
using UnityEngine;
using UnityEngine.UIElements;
using Object = UnityEngine.Object;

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
            if (!IsSourceVisible(SourceOfFolder(_selectedFolderPath)))
                _selectedFolderPath = DefaultFolderForScope();
            UpdateVisibleFolders();
            ApplyFilter(true);
        }

        private void OnSearchChanged(string text)
        {
            _query = string.IsNullOrEmpty(text) ? string.Empty : text.Trim();
            if (_clearSearchButton != null) _clearSearchButton.SetEnabled(_query.Length > 0);
            ApplyFilter(false);
        }

        private void ClearSearch()
        {
            if (_searchField != null) _searchField.SetValueWithoutNotify(string.Empty);
            OnSearchChanged(string.Empty);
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

        private bool IsSourceVisible(ScriptBrowserSource source) => _scopeIndex switch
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
                if (IsSourceVisible(node.Source))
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

            _scanning = true;
            _nextProgressUiTime = 0.0;
            _scanStopwatch.Restart();
            if (_refreshButton != null) _refreshButton.SetEnabled(false);
            if (_progressRow != null) _progressRow.style.display = DisplayStyle.Flex;
            if (_cancelScanButton != null) _cancelScanButton.SetEnabled(true);
            if (_statusLabel != null)
                _statusLabel.text = ScriptBrowserText.L("label.script_browser.status.collecting",
                    "Collecting script files from Assets/ and Packages/...");

            UpdateScanProgressUi(true);
            _scanTask = Task.Run(() => scanner.Scan(projectRoot, token));
            EditorApplication.update += PollScanTask;
        }

        private void UpdateScanProgressUi(bool force = false)
        {
            if (_scanner == null || _progressLabel == null) return;

            var now = EditorApplication.timeSinceStartup;
            if (!force && now < _nextProgressUiTime) return;
            _nextProgressUiTime = now + 0.05;

            if (_scanner.ProgressStage == 0)
            {
                _progressLabel.text = ScriptBrowserText.L("label.script_browser.status.collecting",
                    "Collecting script files from Assets/ and Packages/...");
                SetProgress(0.03f);
                return;
            }

            var current = _scanner.ProgressCurrent;
            var total = _scanner.ProgressTotal;
            var path = _scanner.ProgressPath;
            _progressLabel.text = ScriptBrowserText.Lf("label.script_browser.status.scanning_file",
                "Analyzing {0} ({1}/{2})", path, current, total);
            SetProgress(total > 0 ? (float)current / total : 0f);
        }

        private void SetProgress(float value)
        {
            if (_progressFill == null) return;
            _progressFill.style.width = Length.Percent(Mathf.Clamp01(value) * 100f);
        }

        private void PollScanTask()
        {
            if (_scanTask == null) return;

            UpdateScanProgressUi();
            if (!_scanTask.IsCompleted) return;

            EditorApplication.update -= PollScanTask;
            var task = _scanTask;
            _scanTask = null;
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

            if (_progressRow != null) _progressRow.style.display = DisplayStyle.None;
            if (_refreshButton != null) _refreshButton.SetEnabled(true);

            ScriptBrowserScanResult result;
            if (task.IsFaulted || task.IsCanceled)
            {
                result = new ScriptBrowserScanResult { Cancelled = true, Failed = true };
                if (task.Exception != null)
                    Utils.LogError(nameof(ScriptBrowserWindow), $"Script scan failed: {task.Exception}");
            }
            else
            {
                result = task.Result;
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

            foreach (var entry in _allEntries)
            {
                entry.SearchMatchLine = null;
                entry.SearchMatchLineNumber = 0;
            }

            _visibleEntries.Clear();
            foreach (var entry in _allEntries)
            {
                if (!IsSourceVisible(entry.Source)) continue;
                if (!IsInSelectedFolder(entry)) continue;
                if (!MatchesQuery(entry)) continue;
                _visibleEntries.Add(entry);
            }

            ScriptBrowserEntry? selection = null;
            if (!string.IsNullOrEmpty(_selectedAssetPath))
            {
                foreach (var entry in _visibleEntries)
                {
                    if (!entry.AssetPath.Equals(_selectedAssetPath, StringComparison.OrdinalIgnoreCase)) continue;
                    selection = entry;
                    break;
                }
            }

            if (selection == null && selectFirstIfNone && _visibleEntries.Count > 0) selection = _visibleEntries[0];
            _selectedEntry = selection;
            _selectedAssetPath = selection != null ? selection.AssetPath : string.Empty;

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

        private bool IsInSelectedFolder(ScriptBrowserEntry entry)
        {
            if (string.IsNullOrEmpty(_selectedFolderPath)) return true;
            if (entry.FolderPath.Equals(_selectedFolderPath, StringComparison.OrdinalIgnoreCase)) return true;
            return entry.FolderPath.StartsWith(_selectedFolderPath + "/", StringComparison.OrdinalIgnoreCase);
        }

        private bool MatchesQuery(ScriptBrowserEntry entry)
        {
            if (_searchTokens.Count == 0) return true;
            string? matchLine = null;
            var matchLineNumber = 0;
            foreach (var token in _searchTokens)
            {
                if (entry.SearchHaystack.IndexOf(token, StringComparison.Ordinal) >= 0) continue;
                if (token.Length >= 2 && entry.RawSource != null)
                {
                    var source = entry.RawSource;
                    var index = source.IndexOf(token, StringComparison.OrdinalIgnoreCase);
                    if (index >= 0)
                    {
                        if (matchLine == null)
                        {
                            FindSourceMatch(source, index, out var foundLine, out var foundLineNumber);
                            matchLine = foundLine;
                            matchLineNumber = foundLineNumber;
                        }

                        continue;
                    }
                }

                entry.SearchMatchLine = null;
                entry.SearchMatchLineNumber = 0;
                return false;
            }

            entry.SearchMatchLine = matchLine;
            entry.SearchMatchLineNumber = matchLineNumber;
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

    }
}
