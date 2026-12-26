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
    /// <summary>
    ///     Editor window that lists every avatar root registered with <see cref="AvatarUploadSettings" />, filters the list
    ///     by project tags and search text, and starts batch uploads through <see cref="AvatarBatchUploadService" />.
    ///     The layout lives in AvatarBatchUploaderWindow.uxml and is styled by AvatarBatchUploaderWindow.uss on top of the
    ///     shared toolkit theme.
    /// </summary>
    internal sealed partial class AvatarBatchUploaderWindow : EditorWindow
    {
        [SerializeField] private VisualTreeAsset? uxml;

        private const string TitleKey = "label.avatar_uploader.window.title";
        private const string TitleFallback = "Avatar Batch Uploader";
        private const string IconName = "avatar-batch-uploader";
        private const float EntryRowHeight = 60f;
        private const float ResultRowHeight = 40f;
        private const double HeaderPollInterval = 0.35;

        private static readonly AvatarUploadPlatform[] AllPlatforms =
        {
            AvatarUploadPlatform.Windows,
            AvatarUploadPlatform.Android,
            AvatarUploadPlatform.iOS
        };

        private static readonly Color SuccessColor = new(0.40f, 0.82f, 0.52f, 1f);
        private static readonly Color ErrorColor = new(0.97f, 0.36f, 0.36f, 1f);
        private static readonly Color WarningColor = new(0.94f, 0.65f, 0.20f, 1f);
        private static readonly Color MutedColor = new(0.62f, 0.68f, 0.78f, 1f);

        private readonly List<AvatarUploadRegistryEntry> _allEntries = new();
        private readonly List<AvatarUploadRegistryEntry> _filteredEntries = new();
        private readonly HashSet<string> _includedTags = new(StringComparer.OrdinalIgnoreCase);
        private readonly HashSet<string> _excludedTags = new(StringComparer.OrdinalIgnoreCase);
        private readonly List<Button> _tagFilterButtons = new();
        private readonly Dictionary<string, Texture2D?> _thumbnailCache = new(StringComparer.OrdinalIgnoreCase);
        private readonly List<AvatarUploadItemResult> _displayedResults = new();
        private readonly List<PlatformToggle> _platformRows = new();
        private readonly List<Button> _tagDeleteButtons = new();
        private readonly HashSet<string> _deselectedEntryIds = new(StringComparer.Ordinal);

        private AvatarUploadRegistry? _registry;
        private bool _registryLoaded;
        private string _searchQuery = string.Empty;
        private string _selectedEntryId = string.Empty;
        private bool _suppressListEvents;
        private bool _uiBuilt;
        private bool _lastObservedBusy;
        private volatile bool _serviceDirty = true;
        private double _lastSyncTime;
        private double _lastHeaderPollTime;

        private Button? _addSettingsButton;
        private Button? _refreshButton;
        private Label? _loginLabel;
        private Label? _buildTargetLabel;
        private Label? _controlPanelLabel;
        private Label? _warningLabel;
        private VisualElement? _includeTagsRow;
        private VisualElement? _excludeTagsRow;
        private VisualElement? _includeTagChips;
        private VisualElement? _excludeTagChips;
        private Label? _noTagsFilterLabel;
        private ToolbarSearchField? _searchField;
        private TextField? _newTagField;
        private Button? _addTagButton;
        private Button? _exportTagsButton;
        private Button? _importTagsButton;
        private Foldout? _tagManagerFoldout;
        private VisualElement? _tagManagerList;
        private Label? _tagManagerEmptyLabel;
        private Label? _actionStatusLabel;
        private ListView? _entryList;
        private Toggle? _selectAllToggle;
        private Label? _emptyLabel;
        private Label? _listSummaryLabel;
        private Label? _detailNameLabel;
        private Label? _detailMetaLabel;
        private Label? _detailTagsLabel;
        private Image? _detailThumbImage;
        private Label? _detailThumbPlaceholder;
        private Button? _pingButton;
        private Toggle? _continueOnErrorToggle;
        private Toggle? _rollbackToggle;
        private Toggle? _deferRetriesToggle;
        private Toggle? _autoCaptureToggle;
        private IntegerField? _retryField;
        private FloatField? _delayField;
        private Label? _platformHintLabel;
        private Label? _platformSummaryLabel;
        private Button? _startButton;
        private Button? _abortAfterCurrentButton;
        private Button? _abortImmediateButton;
        private VisualElement? _abortButtonsRow;
        private VisualElement? _progressFill;
        private Label? _progressMessageLabel;
        private Label? _progressDetailLabel;
        private Label? _progressCountLabel;
        private ListView? _resultsListView;
        private Label? _resultsEmptyLabel;
        private Label? _resultsSummaryLabel;
        private Button? _copyLogButton;

        private enum ResultKind
        {
            Success,
            Failed,
            Skipped,
            Cancelled
        }

        private sealed class PlatformToggle
        {
            internal PlatformToggle(AvatarUploadPlatform platform, Button button)
            {
                Platform = platform;
                Button = button;
            }

            internal AvatarUploadPlatform Platform { get; }

            internal Button Button { get; }

            internal bool Selected { get; set; }

            internal bool Supported { get; set; }
        }

    }
}
#endif
