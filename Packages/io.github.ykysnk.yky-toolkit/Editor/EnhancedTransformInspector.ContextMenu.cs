using System;
using UnityEditor;
using UnityEngine.UIElements;

namespace io.github.ykysnk.ykyToolkit.Editor
{
    public partial class EnhancedTransformInspector
    {
        /// <summary>The search provider command Unity's own property menu uses for "Search for same Property".</summary>
        private const string SearchPropertyCommand = "OpenToSearchByProperty";

        /// <summary>
        ///     Adds the right-click menu Unity's own inspector fields show: the property path, a search for the same
        ///     property, and copying or pasting the value. Unity attaches that menu to the fields it builds itself, so
        ///     the custom rotation and scale rows add the same entries here. The labels are Unity's own translations,
        ///     which is what a <c>unity:</c> localization key resolves to.
        /// </summary>
        /// <param name="field">Element that shows the menu.</param>
        /// <param name="property">Serialized property behind the field, or null when there is none.</param>
        /// <param name="canPaste">Whether the clipboard currently holds a value the field can take.</param>
        /// <param name="paste">Applies the clipboard to the target.</param>
        /// <param name="copyActions">The copy entries, one per value the field offers (Euler and quaternion for a rotation).</param>
        private static void AttachPropertyContextMenu(
            VisualElement field,
            Func<SerializedProperty?> property,
            Func<bool> canPaste,
            Action paste,
            params (string Label, Action Action)[] copyActions)
        {
            field.AddManipulator(new ContextualMenuManipulator(evt =>
            {
                var serialized = property();

                if (serialized != null)
                {
                    var path = serialized.propertyPath;

                    evt.menu.AppendAction(L10n.Tr("Copy Property Path"),
                        _ => EditorGUIUtility.systemCopyBuffer = path);

                    if (CommandService.Exists(SearchPropertyCommand))
                        evt.menu.AppendAction(L10n.Tr("Search for same Property"),
                            _ => CommandService.Execute(SearchPropertyCommand, CommandHint.Menu,
                                new object[] { serialized }));
                }

                if (copyActions.Length > 0) evt.menu.AppendSeparator();

                foreach (var (label, action) in copyActions)
                    evt.menu.AppendAction(label, _ => action());

                evt.menu.AppendAction(L10n.Tr("Paste"), _ => paste(),
                    canPaste() ? DropdownMenuAction.Status.Normal : DropdownMenuAction.Status.Disabled);
            }));
        }
    }
}
