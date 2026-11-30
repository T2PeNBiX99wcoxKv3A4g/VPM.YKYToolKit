using System;
using io.github.ykysnk.utils.Editor;
using io.github.ykysnk.utils.Editor.UIElements;
using io.github.ykysnk.utils.Extensions;
using UnityEditor;
using UnityEngine;

namespace io.github.ykysnk.ykyToolkit.Editor
{
    public partial class EnhancedTransformInspector
    {
        /// <summary>
        ///     Whether two sets of Euler angles describe the same rotation. Euler angles are not unique (several sets
        ///     describe one rotation, especially at gimbal lock), so the numbers have to be compared by the rotation
        ///     they produce, the same way Unity's own Transform inspector compares them with its Euler hint.
        /// </summary>
        private static bool IsSameRotation(Vector3 a, Vector3 b) => EulerRotation.IsSame(a, b);

        /// <summary>
        ///     The world angles to show, in the -180..180 range people read rotations in instead of the 0..360 range
        ///     the Euler angles come back as. Reading Euler angles back out of a quaternion also leaves noise such as
        ///     45.00001, which fills the whole input, so the displayed angles are rounded to 0.0001 degrees.
        /// </summary>
        private static Vector3 ShownWorldEuler(Vector3 euler)
        {
            var signed = SignedAngles(euler);
            return new(RoundAngle(signed.x), RoundAngle(signed.y), RoundAngle(signed.z));
        }

        /// <summary>Maps the angles into -180..180. A half turn keeps its positive sign, so it reads as 180.</summary>
        private static Vector3 SignedAngles(Vector3 euler) =>
            new(ToSignedAngle(euler.x), ToSignedAngle(euler.y), ToSignedAngle(euler.z));

        /// <summary>
        ///     Maps an angle into -180..180. A half turn keeps its positive sign, so it reads as 180 rather than -180.
        /// </summary>
        private static float ToSignedAngle(float value)
        {
            var signed = Mathf.Repeat(value + 180f, 360f) - 180f;
            return Mathf.Approximately(signed, -180f) ? 180f : signed;
        }

        private static float RoundAngle(float value) => Mathf.Round(value * 10000f) / 10000f;

        /// <summary>
        ///     Shows a vector without replacing numbers that already describe it. <see cref="Vector3" /> compares
        ///     approximately, so a value that only differs in float noise does not fire a change.
        /// </summary>
        private static void SetVectorWithoutNotify(Vector3FieldExtra? field, Vector3 value)
        {
            if (field == null) return;
            var clean = value.Clean();
            if (field.value == clean) return;
            field.SetValueWithoutNotify(clean);
        }

        /// <summary>
        ///     Refreshes a rotation field from the transform without replacing numbers that already describe that
        ///     rotation. Reading the Euler angles back from the quaternion can return a different but equivalent set,
        ///     which would make the value jump right after it was entered.
        /// </summary>
        private static void SetEulerWithoutNotify(Vector3FieldExtra? field, Vector3 euler)
        {
            if (field == null || IsSameRotation(field.value, euler)) return;
            field.SetValueWithoutNotify(euler);
        }

        /// <summary>
        ///     Shows <paramref name="euler" /> as the value that was just entered, unless rounding changed the
        ///     rotation, in which case the transform's own angles are shown instead.
        /// </summary>
        private static void SetEulerShown(Vector3FieldExtra field, Vector3 euler, Vector3 actual) =>
            field.SetValueWithoutNotify(IsSameRotation(euler, actual) ? euler.Clean() : actual.Clean());

        internal static void ApplyVector3WhenChanged(Vector3 prev, Vector3 next, Action<Vector3> after)
        {
            var xChanged = !Mathf.Approximately(prev.x, next.x);
            var yChanged = !Mathf.Approximately(prev.y, next.y);
            var zChanged = !Mathf.Approximately(prev.z, next.z);
            if (!xChanged && !yChanged && !zChanged) return;

            var v = prev;
            if (xChanged) v.x = next.x;
            if (yChanged) v.y = next.y;
            if (zChanged) v.z = next.z;
            after(v);
        }

        private void CleanTransforms(float threshold = 0.0001f)
        {
            if (AnimationMode.InAnimationMode()) return;

            foreach (var obj in targets)
            {
                if (obj == null || obj is not Transform t) continue;

                Undo.RecordObject(t, "Clean Transform");

                var exData = EnhancedTransformSettingsAccessor.Get(t);
                var newPosition = t.localPosition.Clean(threshold);
                var newRotation = t.localEulerAngles.Clean(threshold);
                var newScale = t.localScale.Clean(threshold);

                if (exData.positionDecimalPrecision > -1)
                    newPosition = newPosition.Round(exData.positionDecimalPrecision);

                if (exData.rotationDecimalPrecision > -1)
                    newRotation = newRotation.Round(exData.rotationDecimalPrecision);

                if (exData.scaleDecimalPrecision > -1)
                    newScale = newScale.Round(exData.scaleDecimalPrecision);

                // https://issuetracker.unity3d.com/issues/prefab-mode-in-context-in-the-hierarchy-disappears-when-undoing-the-changes
                // Before 6000.0.40f1, undoing the changes in the prefab context view of nested Prefab (Like Variant) makes "Prefab Mode in Context" disappear
                // If also installed Editor Patcher with auto fix prefab override, Clean Transform without check will trigger prefab override fix
                // So only set transform when clean transform is actually changed values
                ApplyVector3WhenChanged(t.localPosition, newPosition, v => t.localPosition = v);

                // Cleaning float noise must not replace the angles that were entered, but rounding them changes
                // the numbers the field should show, so only the rounding case updates the hint.
                ApplyVector3WhenChanged(t.localEulerAngles, newRotation, v =>
                {
                    t.localEulerAngles = v;
                    if (exData.rotationDecimalPrecision > -1) EulerRotation.WriteHint(t, SignedAngles(v));
                });

                ApplyVector3WhenChanged(t.localScale, newScale, v => t.localScale = v);
            }
        }

        private void CleanWorldTransforms(float threshold = 0.0001f)
        {
            if (AnimationMode.InAnimationMode()) return;

            foreach (var obj in targets)
            {
                if (obj == null || obj is not Transform t) continue;

                Undo.RecordObject(t, "Clean World Transform");

                var exData = EnhancedTransformSettingsAccessor.Get(t);
                var newPosition = t.position.Clean(threshold);
                var newRotation = t.eulerAngles.Clean(threshold);
                var newScale = t.lossyScale.Clean(threshold);

                if (exData.positionDecimalPrecision > -1)
                    newPosition = newPosition.Round(exData.positionDecimalPrecision);

                if (exData.rotationDecimalPrecision > -1)
                    newRotation = newRotation.Round(exData.rotationDecimalPrecision);

                if (exData.scaleDecimalPrecision > -1)
                    newScale = newScale.Round(exData.scaleDecimalPrecision);

                ApplyVector3WhenChanged(t.position, newPosition, v => t.position = v);
                ApplyVector3WhenChanged(t.eulerAngles, newRotation, v =>
                {
                    t.eulerAngles = v;
                    if (exData.rotationDecimalPrecision > -1) EulerRotation.RefreshHint(t);
                });
                ApplyVector3WhenChanged(t.lossyScale, newScale, v => t.SetLossyScale(v));
            }
        }

        private void ApplyToTargets(Action<Transform> action, string undoMessage)
        {
            Undo.RecordObjects(targets, undoMessage);

            foreach (var obj in targets)
                if (obj != null && obj is Transform t)
                    action(t);
        }

        private void ApplyToTargetsInChanged(Vector3 prev, Vector3 next, Func<Transform, Vector3> before,
            Action<Transform, Vector3> after,
            string undoMessage)
        {
            var xChanged = !Mathf.Approximately(prev.x, next.x);
            var yChanged = !Mathf.Approximately(prev.y, next.y);
            var zChanged = !Mathf.Approximately(prev.z, next.z);
            if (!xChanged && !yChanged && !zChanged) return;

            ApplyToTargets(t =>
            {
                var v = before(t);
                var old = v;
                if (xChanged) v.x = next.x;
                if (yChanged) v.y = next.y;
                if (zChanged) v.z = next.z;
                ApplyVector3WhenChanged(old, v, v2 => after(t, v2));
            }, undoMessage);
        }
    }
}