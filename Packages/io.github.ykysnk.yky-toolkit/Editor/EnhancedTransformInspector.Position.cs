using io.github.ykysnk.utils.Extensions;
using io.github.ykysnk.Localization.Editor;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.UIElements;

namespace io.github.ykysnk.ykyToolkit.Editor
{
    public partial class EnhancedTransformInspector
    {
        private void BuildPositionFields(Parts parts)
        {
            var theTarget = parts.Target;
            var exData = parts.Settings;
            var stage = parts.Stage;
            var positionField = parts.Position;
            var globalPositionField = parts.GlobalPosition;

            globalPositionField.SetValueWithoutNotify(theTarget.position);

            Vector3FieldApplyParsedInput(positionField, t => t.localPosition,
                (t, newVector) => t.localPosition = newVector, () =>
                {
                    CleanTransforms();

                    if (target is Transform current)
                        globalPositionField.SetValueWithoutNotify(current.position.Clean());
                });
            Vector3FieldApplyParsedInput(globalPositionField, t => t.position,
                (t, newVector) => t.position = newVector, () =>
                {
                    CleanTransforms();

                    if (target is Transform current)
                        positionField.SetValueWithoutNotify(current.localPosition.Clean());
                });

            positionField.RegisterValueChangedCallback(evt =>
            {
                if (theTarget == null) return;
                if (!stage?.IsPartOfPrefabContents(theTarget.gameObject) ?? false) return;

                var clearVector = evt.newValue.Clean();

                if (exData.positionDecimalPrecision > -1)
                    clearVector = clearVector.Round(exData.positionDecimalPrecision);

                CleanTransforms();

                positionField.SetValueWithoutNotify(clearVector);
                globalPositionField.SetValueWithoutNotify(theTarget.position);
            });

            positionField.CopyButton.clicked += () =>
                EditorGUIUtility.systemCopyBuffer = FormatVector3LikeUnity(positionField.value);
            positionField.PasteButton.clicked += () =>
            {
                if (!TryParseUnityVector3(EditorGUIUtility.systemCopyBuffer, out var pasteVector3)) return;
                positionField.value = pasteVector3;
            };
            positionField.schedule.Execute(() =>
                    positionField.PasteButton.SetEnabled(!exData.lockTransform &&
                                                          TryParseUnityVector3(EditorGUIUtility.systemCopyBuffer, out _)))
                .Every(100);

            globalPositionField.RegisterCallback<FocusInEvent>(_ => parts.GlobalPositionEditing = true);
            globalPositionField.RegisterCallback<FocusOutEvent>(_ => parts.GlobalPositionEditing = false);

            globalPositionField.schedule.Execute(() =>
            {
                if (theTarget == null || stage == null) return;
                var shouldEnable = stage.IsPartOfPrefabContents(theTarget.gameObject);

                if (theTarget.parent != null)
                    shouldEnable = stage.mode == PrefabStage.Mode.InContext &&
                                   stage.IsPartOfPrefabContents(theTarget.parent.gameObject);

                globalPositionField.SetEnabled(shouldEnable && !exData.lockTransform);
            }).Every(500);

            globalPositionField.RegisterValueChangedCallback(evt =>
            {
                if (theTarget == null) return;
                if (!stage?.IsPartOfPrefabContents(theTarget.gameObject) ?? false) return;

                var prev = evt.previousValue.Clean();
                var next = evt.newValue.Clean();

                if (exData.positionDecimalPrecision > -1)
                {
                    prev = prev.Round(exData.positionDecimalPrecision);
                    next = next.Round(exData.positionDecimalPrecision);
                }

                ApplyToTargetsInChanged(prev, next, t => t.position, (t, apply) => t.position = apply,
                    "Set World Position");

                CleanTransforms();

                positionField.SetValueWithoutNotify(theTarget.localPosition);
                globalPositionField.SetValueWithoutNotify(next);
            });

            globalPositionField.AddManipulator(new ContextualMenuManipulator(evt =>
            {
                evt.menu.AppendAction("label.copy".S(),
                    _ => EditorGUIUtility.systemCopyBuffer = FormatVector3LikeUnity(globalPositionField.value));
                var canBePaste = TryParseUnityVector3(EditorGUIUtility.systemCopyBuffer, out var pasteVector3);
                evt.menu.AppendAction("label.paste".S(), _ =>
                    {
                        // The field only applies to the targets while it has focus, which a menu click does not give it.
                        parts.GlobalPositionEditing = true;
                        globalPositionField.value = pasteVector3;
                        parts.GlobalPositionEditing = false;
                    },
                    canBePaste ? DropdownMenuAction.Status.Normal : DropdownMenuAction.Status.Disabled);
            }));

            globalPositionField.CopyButton.clicked += () =>
                EditorGUIUtility.systemCopyBuffer = FormatVector3LikeUnity(globalPositionField.value);
            globalPositionField.PasteButton.clicked += () =>
            {
                if (!TryParseUnityVector3(EditorGUIUtility.systemCopyBuffer, out var pasteVector3)) return;
                parts.GlobalPositionEditing = true;
                globalPositionField.value = pasteVector3;
                parts.GlobalPositionEditing = false;
            };
            globalPositionField.schedule.Execute(() =>
                globalPositionField.PasteButton.SetEnabled(!exData.lockTransform && TryParseUnityVector3(
                    EditorGUIUtility.systemCopyBuffer,
                    out _))).Every(100);

            positionField.ResetButton.clicked += () => ResetLocalPosition();
            positionField.RandomButton.clicked += () => RandomLocalPosition();
            globalPositionField.ResetButton.clicked += () => ResetGlobalPosition();
            globalPositionField.RandomButton.clicked += () => RandomGlobalPosition();
        }
    }
}
