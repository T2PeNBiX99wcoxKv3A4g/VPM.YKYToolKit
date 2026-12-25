using System;
using System.IO;
using io.github.ykysnk.Localization.Editor;
using io.github.ykysnk.utils;
using io.github.ykysnk.utils.NonUdon;
using io.github.ykysnk.utils.NonUdon.ReflectionDelegate;
using UnityEditor;
using UnityEditor.AssetImporters;
using UnityEngine;
using UnityEngine.UIElements;

namespace io.github.ykysnk.ykyToolkit.Editor
{
    /// <summary>
    ///     Shared inspector behaviour for texture and mask containers: a manual Apply/Revert footer, dirty tracking and
    ///     Unity's unsaved-changes prompt when the Inspector is about to close or switch targets.
    /// </summary>
    internal abstract class TextureContainerImporterEditorBase : ScriptedImporterEditor
    {
        private static readonly PropertySetter<UnityEditor.Editor, bool>? HasUnsavedChangesSetter =
            CreatePropertySetter<UnityEditor.Editor, bool>("hasUnsavedChanges");
        private static readonly PropertySetter<UnityEditor.Editor, string>? SaveChangesMessageSetter =
            CreatePropertySetter<UnityEditor.Editor, string>("saveChangesMessage");

        [SerializeField] private VisualTreeAsset? optionsUxml;

        protected VisualElement? Root;
        protected Label? Status;
        protected TextureContainerOptionsView? Options;
        protected string CachedPath { get; private set; } = "";

        private Button? _applyButton;
        private Button? _revertButton;
        private bool _dirty;

        protected abstract string ContainerPath { get; }

        public override bool showImportedObject => false;
        protected override bool needsApplyRevert => false;

        public override bool HasModified() => _dirty;

        public override void SaveChanges()
        {
            ApplyChanges();
        }

        public override void DiscardChanges()
        {
            RevertChanges();
        }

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

            SyncUnsavedChangesState();
            UpdateDirtyState();
        }

        protected void BindOptions(TextureContainerTextureOptions? options)
        {
            Options?.Bind(options);
        }

        protected void MarkDirty()
        {
            if (!_dirty)
            {
                _dirty = true;
                SyncUnsavedChangesState();
            }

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
            SyncUnsavedChangesState();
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
            SyncUnsavedChangesState();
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

        private static PropertySetter<TInstance, TProperty>? CreatePropertySetter<TInstance, TProperty>(
            string propertyName)
        {
            try
            {
                return ReflectionWrapper.GetPropertySetter<TInstance, TProperty>(propertyName);
            }
            catch (Exception)
            {
                return null;
            }
        }

        private void SyncUnsavedChangesState()
        {
            try
            {
                if (SaveChangesMessageSetter != null && !string.IsNullOrEmpty(CachedPath))
                {
                    SaveChangesMessageSetter(this,
                        "label.texture_container.unsaved_prompt".Sf(Path.GetFileName(CachedPath)));
                }

                HasUnsavedChangesSetter?.Invoke(this, _dirty);
            }
            catch (Exception e)
            {
                Utils.LogWarning(nameof(TextureContainerImporterEditorBase),
                    $"Failed to update unsaved changes state: {e.Message}");
            }
        }

        protected abstract void SaveData();
        protected abstract void LoadData();
        protected abstract byte[] BakePng();
    }
}
