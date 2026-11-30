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
        /// <summary>
        ///     With the link on, editing one axis scales the other two by the same ratio, the way Unity's own
        ///     inspector does it. The edited axis keeps exactly the number that was typed.
        /// </summary>
        private static Vector3 LinkedScale(Parts parts, Vector3 previous, Vector3 next)
        {
            if (!parts.Scale.LinkButton.value) return next;

            var xChanged = !Mathf.Approximately(previous.x, next.x);
            var yChanged = !Mathf.Approximately(previous.y, next.y);
            var zChanged = !Mathf.Approximately(previous.z, next.z);

            var edited = xChanged ? previous.x : yChanged ? previous.y : previous.z;
            var typed = xChanged ? next.x : yChanged ? next.y : next.z;
            var ratio = !Mathf.Approximately(edited, 0f) ? typed / edited : 1f;

            if (Mathf.Approximately(ratio, 1f)) return next;

            var linked = previous * ratio;
            if (xChanged) linked.x = next.x;
            else if (yChanged) linked.y = next.y;
            else linked.z = next.z;

            return linked;
        }

        private void BuildScaleFields(Parts parts)
        {
            var theTarget = parts.Target;
            var exData = parts.Settings;
            var stage = parts.Stage;
            var scaleField = parts.Scale;
            var lossyScaleField = parts.LossyScale;

            lossyScaleField.SetValueWithoutNotify(theTarget.lossyScale);

            Vector3FieldApplyParsedInput(scaleField, t => t.localScale,
                (t, newVector) => t.localScale = LinkedScale(parts, t.localScale, newVector), () =>
                {
                    CleanTransforms();
                    scaleField.SetValueWithoutNotify(theTarget.localScale);
                    lossyScaleField.SetValueWithoutNotify(theTarget.lossyScale);
                });
            Vector3FieldApplyParsedInput(lossyScaleField, t => t.lossyScale,
                (t, newVector) => t.SetLossyScale(LinkedScale(parts, t.lossyScale, newVector)), () =>
                {
                    CleanTransforms();
                    scaleField.SetValueWithoutNotify(theTarget.localScale);
                    lossyScaleField.SetValueWithoutNotify(theTarget.lossyScale);
                });

            scaleField.RegisterCallback<FocusInEvent>(_ => parts.ScaleEditing = true);
            scaleField.RegisterCallback<FocusOutEvent>(_ => parts.ScaleEditing = false);

            scaleField.RegisterValueChangedCallback(evt =>
            {
                if (theTarget == null) return;
                if (!stage?.IsPartOfPrefabContents(theTarget.gameObject) ?? false) return;

                var prev = evt.previousValue.Clean();
                var next = LinkedScale(parts, evt.previousValue.Clean(), evt.newValue.Clean());

                if (exData.scaleDecimalPrecision > -1)
                {
                    prev = prev.Round(exData.scaleDecimalPrecision);
                    next = next.Round(exData.scaleDecimalPrecision);
                }

                ApplyToTargetsInChanged(prev, next, t => t.localScale, (t, apply) => t.localScale = apply,
                    "Set Local Scale");

                CleanTransforms();

                scaleField.SetValueWithoutNotify(theTarget.localScale.Clean());
                lossyScaleField.SetValueWithoutNotify(theTarget.lossyScale.Clean());
            });

            scaleField.CopyButton.clicked += () =>
                EditorGUIUtility.systemCopyBuffer = FormatVector3LikeUnity(scaleField.value);
            scaleField.PasteButton.clicked += () =>
            {
                if (!TryParseUnityVector3(EditorGUIUtility.systemCopyBuffer, out var pasteVector3)) return;
                scaleField.value = pasteVector3;
            };
            scaleField.schedule.Execute(() =>
                    scaleField.PasteButton.SetEnabled(!exData.lockTransform &&
                                                      TryParseUnityVector3(EditorGUIUtility.systemCopyBuffer, out _)))
                .Every(100);

            lossyScaleField.RegisterCallback<FocusInEvent>(_ => parts.LossyScaleEditing = true);
            lossyScaleField.RegisterCallback<FocusOutEvent>(_ => parts.LossyScaleEditing = false);

            lossyScaleField.schedule.Execute(() =>
            {
                if (theTarget == null || stage == null) return;
                lossyScaleField.SetEnabled(
                    stage.IsPartOfPrefabContents(theTarget.gameObject) && !exData.lockTransform);
            }).Every(500);

            lossyScaleField.RegisterValueChangedCallback(evt =>
            {
                if (theTarget == null) return;
                if (!stage?.IsPartOfPrefabContents(theTarget.gameObject) ?? false) return;

                var prev = evt.previousValue.Clean();
                var next = LinkedScale(parts, evt.previousValue.Clean(), evt.newValue.Clean());

                if (exData.scaleDecimalPrecision > -1)
                {
                    prev = prev.Round(exData.scaleDecimalPrecision);
                    next = next.Round(exData.scaleDecimalPrecision);
                }

                ApplyToTargetsInChanged(prev, next, t => t.lossyScale, (t, apply) => t.SetLossyScale(apply),
                    "Set World Lossy Scale");

                CleanTransforms();

                scaleField.SetValueWithoutNotify(theTarget.localScale.Clean());
                lossyScaleField.SetValueWithoutNotify(next);
            });

            lossyScaleField.AddManipulator(new ContextualMenuManipulator(evt =>
            {
                evt.menu.AppendAction("label.copy".S(),
                    _ => EditorGUIUtility.systemCopyBuffer = FormatVector3LikeUnity(lossyScaleField.value));
                var canBePaste = TryParseUnityVector3(EditorGUIUtility.systemCopyBuffer, out var pasteVector3);
                evt.menu.AppendAction("label.paste".S(), _ =>
                    {
                        // The field only applies to the targets while it has focus, which a menu click does not give it.
                        parts.LossyScaleEditing = true;
                        lossyScaleField.value = pasteVector3;
                        parts.LossyScaleEditing = false;
                    },
                    canBePaste ? DropdownMenuAction.Status.Normal : DropdownMenuAction.Status.Disabled);
            }));

            lossyScaleField.CopyButton.clicked += () =>
                EditorGUIUtility.systemCopyBuffer = FormatVector3LikeUnity(lossyScaleField.value);
            lossyScaleField.PasteButton.clicked += () =>
            {
                if (!TryParseUnityVector3(EditorGUIUtility.systemCopyBuffer, out var pasteVector3)) return;
                parts.LossyScaleEditing = true;
                lossyScaleField.value = pasteVector3;
                parts.LossyScaleEditing = false;
            };
            lossyScaleField.schedule.Execute(() =>
                    lossyScaleField.PasteButton.SetEnabled(!exData.lockTransform && TryParseUnityVector3(
                        EditorGUIUtility.systemCopyBuffer,
                        out _))).Every(100);

            scaleField.ResetButton.clicked += () => ResetLocalScale(parts);
            scaleField.RandomButton.clicked += () => RandomLocalScale();
            lossyScaleField.ResetButton.clicked += () => ResetGlobalScale(parts);
            lossyScaleField.RandomButton.clicked += () => RandomGlobalScale();
        }

        /// <summary>
        ///     The world values are not serialized properties, so no binding can track them. They are refreshed on the
        ///     editor update instead of on a once-a-second timer, which is what made a dragged object show up late.
        /// </summary>
        private void BuildWorldFieldRefresh(Parts parts)
        {
            void RefreshWorldFields()
            {
                if (parts.Target == null) return;
                if (!parts.ScaleEditing) SetVectorWithoutNotify(parts.Scale, parts.Target.localScale);
                if (!parts.GlobalPositionEditing) SetVectorWithoutNotify(parts.GlobalPosition, parts.Target.position);
                if (!parts.GlobalRotationEditing)
                    SetEulerWithoutNotify(parts.GlobalRotation, ShownWorldEuler(parts.Target.eulerAngles));
                if (!parts.LossyScaleEditing) SetVectorWithoutNotify(parts.LossyScale, parts.Target.lossyScale);
            }

            EditorApplication.CallbackFunction refreshWorldFields = RefreshWorldFields;
            parts.Tree.RegisterCallback<AttachToPanelEvent>(_ => EditorApplication.update += refreshWorldFields);
            parts.Tree.RegisterCallback<DetachFromPanelEvent>(_ => EditorApplication.update -= refreshWorldFields);
        }
    }
}
