#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using io.github.ykysnk.Localization.Editor;
using UnityEditor;
using UnityEngine;
using UnityEngine.UIElements;

namespace io.github.ykysnk.ykyToolkit.Editor
{
    /// <summary>
    ///     Manages the global remote package security rule links and shows which rules are active in the current
    ///     project.
    /// </summary>
    internal sealed class PackageSecurityRulesWindow : EditorWindow
    {
        [SerializeField] private VisualTreeAsset? uxml;

        private static PackageSecurityRulesWindow? _instance;

        private Label? _summaryLabel;
        private TextField? _urlField;
        private Button? _addButton;
        private Label? _remoteStatusLabel;
        private ScrollView? _remoteList;
        private Label? _emptyProjectLabel;
        private ScrollView? _projectList;
        private Label? _projectStatusLabel;
        private bool _built;

        private readonly Dictionary<string, PendingDownload> _pendingDownloads = new(StringComparer.Ordinal);
        private readonly Dictionary<string, string> _remoteMessages = new(StringComparer.Ordinal);

        private sealed class PendingDownload
        {
            internal readonly CancellationTokenSource Cancellation;
            internal readonly Task<string> Task;

            internal PendingDownload(Task<string> task, CancellationTokenSource cancellation)
            {
                Task = task;
                Cancellation = cancellation;
            }
        }

        [MenuItem("Tools/YKYToolkit/Package Security Rules", false, Util.Three)]
        internal static void Open()
        {
            if (_instance != null)
            {
                _instance.Focus();
                return;
            }

            var window = CreateInstance<PackageSecurityRulesWindow>();
            _instance = window;
            window.titleContent = new GUIContent("label.package_security_rules.title".S());
            window.minSize = new Vector2(760f, 600f);
            window.position = CenteredPosition(820f, 640f);
            window.ShowUtility();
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
            EditorApplication.update -= OnEditorUpdate;
            EditorApplication.update += OnEditorUpdate;
        }

        private void OnDisable()
        {
            EditorApplication.update -= OnEditorUpdate;
            _built = false;

            foreach (var pending in _pendingDownloads.Values)
            {
                try { pending.Cancellation.Cancel(); }
                catch (Exception) { }
                ObserveFault(pending.Task);
                pending.Cancellation.Dispose();
            }

            _pendingDownloads.Clear();
            _remoteMessages.Clear();
            if (_instance == this) _instance = null;
        }

        private void CreateGUI()
        {
            rootVisualElement.Clear();
            if (uxml == null)
            {
                rootVisualElement.Add(new Label("PackageSecurityRulesWindow.uxml"));
                return;
            }

            var tree = uxml!.CloneTree();
            tree.style.flexGrow = 1f;
            tree.UILocalize(false);
            YkyTheme.Apply(tree);
            rootVisualElement.Add(tree);

            _summaryLabel = tree.Q<Label>("summaryLabel");
            if (_summaryLabel != null) _summaryLabel.enableRichText = false;

            _urlField = tree.Q<TextField>("urlField");
            if (_urlField != null)
                _urlField.tooltip = "label.package_security_rules.url_placeholder".S();

            _addButton = tree.Q<Button>("addButton");
            if (_addButton != null) _addButton.clicked += OnAddLinkClicked;

            _remoteStatusLabel = tree.Q<Label>("remoteStatusLabel");
            if (_remoteStatusLabel != null)
            {
                _remoteStatusLabel.enableRichText = false;
                _remoteStatusLabel.style.display = DisplayStyle.None;
            }

            _remoteList = tree.Q<ScrollView>("remoteList");

            _emptyProjectLabel = tree.Q<Label>("emptyProjectLabel");
            if (_emptyProjectLabel != null) _emptyProjectLabel.enableRichText = false;

            _projectList = tree.Q<ScrollView>("projectList");

            _projectStatusLabel = tree.Q<Label>("projectStatusLabel");
            if (_projectStatusLabel != null)
            {
                _projectStatusLabel.enableRichText = false;
                _projectStatusLabel.style.display = DisplayStyle.None;
            }

            var openFolderButton = tree.Q<Button>("openFolderButton");
            if (openFolderButton != null) openFolderButton.clicked += OnOpenRulesFolderClicked;

            var refreshButton = tree.Q<Button>("refreshButton");
            if (refreshButton != null) refreshButton.clicked += OnRefreshClicked;

            _built = true;
            RefreshAll();
        }

        private void OnEditorUpdate()
        {
            if (_pendingDownloads.Count == 0) return;

            List<string>? completed = null;
            foreach (var pair in _pendingDownloads)
            {
                if (!pair.Value.Task.IsCompleted) continue;
                completed ??= new List<string>();
                completed.Add(pair.Key);
            }

            if (completed == null) return;

            foreach (var url in completed)
            {
                if (!_pendingDownloads.TryGetValue(url, out var pending)) continue;
                _pendingDownloads.Remove(url);
                var cancelled = pending.Cancellation.IsCancellationRequested;
                pending.Cancellation.Dispose();
                if (cancelled)
                {
                    _remoteMessages.Remove(url);
                    continue;
                }

                CompleteInstall(url, pending.Task);
            }

            RefreshAll();
        }

        private void CompleteInstall(string url, Task<string> task)
        {
            string jsonText;
            try
            {
                jsonText = task.GetAwaiter().GetResult();
            }
            catch (OperationCanceledException)
            {
                _remoteMessages.Remove(url);
                return;
            }
            catch (Exception exception)
            {
                SetRemoteMessage(url,
                    FormatError("label.package_security_rules.status_download_failed", exception.Message));
                return;
            }

            try
            {
                if (PackageSecurityRules.TryInstallRuleText(null, url, jsonText ?? string.Empty,
                        out var ruleId, out _, out var error))
                    SetRemoteMessage(url, "label.package_security_rules.status_rule_installed".Sf(ruleId));
                else
                    SetRemoteMessage(url,
                        FormatError("label.package_security_rules.status_install_failed", error));
            }
            catch (Exception exception)
            {
                SetRemoteMessage(url,
                    FormatError("label.package_security_rules.status_install_failed", exception.Message));
            }
        }

        private void OnAddLinkClicked()
        {
            var url = _urlField != null ? (_urlField.value ?? string.Empty).Trim() : string.Empty;
            if (!PackageSecurityRules.TryAddRemoteUrl(url, out var error))
            {
                var message = string.IsNullOrEmpty(error)
                    ? "label.package_security_rules.status_invalid_url".S()
                    : error.S();
                ShowRemoteStatus(message, true);
                return;
            }

            if (_urlField != null) _urlField.SetValueWithoutNotify(string.Empty);
            ShowRemoteStatus("label.package_security_rules.status_link_added".S(), false);
            RefreshAll();
        }

        private void OnRefreshClicked()
        {
            _remoteMessages.Clear();
            ShowRemoteStatus(string.Empty, false);
            ShowProjectStatus(string.Empty, false);
            RefreshAll();
        }

        private void OnOpenRulesFolderClicked()
        {
            try
            {
                PackageSecurityRules.EnsureProjectRulesDirectory(null);
                EditorUtility.RevealInFinder(PackageSecurityRules.GetProjectRulesDirectory(null));
                ShowProjectStatus(string.Empty, false);
            }
            catch (Exception exception)
            {
                ShowProjectStatus(exception.Message.S(), true);
            }
        }

        private void RefreshAll()
        {
            if (!_built) return;

            var remoteUrls = GetRemoteUrlsSafe();
            if (_remoteList != null)
            {
                _remoteList.Clear();
                foreach (var url in remoteUrls)
                {
                    if (string.IsNullOrEmpty(url)) continue;
                    _remoteList.Add(CreateRemoteRow(url));
                }
            }

            var statuses = GetProjectStatusesSafe();
            if (_projectList != null)
            {
                _projectList.Clear();
                foreach (var status in statuses)
                {
                    if (status == null) continue;
                    _projectList.Add(CreateProjectRow(status));
                }
            }

            if (_emptyProjectLabel != null)
                _emptyProjectLabel.style.display =
                    statuses.Count == 0 ? DisplayStyle.Flex : DisplayStyle.None;

            if (_summaryLabel != null)
            {
                var builtinCount = 0;
                try { builtinCount = PackageSecurityRules.GetBuiltinRuleCount(); }
                catch (Exception) { }
                _summaryLabel.text =
                    "label.package_security_rules.summary".Sf(builtinCount, statuses.Count, remoteUrls.Count);
            }
        }

        private VisualElement CreateRemoteRow(string url)
        {
            var row = new VisualElement();
            row.AddToClassList("yky-security-rules__row");

            var main = new VisualElement();
            main.AddToClassList("yky-security-rules__row-main");

            var info = new VisualElement();
            info.AddToClassList("yky-security-rules__row-info");

            var urlLabel = new Label(url) { enableRichText = false };
            urlLabel.AddToClassList("yky-security-rules__url");
            urlLabel.style.whiteSpace = WhiteSpace.Normal;
            info.Add(urlLabel);

            var downloading = _pendingDownloads.ContainsKey(url);
            var installed = false;
            try { installed = PackageSecurityRules.IsRemoteUrlInstalled(url, null, out _); }
            catch (Exception) { }

            var statusLabel = new Label { enableRichText = false };
            statusLabel.AddToClassList("yky-security-rules__row-status");
            if (downloading)
            {
                statusLabel.text = "label.package_security_rules.status_downloading".S();
                statusLabel.AddToClassList("yky-security-rules__row-status--downloading");
            }
            else if (_remoteMessages.TryGetValue(url, out var message) && !string.IsNullOrEmpty(message))
            {
                statusLabel.text = message;
                statusLabel.AddToClassList("yky-security-rules__row-status--message");
            }
            else if (installed)
            {
                statusLabel.text = "label.package_security_rules.status_installed".S();
                statusLabel.AddToClassList("yky-security-rules__row-status--installed");
            }
            else
            {
                statusLabel.text = "label.package_security_rules.status_not_installed".S();
            }

            info.Add(statusLabel);
            main.Add(info);

            var buttons = new VisualElement();
            buttons.AddToClassList("yky-security-rules__row-buttons");

            var installButton = new Button { text = "label.package_security_rules.install".S() };
            installButton.AddToClassList("yky-button--small");
            installButton.SetEnabled(!downloading);
            installButton.clicked += () => StartInstall(url);
            buttons.Add(installButton);

            var removeButton = new Button { text = "label.package_security_rules.remove_link".S() };
            removeButton.AddToClassList("yky-button--small");
            removeButton.clicked += () => OnRemoveLinkClicked(url);
            buttons.Add(removeButton);

            if (installed)
            {
                var uninstallButton = new Button { text = "label.package_security_rules.uninstall".S() };
                uninstallButton.AddToClassList("yky-button--small");
                uninstallButton.SetEnabled(!downloading);
                uninstallButton.clicked += () => OnUninstallClicked(url);
                buttons.Add(uninstallButton);
            }

            main.Add(buttons);
            row.Add(main);
            return row;
        }

        private void StartInstall(string url)
        {
            if (string.IsNullOrEmpty(url) || _pendingDownloads.ContainsKey(url)) return;
            _remoteMessages.Remove(url);

            var cancellation = new CancellationTokenSource();
            Task<string> task;
            try
            {
                task = PackageSecurityRules.DownloadRuleTextAsync(url, cancellation.Token);
            }
            catch (Exception exception)
            {
                cancellation.Dispose();
                SetRemoteMessage(url,
                    FormatError("label.package_security_rules.status_download_failed", exception.Message));
                RefreshAll();
                return;
            }

            if (task == null)
            {
                cancellation.Dispose();
                SetRemoteMessage(url,
                    FormatError("label.package_security_rules.status_download_failed", string.Empty));
                RefreshAll();
                return;
            }

            _pendingDownloads[url] = new PendingDownload(task, cancellation);
            RefreshAll();
        }

        private void OnRemoveLinkClicked(string url)
        {
            CancelPendingDownload(url);
            _remoteMessages.Remove(url);
            PackageSecurityRules.RemoveRemoteUrl(url);
            RefreshAll();
        }

        private void OnUninstallClicked(string url)
        {
            if (PackageSecurityRules.TryUninstallRemoteRule(null, url, out var error))
            {
                SetRemoteMessage(url, "label.package_security_rules.status_uninstalled".S());
                ShowRemoteStatus(string.Empty, false);
            }
            else
            {
                _remoteMessages.Remove(url);
                ShowRemoteStatus(string.IsNullOrEmpty(error) ? string.Empty : error.S(), true);
            }

            RefreshAll();
        }

        private void CancelPendingDownload(string url)
        {
            if (!_pendingDownloads.TryGetValue(url, out var pending)) return;
            _pendingDownloads.Remove(url);
            try { pending.Cancellation.Cancel(); }
            catch (Exception) { }
            ObserveFault(pending.Task);
            pending.Cancellation.Dispose();
        }

        private static void ObserveFault(Task task)
        {
            _ = task.ContinueWith(static completed => { _ = completed.Exception; }, CancellationToken.None,
                TaskContinuationOptions.OnlyOnFaulted | TaskContinuationOptions.ExecuteSynchronously,
                TaskScheduler.Default);
        }

        private void SetRemoteMessage(string url, string message)
        {
            if (string.IsNullOrEmpty(url)) return;
            _remoteMessages[url] = message ?? string.Empty;
        }

        private void ShowRemoteStatus(string message, bool error)
        {
            if (_remoteStatusLabel == null) return;
            _remoteStatusLabel.text = message ?? string.Empty;
            _remoteStatusLabel.EnableInClassList("yky-security-rules__status--error", error);
            _remoteStatusLabel.style.display =
                string.IsNullOrEmpty(message) ? DisplayStyle.None : DisplayStyle.Flex;
        }

        private void ShowProjectStatus(string message, bool error)
        {
            if (_projectStatusLabel == null) return;
            _projectStatusLabel.text = message ?? string.Empty;
            _projectStatusLabel.EnableInClassList("yky-security-rules__status--error", error);
            _projectStatusLabel.style.display =
                string.IsNullOrEmpty(message) ? DisplayStyle.None : DisplayStyle.Flex;
        }

        private static string FormatError(string key, string? error)
        {
            var localized = string.IsNullOrEmpty(error) ? string.Empty : error!.S();
            return key.Sf(localized);
        }

        private static IReadOnlyList<string> GetRemoteUrlsSafe()
        {
            try
            {
                return PackageSecurityRules.GetRemoteUrls() ?? Array.Empty<string>();
            }
            catch (Exception)
            {
                return Array.Empty<string>();
            }
        }

        private static IReadOnlyList<PackageProjectRuleStatus> GetProjectStatusesSafe()
        {
            try
            {
                return PackageSecurityRules.GetProjectRuleStatuses(null) ??
                       Array.Empty<PackageProjectRuleStatus>();
            }
            catch (Exception)
            {
                return Array.Empty<PackageProjectRuleStatus>();
            }
        }

        private VisualElement CreateProjectRow(PackageProjectRuleStatus status)
        {
            var row = new VisualElement();
            row.AddToClassList("yky-security-rules__row");

            var header = new VisualElement();
            header.AddToClassList("yky-security-rules__project-head");

            var originLabel = new Label(GetOriginKey(status.Origin).S()) { enableRichText = false };
            originLabel.AddToClassList("yky-security-rules__badge");
            originLabel.AddToClassList("yky-security-rules__badge--" + GetOriginClass(status.Origin));
            header.Add(originLabel);

            var severityLabel = new Label(GetSeverityKey(status.Severity).S()) { enableRichText = false };
            severityLabel.AddToClassList("yky-security-rules__severity");
            severityLabel.AddToClassList("yky-security-rules__severity--" + GetSeverityClass(status.Severity));
            header.Add(severityLabel);

            var title = string.IsNullOrEmpty(status.Title) ? string.Empty : status.Title.S();
            var ruleId = status.RuleId ?? string.Empty;
            var displayName = !string.IsNullOrEmpty(title) ? title : ruleId;
            if (!string.IsNullOrEmpty(displayName))
            {
                var titleLabel = new Label(displayName) { enableRichText = false };
                titleLabel.AddToClassList("yky-security-rules__project-title");
                header.Add(titleLabel);
            }

            if (status.Origin == PackageSecurityRuleOrigin.Local ||
                status.Origin == PackageSecurityRuleOrigin.Legacy)
            {
                var deleteButton = new Button { text = "label.package_security_rules.delete_rule".S() };
                deleteButton.AddToClassList("yky-button--small");
                deleteButton.AddToClassList("yky-security-rules__delete-button");
                deleteButton.clicked += () => DeleteProjectRule(status);
                header.Add(deleteButton);
            }

            row.Add(header);

            if (!string.IsNullOrEmpty(title) && !string.IsNullOrEmpty(ruleId))
                AddProjectMeta(row, ruleId);
            if (!string.IsNullOrEmpty(status.FileName))
                AddProjectMeta(row, status.FileName);
            if (!string.IsNullOrEmpty(status.SourceUrl))
                AddProjectMeta(row, status.SourceUrl);

            if (!string.IsNullOrEmpty(status.Error))
            {
                var errorLabel = new Label("label.package_security_rules.rule_invalid".S() + ": " +
                                           status.Error.S())
                {
                    enableRichText = false
                };
                errorLabel.AddToClassList("yky-security-rules__project-error");
                row.Add(errorLabel);
            }

            return row;
        }

        private void DeleteProjectRule(PackageProjectRuleStatus status)
        {
            bool deleted;
            string error;
            try
            {
                deleted = status.Origin == PackageSecurityRuleOrigin.Legacy
                    ? PackageSecurityRules.TryDeleteLegacyRule(null, status.RuleId, out error)
                    : PackageSecurityRules.TryDeleteProjectRuleFile(null, status.FileName, out error);
            }
            catch (Exception exception)
            {
                deleted = false;
                error = exception.Message;
            }

            if (deleted)
                ShowProjectStatus("label.package_security_rules.status_rule_deleted".S(), false);
            else
                ShowProjectStatus(FormatError("label.package_security_rules.status_delete_failed", error), true);
            RefreshAll();
        }

        private static void AddProjectMeta(VisualElement row, string text)
        {
            if (string.IsNullOrEmpty(text)) return;
            var label = new Label(text) { enableRichText = false };
            label.AddToClassList("yky-security-rules__project-meta");
            row.Add(label);
        }

        private static string GetOriginKey(PackageSecurityRuleOrigin origin) => origin switch
        {
            PackageSecurityRuleOrigin.Builtin => "label.package_security_rules.origin_builtin",
            PackageSecurityRuleOrigin.Network => "label.package_security_rules.origin_network",
            PackageSecurityRuleOrigin.Legacy => "label.package_security_rules.origin_legacy",
            _ => "label.package_security_rules.origin_local"
        };

        private static string GetOriginClass(PackageSecurityRuleOrigin origin) => origin switch
        {
            PackageSecurityRuleOrigin.Builtin => "builtin",
            PackageSecurityRuleOrigin.Network => "network",
            PackageSecurityRuleOrigin.Legacy => "legacy",
            _ => "local"
        };

        private static string GetSeverityKey(PackageSecuritySeverity severity) => severity switch
        {
            PackageSecuritySeverity.Critical => "label.package_import_security.severity_critical",
            PackageSecuritySeverity.High => "label.package_import_security.severity_high",
            PackageSecuritySeverity.Warning => "label.package_import_security.severity_warning",
            _ => "label.package_import_security.severity_info"
        };

        private static string GetSeverityClass(PackageSecuritySeverity severity) => severity switch
        {
            PackageSecuritySeverity.Critical => "critical",
            PackageSecuritySeverity.High => "high",
            PackageSecuritySeverity.Warning => "warning",
            _ => "info"
        };
    }
}
#endif
