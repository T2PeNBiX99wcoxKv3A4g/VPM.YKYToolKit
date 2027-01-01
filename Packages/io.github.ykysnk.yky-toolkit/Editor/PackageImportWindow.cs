#if UNITY_EDITOR
using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using Cysharp.Threading.Tasks;
using io.github.ykysnk.Localization.Editor;
using io.github.ykysnk.utils;
using io.github.ykysnk.ykyToolkit.Editor.Patches;
using UnityEditor;
using UnityEngine;
using UnityEngine.UIElements;

namespace io.github.ykysnk.ykyToolkit.Editor
{
    /// <summary>
    ///     UI Toolkit replacement for Unity's built-in Import Unity Package window. The import wizard still owns the
    ///     package data and performs the actual import; this window only presents the items and calls the wizard's
    ///     next/previous/cancel actions.
    /// </summary>
    internal sealed class PackageImportWindow : EditorWindow
    {
        private const int StateDisabled = -1;
        private const int StateNone = 0;
        private const int StateAll = 1;
        private const int StateMixed = 2;
        private const float RowHeight = 22f;

        [SerializeField] private VisualTreeAsset? uxml;

        private static PackageImportWindow? _instance;

        private object? _wizard;
        private object? _items;
        private VisualElement? _tree;
        private Image? _packageIcon;
        private Label? _packageNameLabel;
        private Label? _stepSubtitleLabel;
        private Label? _stepLabel;
        private VisualElement? _importContent;
        private VisualElement? _nothingPanel;
        private TreeView? _treeList;
        private Button? _allButton;
        private Button? _noneButton;
        private Button? _cancelButton;
        private Button? _backButton;
        private Button? _importButton;
        private Button? _okButton;
        private Label? _securitySummary;
        private Label? _securityDetail;
        private Toggle? _unsafeOverrideToggle;
        private ListView? _securityList;
        private Label? _previewTitle;
        private Label? _previewMeta;
        private VisualElement? _previewHost;
        private PackageImportNode? _selectedNode;
        private Texture2D? _loadedIcon;
        private string _loadedIconPath = string.Empty;
        private bool _built;
        private VisualElement? _tabsBar;
        private readonly List<PackageImportSession> _sessions = new();
        private int _activeSessionIndex = -1;
        private static bool _expectingAdditionalSession;
        private const string PendingPackagesPrefsKey = "YKYToolkit/PackageImportWindow/PendingPackages";

        private readonly PackageImportNode _root = new(null, string.Empty, string.Empty, null, -1);
        private readonly Dictionary<string, PackageImportNode> _folders = new(StringComparer.Ordinal);
        private readonly List<PackageImportNode> _visibleRows = new();
        private readonly Dictionary<string, PackageImportNode> _nodesByPath = new(StringComparer.OrdinalIgnoreCase);
        private readonly Dictionary<VisualElement, ImportTreeLineState> _treeLineStates = new();
        private bool _treeLineRefreshQueued;
        private readonly List<PackageSecurityFinding> _securityFindings = new();
        private readonly Dictionary<string, List<PackageSecurityFinding>> _findingsByPath =
            new(StringComparer.OrdinalIgnoreCase);
        private CancellationTokenSource? _scanCancellation;
        private bool _scanInProgress;
        private PackageSecurityScanResult? _rawScanResult;
        private PackageSecurityScanResult? _scanResult;
        private string _scanSignature = string.Empty;

        private CancellationTokenSource? _previewIndexCancellation;
        private bool _previewIndexInProgress;
        private PackagePreviewIndex? _previewIndex;
        private string _previewIndexSignature = string.Empty;
        private CancellationTokenSource? _previewReadCancellation;
        private Texture2D? _previewTexture;
        private PackageModelView? _modelView;
        private float _modelYaw = PackageModelView.DefaultYaw;
        private float _modelPitch = PackageModelView.DefaultPitch;
        private PackageMaterialView? _materialView;
        private float _materialYaw = PackageMaterialView.DefaultYaw;
        private float _materialPitch = PackageMaterialView.DefaultPitch;
        private CancellationTokenSource? _materialTextureReadCancellation;
        private readonly Dictionary<string, PackageMaterialTexture> _materialTextureCache =
            new(StringComparer.OrdinalIgnoreCase);
        private readonly List<string> _materialTextureCacheOrder = new();
        private readonly HashSet<string> _materialTextureFailures = new(StringComparer.OrdinalIgnoreCase);
        private readonly Dictionary<string, Texture2D> _thumbnailCache = new(StringComparer.OrdinalIgnoreCase);
        private readonly HashSet<string> _thumbnailFailures = new(StringComparer.OrdinalIgnoreCase);
        private readonly Queue<string> _pendingThumbnailPaths = new();
        private readonly HashSet<string> _pendingThumbnailSet = new(StringComparer.OrdinalIgnoreCase);
        private double _nextThumbnailProcessTime;
        private static readonly Dictionary<string, Texture2D?> BuiltinIconCache = new(StringComparer.Ordinal);

        private sealed class PreviewReadResult
        {
            internal string Path = string.Empty;
            internal PackageArchiveEntry? Entry;
            internal bool Found;
            internal string Error = string.Empty;
        }

        private sealed class PackageImportSession
        {
            public string PackagePath = string.Empty;
            public string PackageIconPath = string.Empty;
            public string PackageName = string.Empty;
            public object? InitialItems;
            public object? AssetContentItems;
            public object? ProjectSettingItems;
            public bool IsMultiStep;
            public bool IsProjectSettingStep;
            public object? CurrentItems;
        }

        private sealed class MaterialTextureReadResult
        {
            internal string NodePath = string.Empty;
            internal PackageMaterialInfo? Material;
            internal string Summary = string.Empty;
            internal string BasePath = string.Empty;
            internal string EmissionPath = string.Empty;
            internal Dictionary<string, byte[]> Assets = new(StringComparer.OrdinalIgnoreCase);
            internal string Error = string.Empty;
        }

        internal static void ShowForWizard(object? wizard, object? items)
        {
            if (wizard == null || items == null) return;

            if (_instance != null)
            {
                var window = _instance;
                window._wizard = wizard;
                window._items = items;
                if (_expectingAdditionalSession)
                {
                    _expectingAdditionalSession = false;
                    window.AddSessionFromWizard(items);
                }
                else if (window._sessions.Count == 0)
                {
                    window.AddSessionFromWizard(items);
                }
                else
                {
                    window.CaptureActiveSessionFromWizard(items);
                }

                window.RefreshTabs();
                window.RefreshFromWizard();
                window.Focus();
                return;
            }

            var created = CreateInstance<PackageImportWindow>();
            created._wizard = wizard;
            created._items = items;
            created.AddSessionFromWizard(items);
            _instance = created;
            created.titleContent = new GUIContent("label.package_import_window.title".S());
            created.minSize = new Vector2(760f, 500f);
            created.maxSize = new Vector2(1600f, 1000f);
            created.position = CenteredPosition(1020f, 660f);
            created.ShowUtility();
            created.position = CenteredPosition(1020f, 660f);
        }

        internal static void PrepareIncomingPackage()
        {
            _expectingAdditionalSession = false;
            var window = _instance;
            if (window == null || window._sessions.Count == 0) return;
            window.CaptureActiveSessionFromWizard();
            _expectingAdditionalSession = true;
        }

        private PackageImportSession? ActiveSession =>
            _activeSessionIndex >= 0 && _activeSessionIndex < _sessions.Count
                ? _sessions[_activeSessionIndex]
                : null;

        private void AddSessionFromWizard(object? items)
        {
            var session = new PackageImportSession();
            _sessions.Add(session);
            _activeSessionIndex = _sessions.Count - 1;
            CaptureSessionFromWizard(session, items);
        }

        private void CaptureActiveSessionFromWizard(object? itemsOverride = null)
        {
            var session = ActiveSession;
            if (session != null) CaptureSessionFromWizard(session, itemsOverride ?? _items);
        }

        private void CaptureSessionFromWizard(PackageImportSession session, object? items)
        {
            if (_wizard == null) return;
            session.PackagePath = PackageImportBridge.GetWizardString(_wizard, "m_PackagePath");
            session.PackageIconPath = PackageImportBridge.GetWizardString(_wizard, "m_PackageIconPath");
            session.PackageName = PackageImportBridge.GetWizardString(_wizard, "m_PackageName");
            session.InitialItems = PackageImportBridge.GetWizardItems(_wizard, "m_InitialImportItems");
            session.AssetContentItems = PackageImportBridge.GetWizardItems(_wizard, "m_AssetContentItems");
            session.ProjectSettingItems = PackageImportBridge.GetWizardItems(_wizard, "m_ProjectSettingItems");
            session.IsMultiStep = IsMultiStep;
            session.IsProjectSettingStep = IsProjectSettingStep;
            session.CurrentItems = items;
        }

        private void ApplySessionToWizard(PackageImportSession session)
        {
            var wizard = _wizard ?? PackageImportBridge.WizardInstance;
            if (wizard == null) return;
            _wizard = wizard;
            PackageImportBridge.SetWizardField(wizard, "m_PackagePath", session.PackagePath);
            PackageImportBridge.SetWizardField(wizard, "m_PackageIconPath", session.PackageIconPath);
            PackageImportBridge.SetWizardField(wizard, "m_PackageName", session.PackageName);
            PackageImportBridge.SetWizardField(wizard, "m_InitialImportItems", session.InitialItems);
            PackageImportBridge.SetWizardField(wizard, "m_AssetContentItems", session.AssetContentItems);
            PackageImportBridge.SetWizardField(wizard, "m_ProjectSettingItems", session.ProjectSettingItems);
            PackageImportBridge.SetWizardField(wizard, "m_IsMultiStepWizard", session.IsMultiStep);
            PackageImportBridge.SetWizardField(wizard, "m_IsProjectSettingStep", session.IsProjectSettingStep);
            _items = session.CurrentItems;
        }

        private void SwitchToSession(int index)
        {
            if (index < 0 || index >= _sessions.Count || index == _activeSessionIndex) return;
            CaptureActiveSessionFromWizard();
            _activeSessionIndex = index;
            _selectedNode = null;
            ApplySessionToWizard(_sessions[index]);
            RefreshTabs();
            RefreshFromWizard();
        }

        private void RemoveSession(int index)
        {
            if (index < 0 || index >= _sessions.Count) return;
            if (index == _activeSessionIndex) CaptureActiveSessionFromWizard();
            _sessions.RemoveAt(index);
            if (_sessions.Count == 0)
            {
                CloseWithoutImport();
                return;
            }

            if (_activeSessionIndex >= _sessions.Count) _activeSessionIndex = _sessions.Count - 1;
            else if (index < _activeSessionIndex) _activeSessionIndex--;
            if (index == _activeSessionIndex + 1 || index == _activeSessionIndex)
            {
                _selectedNode = null;
                ApplySessionToWizard(_sessions[_activeSessionIndex]);
                RefreshFromWizard();
            }

            RefreshTabs();
        }

        private void RefreshTabs()
        {
            if (_tabsBar == null) return;
            _tabsBar.Clear();
            var visible = _sessions.Count > 1;
            _tabsBar.style.display = visible ? DisplayStyle.Flex : DisplayStyle.None;
            if (!visible) return;

            for (var i = 0; i < _sessions.Count; i++)
            {
                var index = i;
                var session = _sessions[i];
                var tab = new VisualElement();
                tab.AddToClassList("yky-package-import__tab");
                if (i == _activeSessionIndex) tab.AddToClassList("yky-package-import__tab--active");
                var name = string.IsNullOrEmpty(session.PackageName)
                    ? "Package " + (i + 1)
                    : session.PackageName;
                var label = new Button(() => SwitchToSession(index))
                {
                    text = name,
                    tooltip = session.PackagePath,
                    enableRichText = false
                };
                label.AddToClassList("yky-package-import__tab-label");
                tab.Add(label);
                var close = new Button(() => RemoveSession(index)) { text = "×", tooltip = "label.package_import_window.close_tab".S() };
                close.AddToClassList("yky-package-import__tab-close");
                tab.Add(close);
                _tabsBar.Add(tab);
            }
        }

        internal static bool TryCloseForWizard(object? wizard)
        {
            var window = _instance;
            if (window == null) return false;

            _instance = null;
            try { window.Close(); }
            catch (Exception) { }
            PackageImportBridge.ClearWizardData(wizard);
            return true;
        }

        internal static void CloseForDisable()
        {
            var window = _instance;
            _instance = null;
            _expectingAdditionalSession = false;
            if (window == null) return;
            var wizard = window._wizard;
            try { window.Close(); }
            catch (Exception) { }
            PackageImportBridge.ClearWizardData(wizard);
        }

        private static Rect CenteredPosition(float width, float height)
        {
            try
            {
                var main = EditorGUIUtility.GetMainWindowPosition();
                if (main.width > 0f && main.height > 0f)
                    return new Rect(main.x + (main.width - width) * 0.5f,
                        main.y + (main.height - height) * 0.5f, width, height);
            }
            catch (Exception)
            {
                // Fall back to a fixed position.
            }

            return new Rect(160f, 120f, width, height);
        }

        private void OnEnable()
        {
            EditorApplication.update += OnEditorUpdate;
            // A domain reload restores open EditorWindows but not the non-serialized wizard/items references.
            // Close such an orphaned window instead of leaving a stale package import dialog on screen.
            EditorApplication.delayCall += CloseIfRestoredWithoutSession;
        }

        private void OnDisable()
        {
            EditorApplication.update -= OnEditorUpdate;
            CancelSecurityScan();
            CancelPreviewIndex();
            CancelPreviewRead();
            CancelMaterialTextureRead();
            if (_instance == this) _instance = null;
            _built = false;
            _treeLineRefreshQueued = false;
            _treeLineStates.Clear();
            _nodesByPath.Clear();
            ReleaseIcon();
            ReleasePreviewResources();
        }

        private void OnEditorUpdate()
        {
            ProcessPendingThumbnails();
        }

        private async UniTask RunSecurityScanAsync(
            string packagePath,
            List<string> itemPaths,
            string? projectRoot,
            CancellationTokenSource cancellation)
        {
            var token = cancellation.Token;
            PackageSecurityScanResult result;
            try
            {
                result = await Util.RunOnBackgroundThread(
                    () => PackageImportSecurityScanner.Scan(packagePath, itemPaths, token, projectRoot), token);
            }
            catch (OperationCanceledException)
            {
                ReleaseSecurityScan(cancellation);
                return;
            }
            catch (Exception exception)
            {
                result = new PackageSecurityScanResult { Error = exception.Message };
                result.Findings.Add(new PackageSecurityFinding(
                    PackageSecuritySeverity.Warning, "scan.failed", "Scanner",
                    "label.package_import_security.scan_failed_title",
                    "label.package_import_security.scan_failed_desc", string.Empty, 0, exception.Message));
            }

            if (!CompleteSecurityScan(cancellation) || result.Cancelled) return;
            ApplySecurityResult(result);
        }

        private void ReleaseSecurityScan(CancellationTokenSource cancellation)
        {
            if (!ReferenceEquals(_scanCancellation, cancellation)) return;
            _scanCancellation = null;
            _scanInProgress = false;
            cancellation.Dispose();
        }

        private bool CompleteSecurityScan(CancellationTokenSource cancellation)
        {
            if (!ReferenceEquals(_scanCancellation, cancellation) || cancellation.IsCancellationRequested)
                return false;
            _scanCancellation = null;
            _scanInProgress = false;
            cancellation.Dispose();
            return this != null && _built;
        }

        private async UniTask RunPreviewIndexAsync(string packagePath, CancellationTokenSource cancellation)
        {
            var token = cancellation.Token;
            PackagePreviewIndex index;
            try
            {
                index = await Util.RunOnBackgroundThread(
                    () => PackagePreviewIndexLoader.Load(packagePath, token), token);
            }
            catch (OperationCanceledException)
            {
                ReleasePreviewIndex(cancellation);
                return;
            }
            catch (Exception exception)
            {
                index = new PackagePreviewIndex { Error = exception.Message };
            }

            if (!CompletePreviewIndex(cancellation) || index.Cancelled) return;
            _previewIndex = index;
            ClearThumbnailCache();
            _treeList?.RefreshItems();
            if (_selectedNode != null && _selectedNode.Item != null)
                ShowNodePreview(_selectedNode);
        }

        private void ReleasePreviewIndex(CancellationTokenSource cancellation)
        {
            if (!ReferenceEquals(_previewIndexCancellation, cancellation)) return;
            _previewIndexCancellation = null;
            _previewIndexInProgress = false;
            cancellation.Dispose();
        }

        private bool CompletePreviewIndex(CancellationTokenSource cancellation)
        {
            if (!ReferenceEquals(_previewIndexCancellation, cancellation) || cancellation.IsCancellationRequested)
                return false;
            _previewIndexCancellation = null;
            _previewIndexInProgress = false;
            cancellation.Dispose();
            return this != null && _built;
        }

        private async UniTask RunPreviewReadAsync(
            string packagePath,
            string path,
            CancellationTokenSource cancellation)
        {
            var token = cancellation.Token;
            PreviewReadResult result;
            try
            {
                result = await Util.RunOnBackgroundThread(() =>
                {
                    PackageArchiveReader.TryReadEntry(packagePath, path, 32 * 1024 * 1024, token, out var entry,
                        out var error);
                    return new PreviewReadResult
                    {
                        Path = path,
                        Entry = entry,
                        Found = entry != null,
                        Error = error
                    };
                }, token);
            }
            catch (OperationCanceledException)
            {
                ReleasePreviewRead(cancellation);
                return;
            }
            catch (Exception exception)
            {
                result = new PreviewReadResult { Path = path, Error = exception.Message };
            }

            if (!CompletePreviewRead(cancellation)) return;

            var selected = _selectedNode;
            if (selected == null || selected.IsFolder) return;
            if (!string.Equals(PackageArchiveReader.NormalizePath(selected.DestinationPath),
                    PackageArchiveReader.NormalizePath(result.Path), StringComparison.OrdinalIgnoreCase))
                return;

            var readError = string.IsNullOrEmpty(result.Error) ? string.Empty : result.Error.S();
            if (!result.Found || result.Entry == null)
            {
                var cachedPreview = _previewIndex?.FindPreview(selected.DestinationPath);
                if (cachedPreview != null)
                {
                    ShowPreview(selected, null, cachedPreview, false, readError);
                    return;
                }
                ShowMessagePreview(string.IsNullOrEmpty(readError)
                    ? "label.package_import_window.preview_not_found".S()
                    : readError, GetFallbackIcon(selected.DestinationPath));
                return;
            }

            var entryPreview = result.Entry.Preview ??
                               _previewIndex?.FindPreview(selected.DestinationPath);
            ShowPreview(selected, result.Entry.Asset, entryPreview, result.Entry.AssetTooLarge,
                readError);
        }

        private void ReleasePreviewRead(CancellationTokenSource cancellation)
        {
            if (!ReferenceEquals(_previewReadCancellation, cancellation)) return;
            _previewReadCancellation = null;
            cancellation.Dispose();
        }

        private bool CompletePreviewRead(CancellationTokenSource cancellation)
        {
            if (!ReferenceEquals(_previewReadCancellation, cancellation) || cancellation.IsCancellationRequested)
                return false;
            _previewReadCancellation = null;
            cancellation.Dispose();
            return this != null && _built;
        }

        private async UniTask RunMaterialTextureReadAsync(
            string packagePath,
            string nodePath,
            PackageMaterialInfo material,
            string materialSummary,
            string basePath,
            string emissionPath,
            List<string> targets,
            CancellationTokenSource cancellation)
        {
            var token = cancellation.Token;
            MaterialTextureReadResult result;
            try
            {
                result = await Util.RunOnBackgroundThread(() =>
                {
                    var readResult = new MaterialTextureReadResult
                    {
                        NodePath = nodePath,
                        Material = material,
                        Summary = materialSummary,
                        BasePath = basePath,
                        EmissionPath = emissionPath
                    };
                    try
                    {
                        PackageArchiveReader.TryReadEntries(packagePath, targets, 32 * 1024 * 1024, token,
                            out var entries, out var readError);
                        readResult.Error = readError;
                        foreach (var pair in entries)
                            if (pair.Value.Asset != null) readResult.Assets[pair.Key] = pair.Value.Asset;
                    }
                    catch (Exception exception)
                    {
                        readResult.Error = exception.Message;
                    }
                    return readResult;
                }, token);
            }
            catch (OperationCanceledException)
            {
                ReleaseMaterialTextureRead(cancellation);
                return;
            }
            catch (Exception)
            {
                if (!CompleteMaterialTextureRead(cancellation)) return;
                ShowCachedMaterialFallback();
                return;
            }

            if (!CompleteMaterialTextureRead(cancellation)) return;

            var selected = _selectedNode;
            if (selected == null || selected.IsFolder || result.Material == null) return;
            if (!string.Equals(PackageArchiveReader.NormalizePath(selected.DestinationPath),
                    PackageArchiveReader.NormalizePath(result.NodePath), StringComparison.OrdinalIgnoreCase))
                return;

            result.Assets.TryGetValue(PackageArchiveReader.NormalizePath(result.BasePath), out var baseBytes);
            result.Assets.TryGetValue(PackageArchiveReader.NormalizePath(result.EmissionPath), out var emissionBytes);
            var baseTexture = DecodeMaterialTexture(result.BasePath, baseBytes, true);
            var emissionTexture = DecodeMaterialTexture(result.EmissionPath, emissionBytes, true);
            PresentMaterialPreview(result.Material, result.Summary, baseTexture, emissionTexture,
                _previewIndex?.FindPreview(selected.DestinationPath));
        }

        private void ShowCachedMaterialFallback()
        {
            var current = _selectedNode;
            if (current == null || current.IsFolder) return;
            var cachedAsset = _previewIndex?.FindAsset(current.DestinationPath);
            var cachedPreview = _previewIndex?.FindPreview(current.DestinationPath);
            if (cachedAsset != null &&
                PackageMaterialParser.TryParse(cachedAsset, out var material, out var summary) &&
                material != null)
                PresentMaterialPreview(material, summary, null, null, cachedPreview);
            else if (cachedPreview != null &&
                     PackageImageLoader.TryDecode(cachedPreview, out var fallbackTexture, out _, out _, out _) &&
                     fallbackTexture != null)
                ShowTexturePreview(fallbackTexture, "label.package_import_window.material_preview_image".S());
        }

        private void ReleaseMaterialTextureRead(CancellationTokenSource cancellation)
        {
            if (!ReferenceEquals(_materialTextureReadCancellation, cancellation)) return;
            _materialTextureReadCancellation = null;
            cancellation.Dispose();
        }

        private bool CompleteMaterialTextureRead(CancellationTokenSource cancellation)
        {
            if (!ReferenceEquals(_materialTextureReadCancellation, cancellation) ||
                cancellation.IsCancellationRequested)
                return false;
            _materialTextureReadCancellation = null;
            cancellation.Dispose();
            return this != null && _built;
        }

        private void CancelMaterialTextureRead()
        {
            try { _materialTextureReadCancellation?.Cancel(); }
            catch (Exception) { }
            _materialTextureReadCancellation?.Dispose();
            _materialTextureReadCancellation = null;
        }

        private void CreateGUI()
        {
            rootVisualElement.Clear();
            if (uxml == null)
            {
                rootVisualElement.Add(new Label("PackageImportWindow.uxml"));
                return;
            }

            var tree = uxml!.CloneTree();
            tree.style.flexGrow = 1f;
            tree.UILocalize(false);
            YkyTheme.Apply(tree);
            rootVisualElement.Add(tree);
            _tree = tree;

            _tabsBar = tree.Q<VisualElement>("packageTabs");
            _packageIcon = tree.Q<Image>("packageIcon");
            _packageNameLabel = tree.Q<Label>("packageName");
            if (_packageNameLabel != null) _packageNameLabel.enableRichText = false;
            _stepSubtitleLabel = tree.Q<Label>("stepSubtitle");
            if (_stepSubtitleLabel != null) _stepSubtitleLabel.enableRichText = false;
            _stepLabel = tree.Q<Label>("stepLabel");
            if (_stepLabel != null) _stepLabel.enableRichText = false;
            _importContent = tree.Q<VisualElement>("importContent");
            _nothingPanel = tree.Q<VisualElement>("nothingPanel");

            _securitySummary = tree.Q<Label>("securitySummary");
            if (_securitySummary != null) _securitySummary.enableRichText = false;
            _securityDetail = tree.Q<Label>("securityDetail");
            if (_securityDetail != null) _securityDetail.enableRichText = false;
            _unsafeOverrideToggle = tree.Q<Toggle>("unsafeOverrideToggle");
            if (_unsafeOverrideToggle != null)
            {
                _unsafeOverrideToggle.SetValueWithoutNotify(false);
                _unsafeOverrideToggle.RegisterValueChangedCallback(_ => UpdateImportButtons());
            }
            _securityList = tree.Q<ListView>("securityList");
            if (_securityList != null)
            {
                _securityList.fixedItemHeight = 46f;
                _securityList.virtualizationMethod = CollectionVirtualizationMethod.FixedHeight;
                _securityList.showAlternatingRowBackgrounds = AlternatingRowBackground.None;
                _securityList.selectionType = SelectionType.None;
                _securityList.makeItem = CreateSecurityRow;
                _securityList.bindItem = BindSecurityRow;
            }

            _previewTitle = tree.Q<Label>("previewTitle");
            if (_previewTitle != null) _previewTitle.enableRichText = false;
            _previewMeta = tree.Q<Label>("previewMeta");
            if (_previewMeta != null) _previewMeta.enableRichText = false;
            _previewHost = tree.Q<VisualElement>("previewHost");

            var treeHost = tree.Q<VisualElement>("treeHost");
            if (treeHost != null)
            {
                _treeList = new TreeView((int)RowHeight, CreateRow, BindRow)
                {
                    name = "treeList", selectionType = SelectionType.None, focusable = true
                };
                _treeList.AddToClassList("yky-package-import__tree");
                _treeList.style.flexGrow = 1f;
                _treeList.style.flexShrink = 1f;
                _treeList.style.minHeight = 0f;
                _treeList.showAlternatingRowBackgrounds = AlternatingRowBackground.None;
                _treeList.RegisterCallback<PointerDownEvent>(_ => ScheduleTreeLineRefresh(), TrickleDown.TrickleDown);
                _treeList.RegisterCallback<KeyDownEvent>(_ => ScheduleTreeLineRefresh(), TrickleDown.TrickleDown);
                _treeList.RegisterCallback<GeometryChangedEvent>(_ => ScheduleTreeLineRefresh());
                treeHost.Add(_treeList);
            }

            _allButton = tree.Q<Button>("allButton");
            if (_allButton != null) _allButton.clicked += () => SetAllEnabled(StateAll);
            _noneButton = tree.Q<Button>("noneButton");
            if (_noneButton != null) _noneButton.clicked += () => SetAllEnabled(StateNone);

            _cancelButton = tree.Q<Button>("cancelButton");
            if (_cancelButton != null) _cancelButton.clicked += () => PackageImportBridge.CancelImport(_wizard);
            _backButton = tree.Q<Button>("backButton");
            if (_backButton != null)
                _backButton.clicked += () => PackageImportBridge.DoPreviousStep(_wizard, _items);
            _importButton = tree.Q<Button>("importButton");
            if (_importButton != null)
                _importButton.clicked += HandleImportClicked;
            _okButton = tree.Q<Button>("okButton");
            if (_okButton != null) _okButton.clicked += CloseWithoutImport;

            _built = true;
            RefreshFromWizard();
            if (_wizard == null || _items == null) CloseIfRestoredWithoutSession();
            rootVisualElement.schedule.Execute(() => _treeList?.Focus()).StartingIn(0);
        }

        private bool IsMultiStep => PackageImportBridge.GetWizardBool(_wizard, "m_IsMultiStepWizard");

        private bool IsProjectSettingStep => PackageImportBridge.GetWizardBool(_wizard, "m_IsProjectSettingStep");

        private bool HasImportableItems()
        {
            if (_items is not IList items || items.Count == 0) return false;
            foreach (var item in items)
            {
                if (item == null) continue;
                if (PackageImportBridge.GetItemBool(item, "isFolder")) continue;
                if (PackageImportBridge.GetItemBool(item, "assetChanged")) return true;
            }

            return false;
        }

        private void RefreshFromWizard()
        {
            if (!_built || _tree == null) return;

            RefreshTabs();
            ResetPreviewSelection();

            var packageName = PackageImportBridge.GetWizardString(_wizard, "m_PackageName");
            if (_packageNameLabel != null) _packageNameLabel.text = packageName;
            UpdateIcon(PackageImportBridge.GetWizardString(_wizard, "m_PackageIconPath"));

            var multi = IsMultiStep;
            var projectStep = IsProjectSettingStep;
            if (_stepSubtitleLabel != null)
            {
                _stepSubtitleLabel.text = multi
                    ? (projectStep
                        ? "label.package_import_window.import_settings_overrides".S()
                        : "label.package_import_window.import_content".S())
                    : string.Empty;
                _stepSubtitleLabel.style.display = multi ? DisplayStyle.Flex : DisplayStyle.None;
            }
            if (_stepLabel != null)
            {
                _stepLabel.text = multi
                    ? (projectStep
                        ? "label.package_import_window.step_2_of_2".S()
                        : "label.package_import_window.step_1_of_2".S())
                    : string.Empty;
                _stepLabel.style.display = multi ? DisplayStyle.Flex : DisplayStyle.None;
            }

            StartOrRefreshSecurityScan();

            var importable = HasImportableItems();
            if (_importContent != null)
                _importContent.style.display = importable ? DisplayStyle.Flex : DisplayStyle.None;
            if (_nothingPanel != null)
                _nothingPanel.style.display = importable ? DisplayStyle.None : DisplayStyle.Flex;
            if (_cancelButton != null)
                _cancelButton.style.display = importable ? DisplayStyle.Flex : DisplayStyle.None;
            if (_okButton != null)
                _okButton.style.display = importable ? DisplayStyle.None : DisplayStyle.Flex;
            if (_allButton != null) _allButton.SetEnabled(importable);
            if (_noneButton != null) _noneButton.SetEnabled(importable);

            if (!importable)
            {
                if (_backButton != null) _backButton.style.display = DisplayStyle.None;
                if (_importButton != null) _importButton.style.display = DisplayStyle.None;
                _treeList?.SetRootItems(new List<TreeViewItemData<PackageImportNode>>());
                _root.Children.Clear();
                _folders.Clear();
                _nodesByPath.Clear();
                _visibleRows.Clear();
                return;
            }

            if (_backButton != null)
                _backButton.style.display = multi && projectStep ? DisplayStyle.Flex : DisplayStyle.None;
            if (_importButton != null)
            {
                _importButton.style.display = DisplayStyle.Flex;
                _importButton.text = (multi && !projectStep
                    ? "label.package_import_window.next"
                    : "label.package_import_window.import").S();
            }

            BuildTree();
            RefreshTreeSource();
            if (_rawScanResult != null)
                RebuildSecurityFindingsFromRawResult();
            UpdateImportButtons();
        }

        private void UpdateIcon(string iconPath)
        {
            if (_packageIcon == null) return;
            if (string.Equals(iconPath, _loadedIconPath, StringComparison.Ordinal) && _loadedIcon != null) return;

            ReleaseIcon();
            _loadedIconPath = iconPath ?? string.Empty;
            if (string.IsNullOrEmpty(iconPath) || !File.Exists(iconPath))
            {
                _packageIcon.style.display = DisplayStyle.None;
                return;
            }

            var texture = new Texture2D(2, 2, TextureFormat.RGBA32, false);
            try
            {
                if (texture.LoadImage(File.ReadAllBytes(iconPath)))
                {
                    _loadedIcon = texture;
                    _packageIcon.image = texture;
                    _packageIcon.scaleMode = ScaleMode.ScaleToFit;
                    _packageIcon.style.display = DisplayStyle.Flex;
                    return;
                }
            }
            catch (Exception)
            {
                // Fall back to hiding the icon.
            }

            DestroyImmediate(texture);
            _packageIcon.style.display = DisplayStyle.None;
        }

        private void ReleaseIcon()
        {
            if (_loadedIcon != null)
            {
                try { DestroyImmediate(_loadedIcon); }
                catch (Exception) { }
                _loadedIcon = null;
            }
            if (_packageIcon != null) _packageIcon.image = null;
        }

        private void CloseWithoutImport()
        {
            CancelSecurityScan();
            PackageImportBridge.ClearWizardData(_wizard);
            Close();
        }

        private void CloseIfRestoredWithoutSession()
        {
            if (this == null) return;
            if (_wizard != null && _items != null) return;

            if (_instance == this) _instance = null;
            try { Close(); }
            catch (Exception) { }
            if (_instance == null) PackageImportBridge.ClearWizardData(PackageImportBridge.WizardInstance);
        }

        private void HandleImportClicked()
        {
            var wizard = _wizard;
            var items = _items;
            if (wizard == null || items == null) return;

            // Next/Back update the same window through ShowImportWindow. Only the final Import starts the
            // native package import, which can compile imported C# scripts and trigger a domain reload.
            if (IsMultiStep && !IsProjectSettingStep)
            {
                PackageImportBridge.DoNextStep(wizard, items);
                return;
            }

            // Close before the native import so the restored window cannot stay open across the domain reload.
            // Do not clear the wizard data yet: FinishImport still reads the package name and item lists from it.
            var pendingPaths = new List<string>();
            if (_sessions.Count > 1)
            {
                for (var i = 0; i < _sessions.Count; i++)
                {
                    if (i == _activeSessionIndex) continue;
                    var path = _sessions[i].PackagePath;
                    if (!string.IsNullOrEmpty(path) && File.Exists(path)) pendingPaths.Add(path);
                }
                if (pendingPaths.Count > 0)
                    EditorPrefs.SetString(PendingPackagesPrefsKey, string.Join("\n", pendingPaths));
            }

            var window = _instance;
            _instance = null;
            _sessions.Clear();
            _activeSessionIndex = -1;
            if (window != null)
            {
                try { window.Close(); }
                catch (Exception) { }
            }

            try
            {
                PackageImportBridge.DoNextStep(wizard, items);
            }
            finally
            {
                PackageImportBridge.ClearWizardData(wizard);
                if (pendingPaths.Count > 0) EditorApplication.delayCall += ReopenPendingPackages;
            }
        }

        [InitializeOnLoadMethod]
        private static void SchedulePendingPackagesAfterLoad()
        {
            if (!string.IsNullOrEmpty(EditorPrefs.GetString(PendingPackagesPrefsKey, string.Empty)))
                EditorApplication.delayCall += ReopenPendingPackages;
        }

        private static void ReopenPendingPackages()
        {
            var raw = EditorPrefs.GetString(PendingPackagesPrefsKey, string.Empty);
            if (string.IsNullOrEmpty(raw)) return;
            EditorPrefs.DeleteKey(PendingPackagesPrefsKey);
            foreach (var path in raw.Split(new[] { '\n' }, StringSplitOptions.RemoveEmptyEntries))
            {
                if (!File.Exists(path)) continue;
                try { AssetDatabase.ImportPackage(path, true); }
                catch (Exception exception)
                {
                    Utils.LogWarning(nameof(PackageImportWindow),
                        $"Could not reopen pending package '{path}': {exception.Message}");
                }
            }
        }

        // ---------- security scan ----------

        private void StartOrRefreshSecurityScan()
        {
            if (_securitySummary == null) return;

            var packagePath = PackageImportBridge.GetWizardString(_wizard, "m_PackagePath");
            var itemPaths = CollectSecurityItemPaths();
            var signature = packagePath + "\n" + string.Join("\n", itemPaths);
            if (signature == _scanSignature && (_scanInProgress || _scanResult != null))
            {
                StartOrRefreshPreviewIndex(packagePath, signature);
                RefreshSecurityUi();
                return;
            }

            CancelSecurityScan();
            _scanSignature = signature;
            _rawScanResult = null;
            _scanResult = null;
            _securityFindings.Clear();
            _findingsByPath.Clear();

            var projectRoot = Path.GetDirectoryName(Application.dataPath);
            PackageSecurityRules.PrepareDirectory(projectRoot);
            var cancellation = new CancellationTokenSource();
            _scanCancellation = cancellation;
            _scanInProgress = true;
            StartOrRefreshPreviewIndex(packagePath, signature);
            RefreshSecurityUi();
            RunSecurityScanAsync(packagePath, itemPaths, projectRoot, cancellation).Forget();
        }

        private void StartOrRefreshPreviewIndex(string packagePath, string signature)
        {
            if (signature == _previewIndexSignature && (_previewIndex != null || _previewIndexInProgress))
                return;
            CancelPreviewIndex();
            _previewIndexSignature = signature;
            _previewIndex = null;
            ClearThumbnailCache();
            var cancellation = new CancellationTokenSource();
            _previewIndexCancellation = cancellation;
            _previewIndexInProgress = true;
            RunPreviewIndexAsync(packagePath, cancellation).Forget();
        }

        private void CancelPreviewIndex()
        {
            try { _previewIndexCancellation?.Cancel(); }
            catch (Exception) { }
            _previewIndexCancellation?.Dispose();
            _previewIndexCancellation = null;
            _previewIndexInProgress = false;
            _previewIndexSignature = string.Empty;
        }

        private void CancelPreviewRead()
        {
            try { _previewReadCancellation?.Cancel(); }
            catch (Exception) { }
            _previewReadCancellation?.Dispose();
            _previewReadCancellation = null;
        }

        private void CancelSecurityScan()
        {
            try { _scanCancellation?.Cancel(); }
            catch (Exception) { }
            _scanCancellation?.Dispose();
            _scanCancellation = null;
            _scanInProgress = false;
            _scanSignature = string.Empty;
        }

        private List<string> CollectSecurityItemPaths()
        {
            var paths = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            void AddItems(object? items)
            {
                if (items is not IEnumerable enumerable) return;
                foreach (var raw in enumerable)
                {
                    if (raw == null) continue;
                    if (PackageImportBridge.GetItemBool(raw, "isFolder")) continue;
                    var path = PackageImportBridge.GetItemString(raw, "destinationAssetPath");
                    if (!string.IsNullOrWhiteSpace(path)) paths.Add(NormalizeSecurityPath(path));
                }
            }

            AddItems(_items);
            AddItems(PackageImportBridge.GetWizardItems(_wizard, "m_InitialImportItems"));
            AddItems(PackageImportBridge.GetWizardItems(_wizard, "m_AssetContentItems"));
            AddItems(PackageImportBridge.GetWizardItems(_wizard, "m_ProjectSettingItems"));

            var result = paths.ToList();
            result.Sort(StringComparer.OrdinalIgnoreCase);
            return result;
        }

        private void ApplySecurityResult(PackageSecurityScanResult result)
        {
            if (result.Cancelled) return;
            _rawScanResult = result;
            _findingsByPath.Clear();
            foreach (var finding in result.Findings)
            {
                var key = NormalizeSecurityPath(finding.FilePath);
                if (key.Length == 0) continue;
                if (!_findingsByPath.TryGetValue(key, out var list))
                {
                    list = new List<PackageSecurityFinding>();
                    _findingsByPath[key] = list;
                }
                list.Add(finding);
            }

            RefreshNodeRisk(_root);
            RebuildSecurityFindingsFromRawResult();
            _treeList?.RefreshItems();
        }

        private void RebuildSecurityFindingsFromRawResult()
        {
            var raw = _rawScanResult;
            if (raw == null) return;

            var effective = new PackageSecurityScanResult
            {
                ContentRead = raw.ContentRead,
                ScannedFileCount = raw.ScannedFileCount,
                ScannedTextCount = raw.ScannedTextCount,
                ScannedBinaryCount = raw.ScannedBinaryCount,
                Error = raw.Error
            };
            var selectionStates = BuildSecuritySelectionStates();
            foreach (var finding in raw.Findings)
                if (IsSecurityFindingIncluded(finding, selectionStates))
                    effective.Findings.Add(finding);

            _scanResult = effective;
            _securityFindings.Clear();
            foreach (var finding in effective.Findings)
                _securityFindings.Add(finding);

            if (_securityList != null)
            {
                _securityList.itemsSource = new List<PackageSecurityFinding>(_securityFindings);
                _securityList.Rebuild();
            }

            RefreshSecurityUi();
        }

        private Dictionary<string, int> BuildSecuritySelectionStates()
        {
            var states = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
            void AddItems(object? items)
            {
                if (items is not IEnumerable enumerable) return;
                foreach (var raw in enumerable)
                {
                    if (raw == null) continue;
                    if (PackageImportBridge.GetItemBool(raw, "isFolder")) continue;
                    var path = NormalizeSecurityPath(
                        PackageImportBridge.GetItemString(raw, "destinationAssetPath"));
                    if (path.Length == 0) continue;
                    states[path] = PackageImportBridge.GetItemInt(raw, "enabledStatus");
                }
            }

            AddItems(PackageImportBridge.GetWizardItems(_wizard, "m_InitialImportItems"));
            AddItems(PackageImportBridge.GetWizardItems(_wizard, "m_AssetContentItems"));
            AddItems(PackageImportBridge.GetWizardItems(_wizard, "m_ProjectSettingItems"));
            AddItems(_items);
            foreach (var pair in _nodesByPath)
                if (!pair.Value.IsFolder) states[pair.Key] = pair.Value.State;
            return states;
        }

        private static bool IsGlobalSecurityFinding(PackageSecurityFinding finding)
        {
            return string.Equals(finding.RuleId, "scan.archive-unavailable", StringComparison.Ordinal) ||
                   string.Equals(finding.RuleId, "scan.failed", StringComparison.Ordinal);
        }

        private static bool IsSecurityFindingIncluded(PackageSecurityFinding finding,
            Dictionary<string, int> selectionStates)
        {
            if (IsGlobalSecurityFinding(finding)) return true;
            var key = NormalizeSecurityPath(finding.FilePath);
            if (key.Length == 0) return true;
            return selectionStates.TryGetValue(key, out var state) && state == StateAll;
        }

        private void RefreshSecurityForSelection()
        {
            if (_rawScanResult == null) return;
            RebuildSecurityFindingsFromRawResult();
        }

        private void RefreshSecurityUi()
        {
            if (_securitySummary == null) return;
            _securitySummary.RemoveFromClassList("yky-package-import__security-summary--safe");
            _securitySummary.RemoveFromClassList("yky-package-import__security-summary--warning");
            _securitySummary.RemoveFromClassList("yky-package-import__security-summary--high");
            _securitySummary.RemoveFromClassList("yky-package-import__security-summary--critical");

            if (_scanInProgress)
            {
                _securitySummary.text = "label.package_import_security.summary_scanning".S();
                _securitySummary.AddToClassList("yky-package-import__security-summary--warning");
                if (_securityDetail != null)
                    _securityDetail.text = "label.package_import_security.summary_scanning_detail".S();
                SetSecurityListVisible(false);
                SetOverrideVisible(false);
                UpdateImportButtons();
                return;
            }

            if (_scanResult == null)
            {
                _securitySummary.text = "label.package_import_security.summary_waiting".S();
                if (_securityDetail != null) _securityDetail.text = string.Empty;
                SetSecurityListVisible(false);
                SetOverrideVisible(false);
                UpdateImportButtons();
                return;
            }

            var result = _scanResult;
            var critical = result.CountOf(PackageSecuritySeverity.Critical);
            var high = result.CountOf(PackageSecuritySeverity.High);
            var warning = result.CountOf(PackageSecuritySeverity.Warning);
            if (!result.HasFindings)
            {
                _securitySummary.text = "label.package_import_security.summary_safe".S();
                _securitySummary.AddToClassList("yky-package-import__security-summary--safe");
                if (_securityDetail != null)
                    _securityDetail.text = "label.package_import_security.detail_safe".Sf(
                        result.ScannedFileCount, result.ScannedTextCount, result.ScannedBinaryCount);
                SetSecurityListVisible(false);
                SetOverrideVisible(false);
                UpdateImportButtons();
                return;
            }

            _securitySummary.text = "label.package_import_security.summary_counts".Sf(critical, high, warning);
            _securitySummary.AddToClassList(result.HighestSeverity >= PackageSecuritySeverity.Critical
                ? "yky-package-import__security-summary--critical"
                : result.HighestSeverity >= PackageSecuritySeverity.High
                    ? "yky-package-import__security-summary--high"
                    : "yky-package-import__security-summary--warning");
            if (_securityDetail != null)
            {
                var files = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                foreach (var finding in result.Findings)
                    if (!string.IsNullOrEmpty(finding.FilePath)) files.Add(finding.FilePath);
                var detail = "label.package_import_security.detail_found".Sf(result.Findings.Count, files.Count);
                if (!result.ContentRead)
                    detail += " " + "label.package_import_security.detail_not_fully_read".S();
                _securityDetail.text = detail;
            }
            SetSecurityListVisible(true);
            SetOverrideVisible(result.IsBlocking);
            UpdateImportButtons();
        }

        private void SetSecurityListVisible(bool visible)
        {
            if (_securityList == null) return;
            _securityList.style.display = visible ? DisplayStyle.Flex : DisplayStyle.None;
        }

        private void SetOverrideVisible(bool visible)
        {
            if (_unsafeOverrideToggle == null) return;
            _unsafeOverrideToggle.style.display = visible ? DisplayStyle.Flex : DisplayStyle.None;
            if (!visible) _unsafeOverrideToggle.SetValueWithoutNotify(false);
        }

        private void UpdateImportButtons()
        {
            if (_importButton == null) return;
            var scanPending = _scanInProgress || (_scanResult == null && HasImportableItems());
            var blocked = scanPending ||
                          (_scanResult != null && _scanResult.IsBlocking &&
                           !(_unsafeOverrideToggle?.value ?? false));
            _importButton.SetEnabled(!blocked);
        }

        private VisualElement CreateSecurityRow()
        {
            var row = new VisualElement { focusable = true };
            row.AddToClassList("yky-package-import__security-row");
            row.RegisterCallback<PointerDownEvent>(evt =>
            {
                if (evt.button != 0) return;
                if (row.userData is not PackageSecurityFinding finding) return;
                RevealSecurityFinding(finding);
                PackageSecurityFindingPopup.Show(this, finding, row.worldBound);
                evt.StopPropagation();
            });
            row.RegisterCallback<KeyDownEvent>(evt =>
            {
                if (evt.keyCode != KeyCode.Return && evt.keyCode != KeyCode.KeypadEnter && evt.keyCode != KeyCode.Space)
                    return;
                if (row.userData is not PackageSecurityFinding finding) return;
                RevealSecurityFinding(finding);
                PackageSecurityFindingPopup.Show(this, finding, row.worldBound);
                evt.StopPropagation();
                evt.PreventDefault();
            });
            return row;
        }

        private void BindSecurityRow(VisualElement element, int index)
        {
            element.Clear();
            if (index < 0 || index >= _securityFindings.Count)
            {
                element.userData = null;
                element.EnableInClassList("yky-package-import__security-row--clickable", false);
                return;
            }
            var finding = _securityFindings[index];
            element.userData = finding;
            element.EnableInClassList("yky-package-import__security-row--clickable", true);
            var top = new VisualElement();
            top.AddToClassList("yky-package-import__security-row-top");
            var severity = new Label(finding.SeverityLabel.S())
            {
                enableRichText = false
            };
            severity.AddToClassList("yky-package-import__severity");
            if (finding.Severity == PackageSecuritySeverity.Critical)
                severity.AddToClassList("yky-package-import__severity--critical");
            else if (finding.Severity == PackageSecuritySeverity.High)
                severity.AddToClassList("yky-package-import__severity--high");
            else if (finding.Severity == PackageSecuritySeverity.Warning)
                severity.AddToClassList("yky-package-import__severity--warning");
            top.Add(severity);

            var rule = new Label(finding.Title.S())
            {
                enableRichText = false
            };
            rule.AddToClassList("yky-package-import__security-rule");
            top.Add(rule);

            var location = new Label(finding.Location)
            {
                enableRichText = false
            };
            location.AddToClassList("yky-package-import__security-location");
            top.Add(location);
            element.Add(top);

            var detail = finding.Description.S();
            if (!string.IsNullOrEmpty(finding.Evidence))
            {
                var evidence = finding.Evidence;
                if (finding.RuleId == "scan.archive-unavailable" || finding.RuleId == "scan.failed")
                    evidence = evidence.S();
                detail += "  |  " + evidence;
            }
            var detailLabel = new Label(PackagePreviewText.SanitizeForLabel(detail))
            {
                enableRichText = false
            };
            detailLabel.AddToClassList("yky-package-import__security-detail-text");
            element.Add(detailLabel);
        }

        private static string NormalizeSecurityPath(string path)
        {
            return PackageArchiveReader.NormalizePath(path);
        }

        private PackageSecuritySeverity? RefreshNodeRisk(PackageImportNode node)
        {
            PackageSecuritySeverity? highest = null;
            if (node.Item != null)
            {
                var key = NormalizeSecurityPath(node.DestinationPath);
                if (key.Length > 0 && _findingsByPath.TryGetValue(key, out var findings))
                {
                    foreach (var finding in findings)
                        if (!highest.HasValue || finding.Severity > highest.Value)
                            highest = finding.Severity;
                }
            }

            foreach (var child in node.Children)
            {
                var childRisk = RefreshNodeRisk(child);
                if (childRisk.HasValue && (!highest.HasValue || childRisk.Value > highest.Value))
                    highest = childRisk;
            }

            node.Risk = highest;
            return highest;
        }

        // ---------- tree model ----------

        private void BuildTree()
        {
            _root.Children.Clear();
            _folders.Clear();
            _nodesByPath.Clear();
            _root.State = StateAll;
            _root.Expanded = true;

            if (_items is not IEnumerable enumerable) return;
            foreach (var raw in enumerable)
            {
                if (raw == null) continue;
                var destination = PackageImportBridge.GetItemString(raw, "destinationAssetPath");
                if (PackageImportBridge.HasInvalidCharInFilePath(destination)) continue;

                var path = destination.Replace('\\', '/');
                var displayName = Path.GetFileName(path);
                if (string.IsNullOrEmpty(displayName)) displayName = path;
                var directory = Path.GetDirectoryName(path)?.Replace('\\', '/') ?? string.Empty;
                var parent = EnsureFolderPath(directory);
                var node = new PackageImportNode(raw, displayName, path, parent, parent.Depth + 1);
                parent.Children.Add(node);
                if (node.IsFolder) _folders[path] = node;
                var normalizedPath = NormalizeSecurityPath(path);
                if (normalizedPath.Length > 0) _nodesByPath[normalizedPath] = node;
            }

            var nextTreeId = 0;
            AssignTreeIds(_root, ref nextTreeId);
            ComputeFolderStates();
            RefreshNodeRisk(_root);
        }

        private PackageImportNode EnsureFolderPath(string folderPath)
        {
            if (string.IsNullOrEmpty(folderPath)) return _root;

            var parts = folderPath.Split('/');
            var current = _root;
            var path = string.Empty;
            for (var i = 0; i < parts.Length; i++)
            {
                var part = parts[i];
                if (string.IsNullOrEmpty(part)) continue;
                path = path.Length == 0 ? part : path + "/" + part;
                if (i == 0 && path == "Assets") continue;
                if (_folders.TryGetValue(path, out var existing))
                {
                    current = existing;
                    continue;
                }

                var folder = new PackageImportNode(null, part, path, current, current.Depth + 1);
                current.Children.Add(folder);
                _folders[path] = folder;
                var normalizedFolderPath = NormalizeSecurityPath(path);
                if (normalizedFolderPath.Length > 0) _nodesByPath[normalizedFolderPath] = folder;
                current = folder;
            }

            return current;
        }

        private void ComputeFolderStates()
        {
            foreach (var child in _root.Children) ComputeNodeState(child);
        }

        private static int ComputeNodeState(PackageImportNode node)
        {
            if (!node.IsFolder) return node.State;

            foreach (var child in node.Children) ComputeNodeState(child);
            var state = GetFolderState(node);
            if (!node.ProjectAsset)
            {
                node.State = state;
                if (node.Item != null) PackageImportBridge.SetItemEnabledStatus(node.Item, state);
            }

            return node.State;
        }

        private static int GetFolderState(PackageImportNode folder)
        {
            if (folder.Children.Count == 0) return StateNone;

            var state = StateDisabled;
            var hasConsidered = false;
            foreach (var child in folder.Children)
            {
                if (!ShouldConsiderForEnabledCheck(child)) continue;
                if (!hasConsidered)
                {
                    state = child.State;
                    hasConsidered = true;
                }
                else if (state != child.State)
                {
                    return StateMixed;
                }
            }

            return hasConsidered ? state : StateDisabled;
        }

        private static bool ShouldConsiderForEnabledCheck(PackageImportNode node)
        {
            if (node.Item == null) return true;
            if (node.State == StateDisabled) return false;
            if (node.ProjectAsset) return false;
            if (!node.IsFolder && !node.AssetChanged) return false;
            return true;
        }

        private void SetAllEnabled(int state)
        {
            foreach (var child in _root.Children) child.SetState(state, true);
            ComputeFolderStates();
            RefreshRowsOnly();
            RefreshSecurityForSelection();
        }

        private void SetNodeState(PackageImportNode node, int state)
        {
            node.SetState(state, node.IsFolder);
            ComputeFolderStates();
            RefreshRowsOnly();
            RefreshSecurityForSelection();
        }

        private PackageImportNode? FindImportNode(string path)
        {
            var normalized = NormalizeSecurityPath(path);
            if (normalized.Length == 0) return null;
            return _nodesByPath.TryGetValue(normalized, out var node) ? node : null;
        }

        private bool RevealSecurityFinding(PackageSecurityFinding finding)
        {
            if (finding == null || _treeList == null) return false;
            var node = FindImportNode(finding.FilePath);
            if (node == null) return false;
            for (var parent = node.Parent; parent != null && !ReferenceEquals(parent, _root);
                 parent = parent.Parent)
            {
                if (!_treeList.IsExpanded(parent.TreeId)) _treeList.ExpandItem(parent.TreeId, false);
            }

            SelectNode(node);
            ScrollToImportNode(node);
            return true;
        }

        private void ScrollToImportNode(PackageImportNode node)
        {
            if (_treeList == null || node == null) return;
            void ScrollNow()
            {
                if (_treeList == null) return;
                var index = _treeList.viewController?.GetIndexForId(node.TreeId) ?? -1;
                if (index >= 0) _treeList.ScrollToItem(index);
            }

            ScrollNow();
            _treeList.schedule.Execute(ScrollNow).StartingIn(0);
        }

        private static VisualElement? FindTreeItemContainer(VisualElement? element)
        {
            for (var current = element; current != null; current = current.parent)
            {
                if (current.ClassListContains("unity-tree-view__item")) return current;
            }

            return null;
        }

        private static bool HasNextSibling(PackageImportNode node)
        {
            var parent = node.Parent;
            if (parent == null) return false;
            var index = parent.Children.IndexOf(node);
            return index >= 0 && index < parent.Children.Count - 1;
        }

        private void ConfigureImportTreeLine(VisualElement row, PackageImportNode node)
        {
            if (row == null || node == null) return;
            var item = FindTreeItemContainer(row);
            if (item == null) return;
            if (!_treeLineStates.TryGetValue(item, out var state))
            {
                state = new ImportTreeLineState(item);
                _treeLineStates[item] = state;
                item.generateVisualContent += state.Draw;
            }

            state.Row = row;
            var depth = node.Depth;
            if (!PackageImportWizardPatches.PackageImportTreeLines || depth < 1)
            {
                state.Clear();
                return;
            }

            var hasChildren = node.Children.Count > 0;
            var expanded = hasChildren && _treeList != null && _treeList.IsExpanded(node.TreeId);
            var deepestSiblingDepth = -1;
            if (!expanded)
            {
                var chain = new List<PackageImportNode>();
                for (var current = node; current != null && !ReferenceEquals(current, _root);
                     current = current.Parent)
                    chain.Add(current);
                chain.Reverse();
                for (var index = 1; index < chain.Count; index++)
                {
                    if (HasNextSibling(chain[index])) deepestSiblingDepth = index;
                }
            }

            var fullUpToLevel = expanded ? depth - 1 : deepestSiblingDepth - 1;
            var branchEnd = hasChildren ? 15f * depth + 2f : 15f * depth + 16f;
            state.Configure(depth, fullUpToLevel, branchEnd);
        }

        private void ScheduleTreeLineRefresh()
        {
            if (_treeLineRefreshQueued || this == null) return;
            _treeLineRefreshQueued = true;
            rootVisualElement.schedule.Execute(() =>
            {
                _treeLineRefreshQueued = false;
                RefreshVisibleTreeLines();
            }).StartingIn(0);
        }

        private void RefreshVisibleTreeLines()
        {
            if (_treeList == null) return;
            foreach (var row in _treeList.Query<VisualElement>(className: "yky-package-import__row").ToList())
            {
                if (row.userData is PackageImportNode node) ConfigureImportTreeLine(row, node);
            }
        }

        internal static void RefreshTreeLinePreference()
        {
            var window = _instance;
            if (window == null) return;
            window.RefreshVisibleTreeLines();
        }

        private void RefreshTreeSource()
        {
            if (_treeList == null) return;
            _treeList.SetRootItems(BuildTreeData(_root.Children));
            _treeList.ExpandAll();
            ScheduleTreeLineRefresh();
        }

        private static List<TreeViewItemData<PackageImportNode>> BuildTreeData(
            IEnumerable<PackageImportNode> nodes)
        {
            var result = new List<TreeViewItemData<PackageImportNode>>();
            foreach (var node in nodes)
            {
                var children = BuildTreeData(node.Children);
                result.Add(new TreeViewItemData<PackageImportNode>(node.TreeId, node, children));
            }
            return result;
        }

        private static void AssignTreeIds(PackageImportNode node, ref int nextId)
        {
            node.TreeId = nextId++;
            foreach (var child in node.Children) AssignTreeIds(child, ref nextId);
        }

        private void RefreshRowsOnly()
        {
            _treeList?.RefreshItems();
        }

        // ---------- rows ----------

        private VisualElement CreateRow()
        {
            var row = new VisualElement();
            row.AddToClassList("yky-package-import__row");
            row.RegisterCallback<PointerDownEvent>(evt =>
            {
                if (evt.button != 0) return;
                if (row.userData is PackageImportNode node) SelectNode(node);
            }, TrickleDown.TrickleDown);
            return row;
        }

        private void BindRow(VisualElement element, int index)
        {
            element.Clear();
            if (_treeList == null || index < 0) return;
            var node = _treeList.GetItemDataForIndex<PackageImportNode>(index);
            if (node == null) return;
            element.userData = node;
            var selected = ReferenceEquals(node, _selectedNode);
            element.EnableInClassList("yky-package-import__row--selected", selected);
            var itemContainer = FindTreeItemContainer(element);
            if (itemContainer != null)
                itemContainer.EnableInClassList("yky-package-import__item--selected", selected);
            element.tooltip = node.DestinationPath;

            if (node.IsTogglable)
            {
                var toggle = new Toggle
                {
                    value = node.State > StateNone,
                    showMixedValue = node.State == StateMixed
                };
                toggle.AddToClassList("yky-package-import__toggle");
                toggle.SetEnabled(!node.ProjectAsset && !(node.IsFolder && node.State == StateDisabled));
                toggle.RegisterValueChangedCallback(evt =>
                    SetNodeState(node, evt.newValue ? StateAll : StateNone));
                element.Add(toggle);
            }
            else
            {
                var spacer = new VisualElement();
                spacer.AddToClassList("yky-package-import__toggle-spacer");
                element.Add(spacer);
            }

            var icon = new Image
            {
                image = GetNodeIconTexture(node),
                scaleMode = ScaleMode.ScaleToFit
            };
            icon.AddToClassList("yky-package-import__item-icon");
            element.Add(icon);

            var label = new Label(node.DisplayName)
            {
                enableRichText = false
            };
            label.AddToClassList("yky-package-import__item-name");
            if (node.IsFolder) label.AddToClassList("yky-package-import__item-name--folder");
            if (node.State == StateDisabled) label.AddToClassList("yky-package-import__item-name--disabled");
            element.Add(label);

            AddNodeBadges(element, node);
            AddSecurityBadge(element, node);
            ConfigureImportTreeLine(element, node);
        }

        private static void AddSecurityBadge(VisualElement row, PackageImportNode node)
        {
            if (!node.Risk.HasValue || node.Risk.Value < PackageSecuritySeverity.Warning) return;
            var high = node.Risk.Value >= PackageSecuritySeverity.High;
            var badge = new Label((high
                    ? "label.package_import_window.badge_risk"
                    : "label.package_import_window.badge_warn").S())
            {
                tooltip = (high
                    ? "label.package_import_window.badge_risk_tooltip"
                    : "label.package_import_window.badge_warn_tooltip").S()
            };
            badge.AddToClassList("yky-package-import__badge");
            badge.AddToClassList(high ? "yky-package-import__badge--risk" : "yky-package-import__badge--warning");
            row.Add(badge);
        }

        private void AddNodeBadges(VisualElement row, PackageImportNode node)
        {
            if (node.Item == null || node.ProjectAsset) return;

            if (node.PathConflict)
            {
                AddBadge(row, "!", "label.package_import_window.badge_path_conflict_tooltip".S(), "warning");
            }
            else if (!string.IsNullOrEmpty(node.ExistingAssetPath) &&
                     !string.Equals(node.ExistingAssetPath, node.DestinationPath, StringComparison.Ordinal))
            {
                AddBadge(row, "!",
                    "label.package_import_window.badge_same_guid_tooltip".Sf(node.ExistingAssetPath),
                    "warning");
            }

            if (!node.Exists && !node.PathConflict)
            {
                AddBadge(row, "label.package_import_window.badge_new".S(),
                    "label.package_import_window.badge_new_tooltip".S(), "new");
            }
            else if ((node.Exists || node.PathConflict) && node.AssetChanged)
            {
                if (IsProjectSettingStep)
                    AddBadge(row, "label.package_import_window.badge_override".S(),
                        "label.package_import_window.badge_override_tooltip".S(), "override");
                else
                    AddBadge(row, "label.package_import_window.badge_changed".S(),
                        "label.package_import_window.badge_changed_tooltip".S(), "changed");
            }
        }

        private static void AddBadge(VisualElement row, string text, string tooltip, string kind)
        {
            var badge = new Label(text)
            {
                tooltip = tooltip,
                enableRichText = false
            };
            badge.AddToClassList("yky-package-import__badge");
            badge.AddToClassList("yky-package-import__badge--" + kind);
            row.Add(badge);
        }

        // ---------- icons ----------

        private static readonly Dictionary<string, Texture2D?> TypeIconCache = new(StringComparer.Ordinal);

        private static Texture2D? GetNamedIcon(string name)
        {
            if (BuiltinIconCache.TryGetValue(name, out var cached)) return cached;
            Texture2D? icon = null;
            try { icon = EditorGUIUtility.IconContent(name)?.image as Texture2D; }
            catch (Exception) { }
            BuiltinIconCache[name] = icon;
            return icon;
        }

        private static Texture2D? GetTypeIcon(Type type)
        {
            var key = type.FullName ?? type.Name;
            if (TypeIconCache.TryGetValue(key, out var cached)) return cached;
            Texture2D? icon = null;
            try { icon = EditorGUIUtility.ObjectContent(null, type)?.image as Texture2D; }
            catch (Exception) { }
            if (icon == null) icon = GetNamedIcon("DefaultAsset Icon");
            TypeIconCache[key] = icon;
            return icon;
        }

        private static Texture2D? GetFallbackIcon(string path)
        {
            var extension = PackagePreviewFileTypes.GetExtension(path);
            if (PackagePreviewFileTypes.IsModelExtension(extension)) return GetTypeIcon(typeof(Mesh));
            if (PackagePreviewFileTypes.IsPrefabExtension(extension)) return GetTypeIcon(typeof(GameObject));
            if (PackagePreviewFileTypes.IsMaterialExtension(extension)) return GetTypeIcon(typeof(Material));
            if (PackagePreviewFileTypes.IsImageExtension(extension)) return GetTypeIcon(typeof(Texture2D));
            return extension switch
            {
                ".cs" or ".csx" => GetTypeIcon(typeof(MonoScript)),
                ".shader" or ".cginc" or ".hlsl" or ".compute" => GetTypeIcon(typeof(Shader)),
                ".txt" or ".json" or ".xml" or ".yaml" or ".yml" or ".md" or ".uss" or ".uxml" or ".asmdef"
                    or ".asmref" or ".csv" or ".log" or ".svg" => GetTypeIcon(typeof(TextAsset)),
                ".anim" or ".controller" or ".overridecontroller" or ".mask" or ".playable" =>
                    GetTypeIcon(typeof(AnimationClip)),
                ".wav" or ".mp3" or ".ogg" or ".aif" or ".aiff" or ".flac" => GetTypeIcon(typeof(AudioClip)),
                ".ttf" or ".otf" => GetTypeIcon(typeof(Font)),
                ".unity" => GetTypeIcon(typeof(SceneAsset)),
                ".asset" => GetTypeIcon(typeof(ScriptableObject)),
                ".tga" or ".psd" or ".exr" or ".hdr" or ".tif" or ".tiff" => GetTypeIcon(typeof(Texture2D)),
                _ => GetNamedIcon("DefaultAsset Icon")
            };
        }

        private Texture2D? GetNodeIconTexture(PackageImportNode node)
        {
            if (node.IsFolder) return GetNamedIcon("Folder Icon");
            var path = PackageArchiveReader.NormalizePath(node.DestinationPath);
            if (_thumbnailCache.TryGetValue(path, out var cached)) return cached;
            if (_thumbnailFailures.Contains(path)) return GetFallbackIcon(node.DestinationPath);

            var extension = PackagePreviewFileTypes.GetExtension(path);
            if (_previewIndex != null)
            {
                var hasThumbnailSource = PackagePreviewFileTypes.IsImageExtension(extension)
                    ? _previewIndex.FindAsset(path) != null || _previewIndex.FindPreview(path) != null
                    : _previewIndex.FindPreview(path) != null;
                if (hasThumbnailSource)
                {
                    // Decoding images into row thumbnails is comparatively expensive, so do it one at a time from
                    // OnEditorUpdate instead of blocking the row bind for every visible asset at once.
                    QueueThumbnail(path);
                    return GetFallbackIcon(node.DestinationPath);
                }
            }

            try
            {
                if (AssetDatabase.GetCachedIcon(node.DestinationPath) is Texture2D existing) return existing;
            }
            catch (Exception)
            {
                // Fall back to the type icon.
            }

            return GetFallbackIcon(node.DestinationPath);
        }

        private void QueueThumbnail(string path)
        {
            if (_thumbnailFailures.Contains(path) || _thumbnailCache.ContainsKey(path)) return;
            if (_pendingThumbnailSet.Add(path)) _pendingThumbnailPaths.Enqueue(path);
        }

        private void ProcessPendingThumbnails()
        {
            if (!_built || _previewIndex == null || _pendingThumbnailPaths.Count == 0) return;
            var now = EditorApplication.timeSinceStartup;
            if (now < _nextThumbnailProcessTime) return;
            _nextThumbnailProcessTime = now + 0.02;

            var index = _previewIndex;
            var processed = 0;
            var changed = false;
            while (_pendingThumbnailPaths.Count > 0 && processed < 2)
            {
                var path = _pendingThumbnailPaths.Dequeue();
                _pendingThumbnailSet.Remove(path);
                if (_thumbnailCache.ContainsKey(path) || _thumbnailFailures.Contains(path)) continue;

                var extension = PackagePreviewFileTypes.GetExtension(path);
                byte[]? source;
                if (PackagePreviewFileTypes.IsImageExtension(extension))
                {
                    source = index.FindAsset(path);
                    if (source == null) source = index.FindPreview(path);
                }
                else
                {
                    source = index.FindPreview(path);
                }

                processed++;
                if (source == null) continue;
                if (PackageImageLoader.TryCreateThumbnail(source, 24, out var thumbnail, out _) &&
                    thumbnail != null)
                {
                    _thumbnailCache[path] = thumbnail;
                    changed = true;
                }
                else
                {
                    _thumbnailFailures.Add(path);
                }
            }

            if (changed) _treeList?.RefreshItems();
        }

        // ---------- preview ----------

        private void ResetPreviewSelection()
        {
            CancelPreviewRead();
            CancelMaterialTextureRead();
            _selectedNode = null;
            ClearPreviewTexture();
            if (_previewTitle != null) _previewTitle.text = "label.package_import_window.preview_title".S();
            if (_previewMeta != null) _previewMeta.text = string.Empty;
            if (_previewHost == null) return;
            _previewHost.Clear();
            var placeholder = new Label("label.package_import_window.preview_placeholder".S());
            placeholder.AddToClassList("yky-hint");
            placeholder.AddToClassList("yky-package-import__preview-placeholder");
            _previewHost.Add(placeholder);
        }

        private void SelectNode(PackageImportNode node)
        {
            if (node == null) return;
            _treeList?.Focus();
            if (ReferenceEquals(node, _selectedNode)) return;
            _selectedNode = node;
            _treeList?.RefreshItems();
            ShowNodePreview(node);
        }

        private void ShowNodePreview(PackageImportNode node)
        {
            CancelPreviewRead();
            CancelMaterialTextureRead();
            ClearPreviewTexture();
            if (_previewHost == null) return;
            if (_previewTitle != null) _previewTitle.text = node.DisplayName;

            if (node.IsFolder)
            {
                if (_previewMeta != null) _previewMeta.text = "label.package_import_window.folder".S();
                ShowMessagePreview("label.package_import_window.folder_preview".Sf(
                    node.DestinationPath, node.Children.Count), GetNamedIcon("Folder Icon"));
                return;
            }

            var path = node.DestinationPath;
            var extension = PackagePreviewFileTypes.GetExtension(path);
            if (_previewMeta != null)
                _previewMeta.text = string.IsNullOrEmpty(extension)
                    ? "label.package_import_window.file".S()
                    : extension;

            var asset = _previewIndex?.FindAsset(path);
            var preview = _previewIndex?.FindPreview(path);
            var needsAsset = PackagePreviewFileTypes.IsModelExtension(extension) ||
                             PackagePreviewFileTypes.IsMaterialExtension(extension) ||
                             PackagePreviewFileTypes.IsTextExtension(extension);
            if (asset != null || (preview != null && !needsAsset))
            {
                ShowPreview(node, asset, preview, false, null);
                return;
            }

            var packagePath = PackageImportBridge.GetWizardString(_wizard, "m_PackagePath");
            if (string.IsNullOrEmpty(packagePath))
            {
                if (preview != null)
                {
                    ShowPreview(node, asset, preview, false, null);
                    return;
                }
                ShowMessagePreview("label.package_import_window.archive_path_unavailable".S(), GetFallbackIcon(path));
                return;
            }

            _previewHost.Clear();
            var loading = new Label("label.package_import_window.loading_preview".S());
            loading.AddToClassList("yky-hint");
            loading.AddToClassList("yky-package-import__preview-placeholder");
            _previewHost.Add(loading);

            var cancellation = new CancellationTokenSource();
            _previewReadCancellation = cancellation;
            RunPreviewReadAsync(packagePath, path, cancellation).Forget();
        }

        private void ShowPreview(PackageImportNode node, byte[]? asset, byte[]? preview, bool assetTooLarge,
            string? error)
        {
            CancelPreviewRead();
            CancelMaterialTextureRead();
            ClearPreviewTexture();
            if (_previewHost == null) return;
            _previewHost.Clear();

            var path = node.DestinationPath;
            var extension = PackagePreviewFileTypes.GetExtension(path);
            if (_previewTitle != null) _previewTitle.text = node.DisplayName;
            if (_previewMeta != null)
            {
                var size = asset?.Length ?? preview?.Length ?? 0;
                _previewMeta.text = (extension.Length > 0
                                        ? extension
                                        : "label.package_import_window.file".S()) +
                                    (size > 0 ? " • " + PackagePreviewText.FormatBytes(size) : string.Empty);
            }

            if (PackagePreviewFileTypes.IsImageExtension(extension))
            {
                var imageError = string.Empty;
                if (!assetTooLarge && asset != null &&
                    PackageImageLoader.TryDecode(asset, out var texture, out var width, out var height,
                        out imageError) && texture != null)
                {
                    if (_previewMeta != null)
                        _previewMeta.text = $"{extension} • {width} × {height} • {PackagePreviewText.FormatBytes(asset.Length)}";
                    ShowTexturePreview(texture, string.Empty);
                    return;
                }

                // If the full image cannot be shown (too large, missing or undecodable), fall back to the small
                // preview.png Unity bundled, which is decoded with the same dimension and pixel limits.
                if (preview != null &&
                    PackageImageLoader.TryDecode(preview, out var bundledTexture, out var previewWidth,
                        out var previewHeight, out _) && bundledTexture != null)
                {
                    if (_previewMeta != null)
                        _previewMeta.text += " • " +
                                             "label.package_import_window.meta_preview_size".Sf(previewWidth,
                                                 previewHeight);
                    ShowTexturePreview(bundledTexture,
                        (assetTooLarge || asset == null
                            ? "label.package_import_window.bundled_image_unavailable"
                            : "label.package_import_window.bundled_image_undecodable").S());
                    return;
                }

                if (assetTooLarge)
                {
                    ShowMessagePreview("label.package_import_window.image_too_large".S(), GetFallbackIcon(path));
                    return;
                }
                if (asset == null)
                {
                    ShowMessagePreview(string.IsNullOrEmpty(error)
                            ? "label.package_import_window.image_unavailable".S()
                            : error!,
                        GetFallbackIcon(path));
                    return;
                }
                var imageFailure = !string.IsNullOrEmpty(imageError)
                    ? imageError
                    : "label.package_import_window.image_decode_failed".S();
                ShowMessagePreview(imageFailure, GetFallbackIcon(path));
                return;
            }

            if (PackagePreviewFileTypes.IsModelExtension(extension))
            {
                if (assetTooLarge)
                {
                    if (TryShowBundledPreview(preview,
                            "label.package_import_window.bundled_model_preview_too_large".S()))
                        return;
                    ShowMessagePreview("label.package_import_window.model_too_large".S(), GetFallbackIcon(path));
                    return;
                }

                var modelError = string.Empty;
                if (asset != null && PackageModelParser.TryParse(asset, extension, out var model, out modelError) &&
                    model != null)
                {
                    ShowModelPreview(model);
                    return;
                }

                if (asset != null)
                {
                    var fallbackNote = string.IsNullOrEmpty(modelError)
                        ? "label.package_import_window.bundled_model_preview".S()
                        : "label.package_import_window.bundled_model_preview_with_reason".Sf(modelError);
                    if (TryShowBundledPreview(preview, fallbackNote)) return;
                    ShowMessagePreview(string.IsNullOrEmpty(modelError)
                        ? "label.package_import_window.model_no_preview".S()
                        : modelError, GetFallbackIcon(path));
                    return;
                }

                if (TryShowBundledPreview(preview, "label.package_import_window.bundled_model_preview".S()))
                    return;
                ShowMessagePreview(string.IsNullOrEmpty(error)
                        ? "label.package_import_window.model_unavailable".S()
                        : error!,
                    GetFallbackIcon(path));
                return;
            }

            if (PackagePreviewFileTypes.IsMaterialExtension(extension))
            {
                if (asset != null &&
                    PackageMaterialParser.TryParse(asset, out var material, out var materialSummary) &&
                    material != null)
                {
                    var basePath = _previewIndex?.FindPathByGuid(material.BaseTextureGuid) ?? string.Empty;
                    var emissionPath = _previewIndex?.FindPathByGuid(material.EmissionTextureGuid) ?? string.Empty;
                    var materialBaseTexture = ResolveCachedMaterialTexture(basePath, out var baseNeedsRead);
                    var materialEmissionTexture = ResolveCachedMaterialTexture(emissionPath, out var emissionNeedsRead);
                    if (baseNeedsRead || emissionNeedsRead)
                    {
                        var packagePath = PackageImportBridge.GetWizardString(_wizard, "m_PackagePath");
                        var targets = new List<string>();
                        if (baseNeedsRead && !string.IsNullOrEmpty(basePath)) targets.Add(basePath);
                        if (emissionNeedsRead && !string.IsNullOrEmpty(emissionPath)) targets.Add(emissionPath);
                        if (!string.IsNullOrEmpty(packagePath) && targets.Count > 0)
                        {
                            _previewHost.Clear();
                            var loading = new Label("label.package_import_window.loading_preview".S());
                            loading.AddToClassList("yky-hint");
                            loading.AddToClassList("yky-package-import__preview-placeholder");
                            _previewHost.Add(loading);
                            var cancellation = new CancellationTokenSource();
                            _materialTextureReadCancellation = cancellation;
                            RunMaterialTextureReadAsync(packagePath, path, material, materialSummary, basePath,
                                emissionPath, targets, cancellation).Forget();
                            return;
                        }
                    }
                    PresentMaterialPreview(material, materialSummary, materialBaseTexture, materialEmissionTexture,
                        preview);
                    return;
                }
                if (preview != null &&
                    PackageImageLoader.TryDecode(preview, out var previewTexture, out _, out _, out _) &&
                    previewTexture != null)
                {
                    ShowTexturePreview(previewTexture, "label.package_import_window.material_preview_image".S());
                    return;
                }
                ShowMessagePreview(string.IsNullOrEmpty(error)
                        ? "label.package_import_window.material_no_preview".S()
                        : error!,
                    GetFallbackIcon(path));
                return;
            }

            if (PackagePreviewFileTypes.IsPrefabExtension(extension))
            {
                var summary = asset != null
                    ? PackagePreviewRenderers.SummarizePrefab(asset)
                    : string.IsNullOrEmpty(error) ? "label.package_import_window.prefab_unavailable".S() : error!;
                if (preview != null &&
                    PackageImageLoader.TryDecode(preview, out var previewTexture, out _, out _, out _) &&
                    previewTexture != null)
                {
                    ShowTexturePreview(previewTexture, summary);
                    return;
                }
                ShowMessagePreview(summary, GetFallbackIcon(path));
                return;
            }

            if (PackagePreviewFileTypes.IsTextExtension(extension))
            {
                if (assetTooLarge)
                {
                    ShowMessagePreview("label.package_import_window.text_too_large".S(), GetFallbackIcon(path));
                    return;
                }
                if (asset == null)
                {
                    ShowMessagePreview(string.IsNullOrEmpty(error)
                            ? "label.package_import_window.text_unavailable".S()
                            : error!,
                        GetFallbackIcon(path));
                    return;
                }
                var text = PackagePreviewText.DecodeAll(asset, out var binary);
                if (binary)
                {
                    ShowMessagePreview("label.package_import_window.text_binary".S(), GetFallbackIcon(path));
                    return;
                }
                ShowTextPreview(text, extension);
                return;
            }

            if (preview != null &&
                PackageImageLoader.TryDecode(preview, out var fallbackTexture, out _, out _, out _) &&
                fallbackTexture != null)
            {
                ShowTexturePreview(fallbackTexture, "label.package_import_window.asset_preview_image".S());
                return;
            }
            if (asset != null)
            {
                var text = PackagePreviewText.DecodeAll(asset, out var binary);
                if (!binary && !string.IsNullOrWhiteSpace(text))
                {
                    ShowTextPreview(text, extension);
                    return;
                }
            }

            ShowMessagePreview("label.package_import_window.no_preview_for_type".S(), GetFallbackIcon(path));
        }

        private bool TryShowBundledPreview(byte[]? preview, string info)
        {
            if (preview == null) return false;
            if (!PackageImageLoader.TryDecode(preview, out var texture, out var width, out var height, out _) ||
                texture == null) return false;
            if (_previewMeta != null)
                _previewMeta.text += " • " + "label.package_import_window.meta_preview_size".Sf(width, height);
            ShowTexturePreview(texture, info);
            return true;
        }

        private void ShowModelPreview(PackageModelMesh mesh)
        {
            if (_previewHost == null) return;
            _previewHost.Clear();
            _modelYaw = PackageModelView.DefaultYaw;
            _modelPitch = PackageModelView.DefaultPitch;

            var view = new PackageModelView(mesh);
            view.Render(_modelYaw, _modelPitch);
            _modelView = view;
            _previewTexture = view.Texture;

            var container = new VisualElement();
            container.AddToClassList("yky-package-import__model-preview");
            container.pickingMode = PickingMode.Position;
            var image = new Image
            {
                image = view.Texture,
                scaleMode = ScaleMode.ScaleToFit
            };
            image.AddToClassList("yky-package-import__preview-image");
            image.pickingMode = PickingMode.Position;
            container.Add(image);
            _previewHost.Add(container);

            var lastPointer = Vector2.zero;
            void Redraw()
            {
                if (!ReferenceEquals(_modelView, view)) return;
                view.Render(_modelYaw, _modelPitch);
                image.MarkDirtyRepaint();
            }

            container.RegisterCallback<PointerDownEvent>(evt =>
            {
                if (evt.button != 0 || !ReferenceEquals(_modelView, view)) return;
                if (evt.clickCount == 2)
                {
                    _modelYaw = PackageModelView.DefaultYaw;
                    _modelPitch = PackageModelView.DefaultPitch;
                    Redraw();
                    evt.StopPropagation();
                    return;
                }

                lastPointer = new Vector2(evt.position.x, evt.position.y);
                container.CapturePointer(evt.pointerId);
                evt.StopPropagation();
            });
            container.RegisterCallback<PointerMoveEvent>(evt =>
            {
                if (!ReferenceEquals(_modelView, view) || !container.HasPointerCapture(evt.pointerId)) return;
                var current = new Vector2(evt.position.x, evt.position.y);
                var delta = current - lastPointer;
                lastPointer = current;
                if (delta.sqrMagnitude <= 0f) return;

                // Match Unity's model preview drag: rotate by 140 degrees across the smaller viewport edge,
                // hold Shift for triple speed, and clamp pitch to [-90, 90] degrees.
                var minSide = Mathf.Min(container.layout.width, container.layout.height);
                if (minSide < 50f) minSide = 50f;
                var degreesPerPixel = 140f / minSide * (evt.shiftKey ? 3f : 1f);
                _modelYaw -= delta.x * degreesPerPixel;
                _modelPitch = Mathf.Clamp(_modelPitch - delta.y * degreesPerPixel, -90f, 90f);
                Redraw();
                evt.StopPropagation();
            });
            container.RegisterCallback<PointerUpEvent>(evt =>
            {
                if (container.HasPointerCapture(evt.pointerId)) container.ReleasePointer(evt.pointerId);
                evt.StopPropagation();
            });
            container.RegisterCallback<PointerCancelEvent>(evt =>
            {
                if (container.HasPointerCapture(evt.pointerId)) container.ReleasePointer(evt.pointerId);
            });

            AddPreviewInfo(mesh.BuildSummary() + "\n" + "label.package_import_window.rotate_hint".S());
        }

        private PackageMaterialTexture? ResolveCachedMaterialTexture(string path, out bool needsRead)
        {
            needsRead = false;
            if (string.IsNullOrEmpty(path)) return null;
            if (_materialTextureCache.TryGetValue(path, out var cached)) return cached;
            if (_materialTextureFailures.Contains(path)) return null;
            var bytes = _previewIndex?.FindAsset(path);
            if (bytes == null)
            {
                needsRead = true;
                return null;
            }
            return DecodeMaterialTexture(path, bytes, true);
        }

        private PackageMaterialTexture? DecodeMaterialTexture(string path, byte[]? bytes, bool markFailure)
        {
            if (string.IsNullOrEmpty(path)) return null;
            if (_materialTextureCache.TryGetValue(path, out var cached)) return cached;
            if (_materialTextureFailures.Contains(path)) return null;
            if (bytes == null)
            {
                if (markFailure) _materialTextureFailures.Add(path);
                return null;
            }
            var texture = PackageMaterialTexture.Create(bytes);
            if (texture == null)
            {
                _materialTextureFailures.Add(path);
                return null;
            }
            CacheMaterialTexture(path, texture);
            return texture;
        }

        private void CacheMaterialTexture(string path, PackageMaterialTexture texture)
        {
            if (_materialTextureCache.ContainsKey(path)) return;
            while (_materialTextureCacheOrder.Count >= 8)
            {
                var oldest = _materialTextureCacheOrder[0];
                _materialTextureCacheOrder.RemoveAt(0);
                _materialTextureCache.Remove(oldest);
            }
            _materialTextureCache[path] = texture;
            _materialTextureCacheOrder.Add(path);
        }

        private void PresentMaterialPreview(PackageMaterialInfo material, string summary,
            PackageMaterialTexture? baseTexture, PackageMaterialTexture? emissionTexture, byte[]? preview)
        {
            if (!string.IsNullOrEmpty(material.BaseTextureGuid) && baseTexture == null)
            {
                if (preview != null &&
                    PackageImageLoader.TryDecode(preview, out var fallbackPreviewTexture, out _, out _, out _) &&
                    fallbackPreviewTexture != null)
                {
                    ShowTexturePreview(fallbackPreviewTexture,
                        "label.package_import_window.material_preview_image".S());
                    return;
                }
                summary += "\n" + "label.package_preview.material_texture_unavailable".S();
            }
            ShowMaterialPreview(material, summary, baseTexture, emissionTexture);
        }

        private void ShowMaterialPreview(PackageMaterialInfo material, string summary,
            PackageMaterialTexture? baseTexture, PackageMaterialTexture? emissionTexture)
        {
            if (_previewHost == null) return;
            _previewHost.Clear();
            _materialYaw = PackageMaterialView.DefaultYaw;
            _materialPitch = PackageMaterialView.DefaultPitch;

            var view = new PackageMaterialView(material, baseTexture, emissionTexture);
            view.Render(_materialYaw, _materialPitch);
            _materialView = view;
            _previewTexture = view.Texture;

            var container = new VisualElement();
            container.AddToClassList("yky-package-import__material-preview");
            container.pickingMode = PickingMode.Position;
            var image = new Image
            {
                image = view.Texture,
                scaleMode = ScaleMode.ScaleToFit
            };
            image.AddToClassList("yky-package-import__preview-image");
            image.pickingMode = PickingMode.Position;
            container.Add(image);
            _previewHost.Add(container);

            var lastPointer = Vector2.zero;
            void Redraw()
            {
                if (!ReferenceEquals(_materialView, view)) return;
                view.Render(_materialYaw, _materialPitch);
                image.MarkDirtyRepaint();
            }

            container.RegisterCallback<PointerDownEvent>(evt =>
            {
                if (evt.button != 0 || !ReferenceEquals(_materialView, view)) return;
                if (evt.clickCount == 2)
                {
                    _materialYaw = PackageMaterialView.DefaultYaw;
                    _materialPitch = PackageMaterialView.DefaultPitch;
                    Redraw();
                    evt.StopPropagation();
                    return;
                }

                lastPointer = new Vector2(evt.position.x, evt.position.y);
                container.CapturePointer(evt.pointerId);
                evt.StopPropagation();
            });
            container.RegisterCallback<PointerMoveEvent>(evt =>
            {
                if (!ReferenceEquals(_materialView, view) || !container.HasPointerCapture(evt.pointerId)) return;
                var current = new Vector2(evt.position.x, evt.position.y);
                var delta = current - lastPointer;
                lastPointer = current;
                if (delta.sqrMagnitude <= 0f) return;

                var minSide = Mathf.Min(container.layout.width, container.layout.height);
                if (minSide < 50f) minSide = 50f;
                var degreesPerPixel = 140f / minSide * (evt.shiftKey ? 3f : 1f);
                _materialYaw += delta.x * degreesPerPixel;
                _materialPitch = Mathf.Clamp(_materialPitch + delta.y * degreesPerPixel, -85f, 85f);
                Redraw();
                evt.StopPropagation();
            });
            container.RegisterCallback<PointerUpEvent>(evt =>
            {
                if (container.HasPointerCapture(evt.pointerId)) container.ReleasePointer(evt.pointerId);
                evt.StopPropagation();
            });
            container.RegisterCallback<PointerCancelEvent>(evt =>
            {
                if (container.HasPointerCapture(evt.pointerId)) container.ReleasePointer(evt.pointerId);
            });

            AddPreviewInfo(summary + "\n" + "label.package_import_window.material_preview_hint".S());
        }

        private void AddPreviewInfo(string info)
        {
            if (_previewHost == null || string.IsNullOrEmpty(info)) return;
            var label = new Label(PackagePreviewText.SanitizeForLabel(info))
            {
                enableRichText = false,
                parseEscapeSequences = false
            };
            label.AddToClassList("yky-package-import__preview-info");
            _previewHost.Add(label);
        }

        private void ShowTexturePreview(Texture2D texture, string info)
        {
            if (_previewHost == null)
            {
                DestroyImmediate(texture);
                return;
            }
            _previewHost.Clear();
            var image = new Image
            {
                image = texture,
                scaleMode = ScaleMode.ScaleToFit
            };
            image.AddToClassList("yky-package-import__preview-image");
            _previewHost.Add(image);
            AddPreviewInfo(info);
            _previewTexture = texture;
        }

        private void ShowTextPreview(string text, string extension)
        {
            if (_previewHost == null) return;
            var chunks = PackagePreviewText.SplitChunks(text, PackagePreviewText.MaxPreviewChars);
            var totalLines = 1;
            for (var i = 0; i < text.Length; i++)
                if (text[i] == '\n') totalLines++;
            var gutterWidth = PackagePreviewText.EstimateGutterWidth(totalLines, false);
            _previewHost.Clear();
            var list = new ListView
            {
                virtualizationMethod = CollectionVirtualizationMethod.DynamicHeight,
                selectionType = SelectionType.None,
                makeItem = () =>
                {
                    var row = new VisualElement();
                    row.AddToClassList("yky-package-import__preview-text-row");
                    var gutter = new Label
                    {
                        enableRichText = false,
                        pickingMode = PickingMode.Ignore
                    };
                    gutter.AddToClassList("yky-package-import__preview-text-gutter");
                    gutter.style.width = gutterWidth;
                    var code = new Label
                    {
                        enableRichText = false,
                        parseEscapeSequences = false
                    };
                    code.selection.isSelectable = true;
                    code.AddToClassList("yky-package-import__preview-text-code");
                    var measure = new PackagePreviewMeasuredLabel
                    {
                        enableRichText = false,
                        parseEscapeSequences = false,
                        pickingMode = PickingMode.Ignore
                    };
                    measure.AddToClassList("yky-package-import__preview-text-code");
                    measure.AddToClassList("yky-package-import__preview-text-measure");
                    row.Add(gutter);
                    row.Add(code);
                    row.Add(measure);
                    var state = new PreviewTextRowState(gutter, code, measure);
                    row.userData = state;
                    code.RegisterCallback<GeometryChangedEvent>(_ => UpdatePreviewTextGutter(state));
                    return row;
                },
                bindItem = (element, index) =>
                {
                    var state = (PreviewTextRowState)((VisualElement)element).userData;
                    var chunk = chunks[index];
                    var chunkText = text.Substring(chunk.Start, chunk.Length);
                    state.ChunkText = chunkText;
                    state.StartLine = chunk.StartLine;
                    state.Continuation = chunk.Continuation;
                    var highlighted = PackagePreviewSyntaxHighlighter.Highlight(chunkText, extension);
                    state.Code.enableRichText = highlighted != null;
                    state.Code.text = PackagePreviewText.SanitizeForLabel(highlighted ?? chunkText);
                    UpdatePreviewTextGutter(state);
                    state.Code.schedule.Execute(() => UpdatePreviewTextGutter(state));
                }
            };
            list.AddToClassList("yky-package-import__preview-text-list");
            list.itemsSource = chunks;
            _previewHost.Add(list);
        }

        private static void UpdatePreviewTextGutter(PreviewTextRowState state)
        {
            var width = state.Code.layout.width;
            if (float.IsNaN(width) || width <= 0f) return;
            var gutterText = PackagePreviewText.BuildLineNumberGutter(state.ChunkText, state.StartLine,
                state.Continuation, 0, line => state.Measure.CountVisualLines(line, width));
            if (!string.Equals(state.Gutter.text, gutterText, StringComparison.Ordinal))
                state.Gutter.text = gutterText;
        }

        private void ShowMessagePreview(string message, Texture2D? icon)
        {
            if (_previewHost == null) return;
            _previewHost.Clear();
            if (icon != null)
            {
                var iconImage = new Image
                {
                    image = icon,
                    scaleMode = ScaleMode.ScaleToFit
                };
                iconImage.AddToClassList("yky-package-import__preview-large-icon");
                _previewHost.Add(iconImage);
            }
            var scroll = new ScrollView();
            scroll.AddToClassList("yky-package-import__preview-text-scroll");
            var label = new Label(PackagePreviewText.SanitizeForLabel(message))
            {
                enableRichText = false,
                parseEscapeSequences = false
            };
            label.AddToClassList("yky-package-import__preview-text");
            label.style.whiteSpace = WhiteSpace.Normal;
            scroll.Add(label);
            _previewHost.Add(scroll);
        }

        private void ClearPreviewTexture()
        {
            _modelView = null;
            _modelYaw = PackageModelView.DefaultYaw;
            _modelPitch = PackageModelView.DefaultPitch;
            _materialView = null;
            _materialYaw = PackageMaterialView.DefaultYaw;
            _materialPitch = PackageMaterialView.DefaultPitch;
            if (_previewTexture == null) return;
            try { DestroyImmediate(_previewTexture); }
            catch (Exception) { }
            _previewTexture = null;
        }

        private void ClearThumbnailCache()
        {
            foreach (var texture in _thumbnailCache.Values)
            {
                if (texture == null) continue;
                try { DestroyImmediate(texture); }
                catch (Exception) { }
            }
            _thumbnailCache.Clear();
            _thumbnailFailures.Clear();
            _pendingThumbnailPaths.Clear();
            _pendingThumbnailSet.Clear();
        }

        private void ReleasePreviewResources()
        {
            ClearPreviewTexture();
            ClearThumbnailCache();
            _materialTextureCache.Clear();
            _materialTextureCacheOrder.Clear();
            _materialTextureFailures.Clear();
            CancelMaterialTextureRead();
        }

        private sealed class PreviewTextRowState
        {
            internal readonly Label Gutter;
            internal readonly Label Code;
            internal readonly PackagePreviewMeasuredLabel Measure;
            internal string ChunkText = string.Empty;
            internal int StartLine = 1;
            internal bool Continuation;

            internal PreviewTextRowState(Label gutter, Label code, PackagePreviewMeasuredLabel measure)
            {
                Gutter = gutter;
                Code = code;
                Measure = measure;
            }
        }

        private sealed class ImportTreeLineState
        {
            private static readonly Color32 LineTint = new(128, 128, 128, 128);
            private readonly VisualElement _item;
            public VisualElement? Row;
            private int _depth = -1;
            private int _fullUpToLevel = -1;
            private float _branchEnd = -1f;

            public ImportTreeLineState(VisualElement item)
            {
                _item = item;
            }

            public void Configure(int depth, int fullUpToLevel, float branchEnd)
            {
                _depth = depth;
                _fullUpToLevel = fullUpToLevel;
                _branchEnd = branchEnd;
                _item.MarkDirtyRepaint();
            }

            public void Clear()
            {
                _depth = -1;
                _fullUpToLevel = -1;
                _branchEnd = -1f;
                _item.MarkDirtyRepaint();
            }

            public void Draw(MeshGenerationContext context)
            {
                if (_depth < 1 || Row == null || _item.panel == null) return;
                var height = _item.layout.height;
                if (float.IsNaN(height) || height <= 0f) height = Row.layout.height;
                if (float.IsNaN(height) || height <= 0f) height = RowHeight;
                var mid = Mathf.Floor(height * 0.5f);
                var rects = new List<Rect>(8);
                for (var level = 0; level < _depth; level++)
                {
                    AddRect(rects, 8f + 15f * level, 0f, 1f,
                        level <= _fullUpToLevel ? height : mid);
                }

                var parentColumn = 8f + 15f * (_depth - 1);
                var branchEnd = _branchEnd > 0f ? _branchEnd : 15f * _depth - 2f;
                AddRect(rects, parentColumn, mid, Mathf.Max(1f, branchEnd - parentColumn), 1f);
                if (rects.Count == 0) return;

                var vertices = new Vertex[rects.Count * 4];
                var indices = new ushort[rects.Count * 6];
                for (var index = 0; index < rects.Count; index++)
                {
                    var rect = rects[index];
                    var vertex = index * 4;
                    vertices[vertex] = MakeVertex(rect.xMin, rect.yMin);
                    vertices[vertex + 1] = MakeVertex(rect.xMax, rect.yMin);
                    vertices[vertex + 2] = MakeVertex(rect.xMin, rect.yMax);
                    vertices[vertex + 3] = MakeVertex(rect.xMax, rect.yMax);
                    var element = index * 6;
                    var baseIndex = (ushort)vertex;
                    indices[element] = baseIndex;
                    indices[element + 1] = (ushort)(baseIndex + 1);
                    indices[element + 2] = (ushort)(baseIndex + 2);
                    indices[element + 3] = (ushort)(baseIndex + 2);
                    indices[element + 4] = (ushort)(baseIndex + 1);
                    indices[element + 5] = (ushort)(baseIndex + 3);
                }

                var mesh = context.Allocate(vertices.Length, indices.Length);
                mesh.SetAllVertices(vertices);
                mesh.SetAllIndices(indices);
            }

            private static Vertex MakeVertex(float x, float y) => new()
            {
                position = new Vector3(x, y, Vertex.nearZ),
                tint = LineTint
            };

            private static void AddRect(List<Rect> rects, float x, float y, float width, float height)
            {
                if (width <= 0f || height <= 0f) return;
                rects.Add(new Rect(x, y, width, height));
            }
        }

        private sealed class PackageImportNode
        {
            public readonly object? Item;
            public readonly string DisplayName;
            public readonly string DestinationPath;
            public readonly bool IsFolder;
            public readonly bool ProjectAsset;
            public readonly bool AssetChanged;
            public readonly bool Exists;
            public readonly bool PathConflict;
            public readonly string ExistingAssetPath;
            public readonly PackageImportNode? Parent;
            public readonly int Depth;
            public readonly List<PackageImportNode> Children = new();
            public int TreeId;
            public bool Expanded = true;
            public int State;
            public PackageSecuritySeverity? Risk;

            public PackageImportNode(object? item, string displayName, string destinationPath,
                PackageImportNode? parent, int depth)
            {
                Item = item;
                DisplayName = displayName;
                DestinationPath = destinationPath;
                Parent = parent;
                Depth = depth;
                IsFolder = item == null || PackageImportBridge.GetItemBool(item, "isFolder");
                ProjectAsset = item != null && PackageImportBridge.GetItemBool(item, "projectAsset");
                AssetChanged = item != null && PackageImportBridge.GetItemBool(item, "assetChanged");
                Exists = item == null || PackageImportBridge.GetItemBool(item, "exists");
                PathConflict = item != null && PackageImportBridge.GetItemBool(item, "pathConflict");
                ExistingAssetPath = item == null ? string.Empty : PackageImportBridge.GetItemString(item, "existingAssetPath");
                State = item == null ? StateAll : PackageImportBridge.GetItemInt(item, "enabledStatus");
            }

            public bool IsTogglable =>
                !ProjectAsset && (IsFolder || (Item != null && AssetChanged));

            public void SetState(int state, bool recursive)
            {
                if (!ProjectAsset)
                {
                    State = state;
                    if (Item != null) PackageImportBridge.SetItemEnabledStatus(Item, state);
                }

                if (!recursive || !IsFolder) return;
                foreach (var child in Children) child.SetState(state, true);
            }
        }
    }
}
#endif
