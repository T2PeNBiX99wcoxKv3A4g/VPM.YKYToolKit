using io.github.ykysnk.Localization.Editor;
using io.github.ykysnk.utils.Editor.UIElements;
using io.github.ykysnk.utils.Extensions;
using UnityEditor;
using UnityEngine;
using UnityEngine.UIElements;

namespace io.github.ykysnk.ykyToolkit.Editor
{
    public partial class EnhancedTransformInspector
    {
        /// <summary>Elements the lock button disables. The row buttons are looked up by name, so the builders stay apart.</summary>
        private static readonly string[] LockedElementNames =
        {
            "position", "rotation", "scale", "globalPosition", "globalRotation", "lossyScale",
            "alignToGround", "alignToParent", "clearParent", "resetLocalAll", "resetGlobalAll",
            "copyLocalAll", "pasteLocalAll", "copyGlobalAll", "pasteGlobalAll",
            "randomLocalAll", "randomGlobalAll"
        };

        private void BuildHierarchyPath(Parts parts)
        {
            var theTarget = parts.Target;
            var hierarchyPathField = parts.Tree.Q<TextField>("hierarchyPath");
            hierarchyPathField.schedule.Execute(() =>
                {
                    if (theTarget == null) return;
                    hierarchyPathField.SetValueWithoutNotify(theTarget.FullName());
                })
                .Every(1000);

            hierarchyPathField.AddManipulator(new ContextualMenuManipulator(evt =>
            {
                evt.menu.AppendAction("label.copy".S(),
                    _ => EditorGUIUtility.systemCopyBuffer = hierarchyPathField.value);
            }));

            var copyPathButton = parts.Tree.Q<IconButton>("copyPath");
            copyPathButton.style.backgroundImage = Vector3FieldExtra.CopyIcon;
            copyPathButton.clicked += () => EditorGUIUtility.systemCopyBuffer = hierarchyPathField.value;
        }

        private void BuildPrecisionSliders(Parts parts)
        {
            var exData = parts.Settings;

            var positionDecimalField = parts.Tree.Q<SliderInt>("positionDecimal");
            positionDecimalField.tooltip = "label.enhanced_transform_inspector.position_decimal_precision".S();
            positionDecimalField.value = exData.positionDecimalPrecision;
            positionDecimalField.RegisterValueChangedCallback(evt => { exData.positionDecimalPrecision = evt.newValue; });

            var rotationDecimalField = parts.Tree.Q<SliderInt>("rotationDecimal");
            rotationDecimalField.tooltip = "label.enhanced_transform_inspector.rotation_decimal_precision".S();
            rotationDecimalField.value = exData.rotationDecimalPrecision;
            rotationDecimalField.RegisterValueChangedCallback(evt =>
            {
                exData.rotationDecimalPrecision = evt.newValue;
                parts.Rotation.DecimalPrecision = evt.newValue;
            });

            var scaleDecimalField = parts.Tree.Q<SliderInt>("scaleDecimal");
            scaleDecimalField.tooltip = "label.enhanced_transform_inspector.scale_decimal_precision".S();
            scaleDecimalField.value = exData.scaleDecimalPrecision;
            scaleDecimalField.RegisterValueChangedCallback(evt => { exData.scaleDecimalPrecision = evt.newValue; });
        }

        private void BuildAlignButtons(Parts parts)
        {
            var theTarget = parts.Target;
            var exData = parts.Settings;
            var stage = parts.Stage;

            var alignToParentButton = parts.Tree.Q<Button>("alignToParent");
            alignToParentButton.clicked += () =>
            {
                ApplyToTargets(t =>
                {
                    if (t.parent == null) return;
                    t.position = t.parent.position.Clean();
                }, "Align to Parent");
                CleanWorldTransforms();
                CleanField(parts);
            };

            var alignModeField = parts.Tree.Q<EnumField>("alignMode");
            alignModeField.tooltip = "label.enhanced_transform_inspector.align_mode".S();
            alignModeField.SetValueWithoutNotify(AlignModeSave);
            alignModeField.RegisterValueChangedCallback(evt =>
            {
                if (evt.newValue is not AlignMode mode) return;
                AlignModeSave = mode;
            });

            var alignToGroundButton = parts.Tree.Q<Button>("alignToGround");
            alignToGroundButton.clicked += () =>
            {
                ApplyToTargets(t => AlignToGround(t, AlignModeSave), "Align to Ground");
                CleanWorldTransforms();
                CleanField(parts);
            };

            var clearParentButton = parts.Tree.Q<Button>("clearParent");
            clearParentButton.clicked += () =>
            {
                if (stage != null) return;
                ApplyToTargets(t => t.SetParent(null, true), "Clear Parent");
            };
            clearParentButton.schedule.Execute(() =>
            {
                if (theTarget == null) return;
                clearParentButton.SetEnabled(theTarget.parent != null && stage == null && !exData.lockTransform);
            }).Every(500);
        }

        private void BuildUtilityButtons(Parts parts)
        {
            var openHelpButton = parts.Tree.Q<IconButton>("openHelp");
            if (EditorGUIUtility.FindTexture("_Help") is { } helpIcon)
                openHelpButton.style.backgroundImage = helpIcon;
            openHelpButton.clicked += TransformHelpWindow.Open;

            var lockTransformButton = parts.Tree.Q<IconButton>("lockTransform");
            lockTransformButton.SetValueWithoutNotify(parts.Settings.lockTransform);
            lockTransformButton.RegisterValueChangedCallback(evt =>
            {
                parts.Settings.lockTransform = evt.newValue;
                UpdateLockTransformToggle(parts);
            });
        }

        private void UpdateLockTransformToggle(Parts parts)
        {
            var lockTransformButton = parts.Tree.Q<IconButton>("lockTransform");
            var icon = ToolkitIcons.Load(parts.Settings.lockTransform ? "lock" : "unlock");
            if (icon != null)
                lockTransformButton.style.backgroundImage = icon;

            lockTransformButton.tooltip = (parts.Settings.lockTransform
                ? "label.enhanced_transform_inspector.unlock_transform"
                : "label.enhanced_transform_inspector.lock_transform").S();

            foreach (var name in LockedElementNames)
                parts.Tree.Q(name)?.SetEnabled(!parts.Settings.lockTransform);
        }
    }
}
