using System.Linq;
using io.github.ykysnk.utils.Editor;
using io.github.ykysnk.utils.Extensions;
using UnityEditor;
using UnityEngine;
using UnityEngine.UIElements;

namespace io.github.ykysnk.ykyToolkit.Editor
{
    public partial class EnhancedTransformInspector
    {
        /// <summary>
        ///     Euler angles are not unique, so an edit starts from the numbers the field shows when those still
        ///     describe the transform's rotation, the same way Unity's own transform inspector uses its Euler hint.
        /// </summary>
        private Vector3 LocalEulerForEdit(Transform t, Vector3 shown) =>
            t == target && IsSameRotation(shown, t.localEulerAngles) ? shown : t.localEulerAngles;

        /// <inheritdoc cref="LocalEulerForEdit" />
        private Vector3 GlobalEulerForEdit(Transform t, Vector3 shown) =>
            t == target && IsSameRotation(shown, t.eulerAngles) ? shown : t.eulerAngles;

        private void BuildRotationFields(Parts parts)
        {
            var theTarget = parts.Target;
            var exData = parts.Settings;
            var stage = parts.Stage;
            var rotationField = parts.Rotation;
            var globalRotationField = parts.GlobalRotation;

            rotationField.DecimalPrecision = exData.rotationDecimalPrecision;
            if (parts.RotationProperty != null) rotationField.Bind(parts.RotationProperty);
            globalRotationField.SetValueWithoutNotify(ShownWorldEuler(theTarget.eulerAngles));

            // The field's own value is already the new one when the change callback runs, so the caller passes the
            // value that was shown before the edit.
            Vector3FieldApplyParsedInput(rotationField, t => t.localEulerAngles,
                (t, newVector) => EulerRotation.SetLocal(t, newVector), () =>
                {
                    CleanTransforms();
                    rotationField.RefreshValue();

                    if (target is Transform current)
                        SetEulerWithoutNotify(globalRotationField, ShownWorldEuler(current.eulerAngles));
                }, t => LocalEulerForEdit(t, rotationField.value));
            Vector3FieldApplyParsedInput(globalRotationField, t => t.eulerAngles,
                (t, newVector) => EulerRotation.SetWorld(t, newVector), () =>
                {
                    CleanTransforms();
                    rotationField.RefreshValue();
                }, t => GlobalEulerForEdit(t, globalRotationField.value));

            // The rotation is applied by the field itself (it writes m_LocalRotation and the Euler hint); this only
            // refreshes what depends on it. The element answers to both Vector3 and Quaternion, so the event type is
            // named instead of using RegisterValueChangedCallback.
            rotationField.RegisterCallback<ChangeEvent<Vector3>>(evt =>
            {
                if (theTarget == null) return;
                if (!stage?.IsPartOfPrefabContents(theTarget.gameObject) ?? false) return;

                var next = evt.newValue.Clean();

                if (exData.rotationDecimalPrecision > -1)
                    next = next.Round(exData.rotationDecimalPrecision);

                CleanTransforms();

                rotationField.SetValueWithoutNotify(next);
                SetEulerWithoutNotify(globalRotationField, ShownWorldEuler(theTarget.eulerAngles));
            });

            rotationField.CopyButton.clicked += () =>
                EditorGUIUtility.systemCopyBuffer = FormatVector3LikeUnity(rotationField.value);
            rotationField.PasteButton.clicked += PasteLocalRotation;
            rotationField.schedule.Execute(() =>
                    rotationField.PasteButton.SetEnabled(!exData.lockTransform &&
                                                         (TryParseUnityVector3(EditorGUIUtility.systemCopyBuffer,
                                                              out _) ||
                                                          TryParseUnityQuaternion(EditorGUIUtility.systemCopyBuffer,
                                                              out _))))
                .Every(100);

            // The field binds to a Quaternion through its explicit interface, so Unity does not put its own property
            // menu on it. Both of the entries Unity offers for a rotation are here, next to the path and the search.
            AttachPropertyContextMenu(rotationField,
                () => parts.RotationProperty,
                () => !exData.lockTransform &&
                      (TryParseUnityVector3(EditorGUIUtility.systemCopyBuffer, out _) ||
                       TryParseUnityQuaternion(EditorGUIUtility.systemCopyBuffer, out _)),
                () => PasteLocalRotation(),
                (L10n.Tr("Copy Euler Angles"),
                    () => EditorGUIUtility.systemCopyBuffer = FormatVector3LikeUnity(rotationField.value)),
                (L10n.Tr("Copy Quaternion"),
                    () => EditorGUIUtility.systemCopyBuffer = FormatQuaternionLikeUnity(theTarget.localRotation)));

            globalRotationField.RegisterCallback<FocusInEvent>(_ => parts.GlobalRotationEditing = true);
            globalRotationField.RegisterCallback<FocusOutEvent>(_ => parts.GlobalRotationEditing = false);

            globalRotationField.schedule.Execute(() =>
            {
                if (theTarget == null || stage == null) return;
                globalRotationField.SetEnabled(
                    stage.IsPartOfPrefabContents(theTarget.gameObject) && !exData.lockTransform);
            }).Every(500);

            globalRotationField.RegisterValueChangedCallback(evt =>
            {
                if (theTarget == null) return;
                if (!stage?.IsPartOfPrefabContents(theTarget.gameObject) ?? false) return;

                var prev = evt.previousValue.Clean();
                var next = evt.newValue.Clean();

                if (exData.rotationDecimalPrecision > -1)
                {
                    prev = prev.Round(exData.rotationDecimalPrecision);
                    next = next.Round(exData.rotationDecimalPrecision);
                }

                ApplyToTargetsInChanged(prev, next, t => GlobalEulerForEdit(t, prev),
                    (t, apply) => EulerRotation.SetWorld(t, apply), "Set World Rotation");

                CleanTransforms();

                rotationField.RefreshValue();
                SetEulerShown(globalRotationField, ShownWorldEuler(next), ShownWorldEuler(theTarget.eulerAngles));
            });

            globalRotationField.AddManipulator(new ContextualMenuManipulator(evt =>
            {
                evt.menu.AppendAction(L10n.Tr("Copy Euler Angles"),
                    _ => EditorGUIUtility.systemCopyBuffer = FormatVector3LikeUnity(globalRotationField.value));
                evt.menu.AppendAction(L10n.Tr("Copy Quaternion"),
                    _ => EditorGUIUtility.systemCopyBuffer = FormatQuaternionLikeUnity(theTarget.rotation));

                var canBePasteToVector3 = TryParseUnityVector3(EditorGUIUtility.systemCopyBuffer, out var pasteVector3);
                var canBePasteToQuaternion =
                    TryParseUnityQuaternion(EditorGUIUtility.systemCopyBuffer, out var pasteQuaternion);

                evt.menu.AppendAction(L10n.Tr("Paste"), _ =>
                    {
                        if (canBePasteToVector3)
                        {
                            parts.GlobalRotationEditing = true;
                            globalRotationField.value = pasteVector3;
                            parts.GlobalRotationEditing = false;
                        }
                        else if (canBePasteToQuaternion)
                            foreach (var transform in targets.OfType<Transform>())
                            {
                                if (!transform) continue;
                                Undo.RecordObject(transform, "Set World Rotation");
                                transform.rotation = pasteQuaternion;
                                EulerRotation.RefreshHint(transform);
                            }
                    },
                    canBePasteToVector3 || canBePasteToQuaternion
                        ? DropdownMenuAction.Status.Normal
                        : DropdownMenuAction.Status.Disabled);
            }));

            globalRotationField.CopyButton.clicked += () =>
                EditorGUIUtility.systemCopyBuffer = FormatVector3LikeUnity(globalRotationField.value);
            globalRotationField.PasteButton.clicked += () =>
            {
                if (TryParseUnityVector3(EditorGUIUtility.systemCopyBuffer, out var pasteVector3))
                {
                    parts.GlobalRotationEditing = true;
                    globalRotationField.value = pasteVector3;
                    parts.GlobalRotationEditing = false;
                }
                else if (TryParseUnityQuaternion(EditorGUIUtility.systemCopyBuffer, out var pasteQuaternion))
                {
                    ApplyToTargets(t =>
                    {
                        t.rotation = pasteQuaternion;
                        EulerRotation.RefreshHint(t);
                    }, "Paste World Rotation");
                    RefreshTransformFields();
                }
            };
            globalRotationField.schedule.Execute(() =>
                    globalRotationField.PasteButton.SetEnabled(!exData.lockTransform &&
                                                               (TryParseUnityVector3(
                                                                    EditorGUIUtility.systemCopyBuffer,
                                                                    out _) ||
                                                                TryParseUnityQuaternion(
                                                                    EditorGUIUtility.systemCopyBuffer,
                                                                    out _))))
                .Every(100);

            rotationField.ResetButton.clicked += () => ResetLocalRotation();
            rotationField.RandomButton.clicked += () => RandomLocalRotation();
            globalRotationField.ResetButton.clicked += () => ResetGlobalRotation();
            globalRotationField.RandomButton.clicked += () => RandomGlobalRotation();
        }

        /// <summary>Applies the clipboard to the local rotation, accepting Euler angles or a quaternion.</summary>
        private void PasteLocalRotation()
        {
            if (TryParseUnityVector3(EditorGUIUtility.systemCopyBuffer, out var pasteVector3))
            {
                ApplyToTargets(t => EulerRotation.SetLocal(t, pasteVector3), "Paste Local Rotation");
                RefreshTransformFields();
            }
            else if (TryParseUnityQuaternion(EditorGUIUtility.systemCopyBuffer, out var pasteQuaternion))
            {
                ApplyToTargets(t =>
                {
                    t.localRotation = pasteQuaternion;
                    EulerRotation.RefreshHint(t);
                }, "Paste Local Rotation");
                RefreshTransformFields();
            }
        }
    }
}
