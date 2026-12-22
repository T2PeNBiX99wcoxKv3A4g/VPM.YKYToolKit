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

namespace io.github.ykysnk.ykyToolkit.Editor
{
    /// <summary>
    ///     Editor window that lists C# scripts under <c>Assets/</c> and <c>Packages/</c>, keeps both roots separated in
    ///     the folder tree and counts, and shows a generated description of what each script appears to do. Parsed entries
    ///     are cached between searches; files are only read again on Rescan.
    /// </summary>
    internal sealed partial class ScriptBrowserWindow : EditorWindow
    {
        private const string TitleKey = "label.script_browser.window.title";
        private const string TitleFallback = "Script Browser";

        [SerializeField] private VisualTreeAsset? uxml;

        private readonly List<ScriptBrowserEntry> _allEntries = new();
        private readonly List<ScriptBrowserEntry> _visibleEntries = new();
        private readonly List<ScriptBrowserFolderNode> _folderRows = new();
        private readonly List<ScriptBrowserFolderNode> _visibleFolderRows = new();
        private readonly List<string> _searchTokens = new();
        private readonly List<string> _scopeChoices = new();

        private ScriptBrowserScanResult? _result;
        private ScriptBrowserFolderNode? _combinedFolderNode;
        private bool _hasScanned;
        private string _selectedFolderPath = string.Empty;
        private string _query = string.Empty;
        private string _selectedAssetPath = string.Empty;
        private ScriptBrowserEntry? _selectedEntry;
        private bool _suppressSelection;
        private int _scopeIndex = 2;

        private ToolbarSearchField? _searchField;
        private Button? _clearSearchButton;
        private PopupField<string>? _scopePopup;
        private Label? _countsLabel;
        private Label? _resultCountLabel;
        private Label? _statusLabel;
        private Label? _emptyListLabel;
        private ListView? _folderList;
        private ListView? _scriptList;
        private ScrollView? _detailScroll;
        private VisualElement? _detailContent;
        private Label? _detailEmptyLabel;
        private Button? _pingButton;
        private Button? _openButton;
        private Button? _copyPathButton;
        private Button? _copySummaryButton;
        private Button? _refreshButton;
        private VisualElement? _progressRow;
        private Label? _progressLabel;
        private VisualElement? _progressFill;
        private Button? _cancelScanButton;
        private ScriptBrowserScanner? _scanner;
        private CancellationTokenSource? _scanCancel;
        private UniTask<ScriptBrowserScanResult> _scanTask;
        private bool _scanTaskPending;
        private CancellationTokenSource? _filterCancel;
        private int _filterVersion;
        private bool _searchDebounceActive;
        private double _searchApplyAt;
        private string _pendingQuery = string.Empty;
        private readonly Stopwatch _scanStopwatch = new();
        private bool _scanning;
        private double _nextProgressUiTime;

        private void OnDestroy()
        {
            EditorApplication.update -= PollScanTask;
            EditorApplication.update -= ApplyPendingSearch;
            _searchDebounceActive = false;
            _scanTaskPending = false;
            _filterVersion++;
            if (_scanCancel != null)
            {
                _scanCancel.Cancel();
                _scanCancel.Dispose();
                _scanCancel = null;
            }

            if (_filterCancel != null)
            {
                _filterCancel.Cancel();
                _filterCancel.Dispose();
                _filterCancel = null;
            }

            _scanner = null;
            _scanning = false;
        }

    }
}
