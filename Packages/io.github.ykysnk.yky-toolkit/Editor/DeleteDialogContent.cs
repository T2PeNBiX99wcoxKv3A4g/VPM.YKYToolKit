using System;
using System.Collections.Generic;
using System.Linq;
using io.github.ykysnk.Localization.Editor;
using io.github.ykysnk.utils.Editor;
using UnityEditor;
using UnityEditor.UIElements;
using UnityEngine;
using UnityEngine.UIElements;
using Object = UnityEngine.Object;

namespace io.github.ykysnk.ykyToolkit.Editor
{
    /// <summary>
    ///     Body of the delete confirmation: one row per asset with an object field that pings the asset and a read-only
    ///     path field. A list rather than a message, so a large selection cannot run into the label length limit.
    /// </summary>
    internal sealed class DeleteDialogContent : DialogContent
    {
        private const string ContentUxmlPath =
            "Packages/io.github.ykysnk.yky-toolkit/Editor/DeleteDialogContent.uxml";
        private const string RowUxmlPath =
            "Packages/io.github.ykysnk.yky-toolkit/Editor/DeleteDialogRow.uxml";

        private static VisualTreeAsset? _contentTemplate;
        private static VisualTreeAsset? _rowTemplate;

        private readonly List<string> _paths;
        private readonly HashSet<string> _restricted;

        internal DeleteDialogContent(IEnumerable<string> paths, IEnumerable<string>? restricted = null)
        {
            _paths = paths.ToList();
            _restricted = new HashSet<string>(restricted ?? Enumerable.Empty<string>(),
                StringComparer.OrdinalIgnoreCase);
        }

        private static VisualTreeAsset? ContentTemplate =>
            _contentTemplate ??= AssetDatabase.LoadAssetAtPath<VisualTreeAsset>(ContentUxmlPath);

        private static VisualTreeAsset? RowTemplate =>
            _rowTemplate ??= AssetDatabase.LoadAssetAtPath<VisualTreeAsset>(RowUxmlPath);

        // Tall enough for every row, but never taller than the list is worth: a long selection scrolls instead.
        public override Vector2 Size =>
            new(660, Mathf.Clamp(160 + _paths.Count * 26, 230, 470));

        public override VisualElement CreateContent()
        {
            var root = new VisualElement();
            var template = ContentTemplate;
            if (template == null) return root;

            template.CloneTree(root);
            root.UILocalize(false);

            var warning = root.Q<Label>("warning");
            if (warning != null)
            {
                warning.text = (_restricted.Count > 0
                    ? "label.new_delete.restricted_warning"
                    : "label.new_delete.warning").S();
                warning.EnableInClassList("delete-dialog__warning--error", _restricted.Count > 0);
            }

            var list = root.Q<ListView>("list");
            if (list != null)
            {
                list.itemsSource = _paths;
                list.makeItem = CreateRow;
                list.bindItem = BindRow;
            }

            return root;
        }

        private static VisualElement CreateRow()
        {
            var row = new VisualElement();
            var template = RowTemplate;
            if (template == null) return row;

            var templateContainer = new VisualElement();
            template.CloneTree(templateContainer);
            row.Add(templateContainer);

            var objectField = templateContainer.Q<ObjectField>("object");
            if (objectField != null)
            {
                objectField.objectType = typeof(Object);
                objectField.allowSceneObjects = false;

                // A normal object field opens the object picker; this dialog only needs it to reveal the asset.
                objectField.RegisterCallback<PointerDownEvent>(evt =>
                {
                    if (evt.button != 0 || row.userData is not string path) return;

                    var asset = AssetDatabase.LoadAssetAtPath<Object>(path);
                    if (asset == null) return;

                    evt.StopImmediatePropagation();
                    evt.PreventDefault();
                    EditorGUIUtility.PingObject(asset);
                    Selection.activeObject = asset;
                }, TrickleDown.TrickleDown);
            }

            var pathField = templateContainer.Q<TextField>("path");
            if (pathField != null) pathField.isReadOnly = true;

            return row;
        }

        private void BindRow(VisualElement element, int index)
        {
            if (index < 0 || index >= _paths.Count) return;

            var path = _paths[index];
            element.userData = path;
            var row = element.Q<VisualElement>(className: "delete-dialog__row");
            if (row != null)
                row.EnableInClassList("delete-dialog__row--blocked", _restricted.Contains(path));
            element.Q<ObjectField>("object")?.SetValueWithoutNotify(AssetDatabase.LoadAssetAtPath<Object>(path));
            element.Q<TextField>("path")?.SetValueWithoutNotify(path);
        }
    }
}
