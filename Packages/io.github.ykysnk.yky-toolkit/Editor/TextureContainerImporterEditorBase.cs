using System;
using System.IO;
using io.github.ykysnk.Localization.Editor;
using io.github.ykysnk.utils;
using io.github.ykysnk.utils.Editor;
using UnityEditor;
using UnityEditor.AssetImporters;
using UnityEngine;
using UnityEngine.UIElements;

namespace io.github.ykysnk.ykyToolkit.Editor
{
    /// <summary>
    ///     Shared inspector behaviour for texture and mask containers: a manual Apply/Revert footer, dirty tracking and
    ///     the "save changes?" prompt when the Inspector loses focus.
    /// </summary>
    internal abstract class TextureContainerImporterEditorBase : ScriptedImporterEditor
    {
        [SerializeField] private VisualTreeAsset? optionsUxml;

        protected VisualElement? Root;
        protected Label? Status;
        protected TextureContainerOptionsView? Options;
        protected string CachedPath { get; private set; } = "";

        private Button? _applyButton;
        private Button? _revertButton;
        private bool _dirty;
        private bool _prompting;
        private bool _promptScheduled;

        protected abstract string ContainerPath { get; }

        public override bool showImportedObject => false;
        protected override bool needsApplyRevert => false;

        public override void OnInspectorGUI()
        {
            // The UI is built in CreateInspectorGUI; ScriptedImporterEditor still requires the revert/apply pass.
            ApplyRevertGUI();
        }

        /// <summary>Creates the shared options view and footer controls inside <paramref name="tree" />.</summary>
        protected void InitializeSharedUI(VisualElement root, VisualElement tree)
        {
            Root = root;
            CachedPath = ContainerPath;
            Status = tree.Q<Label>("status");
            _applyButton = tree.Q<Button>("apply");
            _revertButton = tree.Q<Button>("revert");
            if (_applyButton != null) _applyButton.clicked += ApplyChanges;
            if (_revertButton != null) _revertButton.clicked += RevertChanges;
            var exportButton = tree.Q<Button>("exportPng");
            if (exportButton != null) exportButton.clicked += ExportPng;

            var host = tree.Q<VisualElement>("optionsHost");
            if (host != null && optionsUxml != null)
            {
                var optionsTree = optionsUxml.CloneTree();
                host.Add(optionsTree);
                Options = new TextureContainerOptionsView(optionsTree, MarkDirty);
            }

            root.RegisterCallback<FocusOutEvent>(OnFocusOut, TrickleDown.TrickleDown);
            UpdateDirtyState();
        }

        protected void BindOptions(TextureContainerTextureOptions? options)
        {
            Options?.Bind(options);
        }

        protected void MarkDirty()
        {
            _dirty = true;
            SetStatus("label.texture_container.unsaved".S());
            UpdateDirtyState();
        }

        protected bool IsDirty => _dirty;

        protected void ApplyChanges()
        {
            if (!_dirty) return;
            try
            {
                SaveData();
            }
            catch (Exception e)
            {
                SetStatus("label.texture_container.error_save".S());
                Utils.LogError(GetType().Name,
                    $"Failed to save the container: {e.Message}\n{e.StackTrace}");
                return;
            }

            _dirty = false;
            SetStatus("");
            UpdateDirtyState();
            var path = CachedPath;
            if (!string.IsNullOrEmpty(path))
                AssetDatabase.ImportAsset(path, ImportAssetOptions.ForceUpdate);
        }

        protected void RevertChanges()
        {
            if (!_dirty) return;
            _dirty = false;
            LoadData();
            SetStatus("");
            UpdateDirtyState();
        }

        private void ExportPng()
        {
            var containerPath = CachedPath;
            if (string.IsNullOrEmpty(containerPath)) return;

            var folder = Path.GetDirectoryName(containerPath)?.Replace('\\', '/') ?? "";
            if (string.IsNullOrEmpty(folder) || !folder.StartsWith("Assets", StringComparison.Ordinal))
                folder = "Assets";
            var defaultName = Path.GetFileNameWithoutExtension(containerPath);
            var path = EditorUtility.SaveFilePanelInProject(
                "label.texture_container.export_png_title".S(),
                defaultName,
                "png",
                "label.texture_container.export_png_message".S(),
                folder);
            if (string.IsNullOrEmpty(path)) return;

            try
            {
                var png = BakePng();
                if (png == null || png.Length == 0)
                    throw new InvalidOperationException("The PNG encoder returned no data.");
                var fullPath = Path.GetFullPath(path);
                var directory = Path.GetDirectoryName(fullPath);
                if (!string.IsNullOrEmpty(directory)) Directory.CreateDirectory(directory);
                File.WriteAllBytes(fullPath, png);
                AssetDatabase.ImportAsset(path,
                    ImportAssetOptions.ForceUpdate | ImportAssetOptions.ForceSynchronousImport);
                SetStatus("label.texture_container.export_png_success".Sf(path));
            }
            catch (Exception e)
            {
                SetStatus("label.texture_container.export_png_failed".S());
                Utils.LogError(nameof(TextureContainerImporterEditorBase),
                    $"Failed to export PNG for container '{containerPath}': {e.Message}\n{e.StackTrace}");
            }
        }

        private void UpdateDirtyState()
        {
            _applyButton?.SetEnabled(_dirty);
            _revertButton?.SetEnabled(_dirty);
        }

        protected void SetStatus(string text)
        {
            if (Status != null) Status.text = text;
        }

        private void OnFocusOut(FocusOutEvent evt)
        {
            if (!_dirty || _prompting || Root == null || _promptScheduled) return;
            if (evt.relatedTarget is VisualElement related && (related == Root || Root.Contains(related))) return;
            _promptScheduled = true;
            EditorApplication.delayCall += () =>
            {
                _promptScheduled = false;
                PromptIfFocusLost();
            };
        }

        private void PromptIfFocusLost()
        {
            if (!_dirty || _prompting) return;
            if (EditorApplication.isCompiling || EditorApplication.isUpdating ||
                EditorApplication.isPlayingOrWillChangePlaymode) return;

            // The Inspector panel keeps its focusedElement when the whole window loses focus, so check which
            // window is actually focused instead of only looking at the element tree.
            var focusedWindow = EditorWindow.focusedWindow;
            var inspectorType = typeof(EditorWindow).Assembly.GetType("UnityEditor.InspectorWindow");
            if (focusedWindow != null && inspectorType != null && inspectorType.IsInstanceOfType(focusedWindow))
                return;

            _prompting = true;
            EditorUtils.DisplayDialog(
                "label.texture_container.unsaved_title".S(),
                "label.texture_container.unsaved_prompt".Sf(Path.GetFileName(CachedPath)),
                "label.texture_container.save".S(),
                "label.texture_container.cancel".S(),
                onOk: () =>
                {
                    _prompting = false;
                    ApplyChanges();
                },
                onCancel: () => _prompting = false);
        }

        protected abstract void SaveData();
        protected abstract void LoadData();
        protected abstract byte[] BakePng();
    }
}
