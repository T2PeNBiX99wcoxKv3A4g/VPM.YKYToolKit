using UnityEditor;
using UnityEngine;

namespace io.github.ykysnk.ykyToolkit.Editor
{
    /// <summary>
    ///     Reads and writes a rotation that is stored as a Quaternion, together with the Euler hint Unity keeps beside
    ///     it (m_LocalEulerAnglesHint on a Transform). The hint is what makes the angles that were entered come back
    ///     unchanged: reading Euler angles out of a quaternion can return a different but equivalent set, so a
    ///     rotation entered as (180, 90, 0) would show up as (0, 270, 180) without it. Unity's own rotation field
    ///     follows the same rule.
    /// </summary>
    internal static class EulerRotation
    {
        internal const string LocalRotationProperty = "m_LocalRotation";
        internal const string LocalEulerHintProperty = "m_LocalEulerAnglesHint";

        private const float SameRotationTolerance = 0.999999f;

        /// <summary>Whether two sets of Euler angles describe the same rotation.</summary>
        internal static bool IsSame(Vector3 a, Vector3 b) =>
            Mathf.Abs(Quaternion.Dot(Quaternion.Euler(a), Quaternion.Euler(b))) > SameRotationTolerance;

        /// <summary>Whether a set of Euler angles still describes the rotation it was entered for.</summary>
        internal static bool IsSame(Vector3 euler, Quaternion rotation) =>
            Mathf.Abs(Quaternion.Dot(Quaternion.Euler(euler), rotation)) > SameRotationTolerance;

        /// <summary>The angles to show: the hint while it still describes the rotation, otherwise the quaternion's.</summary>
        internal static Vector3 Shown(Quaternion rotation, Vector3 hint) =>
            IsSame(hint, rotation) ? hint : rotation.eulerAngles;

        /// <summary>
        ///     Writes local Euler angles and the hint that remembers them, so the numbers stay on screen. The caller
        ///     records the undo state of the transform, this does not add an undo step of its own.
        /// </summary>
        internal static void SetLocal(Transform transform, Vector3 euler)
        {
            EnhancedTransformInspector.ApplyVector3WhenChanged(transform.localEulerAngles, euler,
                v => transform.localEulerAngles = v);
            WriteHint(transform, euler);
        }

        /// <summary>Writes world Euler angles, then lets the hint follow the local rotation that comes out of them.</summary>
        internal static void SetWorld(Transform transform, Vector3 euler)
        {
            EnhancedTransformInspector.ApplyVector3WhenChanged(transform.eulerAngles, euler, v =>
            {
                transform.eulerAngles = v;
                WriteHint(transform, transform.localEulerAngles);
            });
        }

        internal static void RefreshHint(Transform transform) => WriteHint(transform, transform.localEulerAngles);

        /// <summary>
        ///     The hint only has a SerializedProperty API. The transform's undo state is recorded by the caller before
        ///     the rotation is written, so no undo step is added here.
        /// </summary>
        internal static void WriteHint(Transform transform, Vector3 euler)
        {
            using var serialized = new SerializedObject(transform);
            var hint = serialized.FindProperty(LocalEulerHintProperty);
            if (hint == null || hint.vector3Value == euler) return;
            hint.vector3Value = euler;
            serialized.ApplyModifiedPropertiesWithoutUndo();
        }
    }
}
