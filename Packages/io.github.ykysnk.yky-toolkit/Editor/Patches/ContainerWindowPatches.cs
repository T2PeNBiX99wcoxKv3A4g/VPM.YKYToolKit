using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using HarmonyLib;
using io.github.ykysnk.Localization.Editor;
using io.github.ykysnk.utils;
using io.github.ykysnk.utils.Editor;
using io.github.ykysnk.utils.Editor.Patches;
using io.github.ykysnk.utils.NonUdon;
using JetBrains.Annotations;
using UnityEditor;
using UnityEngine;

namespace io.github.ykysnk.ykyToolkit.Editor.Patches
{
    /// <summary>
    ///     Replaces Unity's native unsaved-changes dialog with the blocking custom dialog when the pending changes belong
    ///     to texture or mask container inspectors. Unity still decides when a prompt is needed (closing an Inspector
    ///     tab or window, switching the selected target, rebuilding the Inspector) and still performs Save/Discard
    ///     through the same EditorWindow methods; only the dialog presentation and the choice returned to Unity change.
    /// </summary>
    internal sealed class ContainerWindowPatches : Patch<ContainerWindowPatches>
    {
        private const string DiscardKey = "label.texture_container.discard";
        private const string DiscardAllKey = "label.texture_container.discard_all";
        private const string CancelKey = "label.texture_container.cancel";
        private const string SaveKey = "label.texture_container.save";
        private const string SaveAllKey = "label.texture_container.save_all";
        private const string TitleKey = "label.texture_container.unsaved_title";

        private static readonly Type? PropertyEditorType = ReflectionUtils.FindType("UnityEditor.PropertyEditor");
        private static readonly PropertyInfo? TrackerProperty = ReflectionUtils.FindProperty(PropertyEditorType, "tracker");
        private static readonly PropertyInfo? ActiveEditorsProperty =
            ReflectionUtils.FindProperty(ReflectionUtils.FindType("UnityEditor.ActiveEditorTracker"), "activeEditors");

        private static readonly MethodInfo? PrivateRequestCloseMethod =
            ReflectionUtils.FindMethod(ReflectionUtils.FindType("UnityEditor.ContainerWindow"), "PrivateRequestClose");

        public override string QualifiedName => "io.github.ykysnk.yky-toolkit.unsaved-changes-dialog";
        public override string DisplayName => "YKY Toolkit / Unsaved changes dialog";
        public override bool Enabled => PrivateRequestCloseMethod != null;

        protected override void Execute(Harmony harmony)
        {
            // The nested patch method does the work.
        }

        [UsedImplicitly]
        private sealed class PrivateRequestClose : PatchMethod<PrivateRequestClose>
        {
            public override MethodInfo? TargetMethod { get; } = PrivateRequestCloseMethod;

            [UsedImplicitly]
            private static bool Prefix(List<EditorWindow> __0, ref bool __result)
            {
                if (!TryShowContainerDialog(__0, out var result)) return true;
                __result = result;
                return false;
            }
        }

        /// <summary>
        ///     Shows the custom modal dialog when every unsaved EditorWindow in <paramref name="windows" /> is an
        ///     Inspector whose dirty editors are all texture/mask container inspectors. Returns false when the native
        ///     dialog should keep handling this close/rebuild.
        /// </summary>
        private static bool TryShowContainerDialog(List<EditorWindow>? windows, out bool result)
        {
            result = false;
            if (windows == null || windows.Count == 0) return false;
            if (!IsContainerOnlyUnsaved(windows)) return false;

            try
            {
                var multiple = windows.Count > 1;
                var message = multiple
                    ? string.Join("\n", windows.Select(window => window.saveChangesMessage))
                    : windows[0].saveChangesMessage;
                var buttons = new[]
                {
                    new DialogButton((multiple ? DiscardAllKey : DiscardKey).S()),
                    new DialogButton(CancelKey.S()),
                    new DialogButton((multiple ? SaveAllKey : SaveKey).S(), DialogButtonStyle.Primary)
                };

                // Buttons are displayed in [Discard, Cancel, Save] order; cancelIndex 1 handles the window close button.
                var choice = EditorUtils.DisplayModalDialog(TitleKey.S(), message, buttons, 1);
                switch (choice)
                {
                    case 2:
                        return TrySave(windows, out result);
                    case 0:
                        return TryDiscard(windows, out result);
                    default:
                        result = false;
                        return true;
                }
            }
            catch (Exception exception)
            {
                Utils.LogWarning(nameof(ContainerWindowPatches),
                    $"Could not show the custom unsaved-changes dialog; using Unity's dialog instead: {exception.Message}");
                return false;
            }
        }

        private static bool IsContainerOnlyUnsaved(List<EditorWindow> windows)
        {
            var foundContainer = false;
            foreach (var window in windows)
            {
                var editors = GetActiveEditors(window);
                if (editors == null) return false;

                var foundDirty = false;
                foreach (var editor in editors)
                {
                    if (editor == null || !editor.hasUnsavedChanges) continue;
                    foundDirty = true;
                    if (editor is TextureContainerImporterEditorBase) foundContainer = true;
                    else return false;
                }

                if (!foundDirty) return false;
            }

            return foundContainer;
        }

        private static UnityEditor.Editor[]? GetActiveEditors(EditorWindow window)
        {
            if (window == null || PropertyEditorType == null || !PropertyEditorType.IsInstanceOfType(window))
                return null;

            try
            {
                var tracker = TrackerProperty?.GetValue(window);
                return tracker == null ? null : ActiveEditorsProperty?.GetValue(tracker) as UnityEditor.Editor[];
            }
            catch (Exception)
            {
                return null;
            }
        }

        private static bool TrySave(List<EditorWindow> windows, out bool result)
        {
            try
            {
                var allSaved = true;
                foreach (var window in windows)
                {
                    window.SaveChanges();
                    allSaved &= !window.hasUnsavedChanges;
                }

                result = allSaved;
            }
            catch (Exception exception)
            {
                result = false;
                // Same failure dialog Unity shows when SaveChanges throws from its own close flow.
                EditorUtility.DisplayDialog("label.texture_container.save_failed".S(), exception.Message,
                    "label.ok".S());
            }

            return true;
        }

        private static bool TryDiscard(List<EditorWindow> windows, out bool result)
        {
            try
            {
                foreach (var window in windows)
                    window.DiscardChanges();
                result = true;
            }
            catch (Exception exception)
            {
                result = false;
                Utils.LogError(nameof(ContainerWindowPatches),
                    $"Failed to discard texture container changes: {exception.Message}\n{exception.StackTrace}");
            }

            return true;
        }
    }
}
