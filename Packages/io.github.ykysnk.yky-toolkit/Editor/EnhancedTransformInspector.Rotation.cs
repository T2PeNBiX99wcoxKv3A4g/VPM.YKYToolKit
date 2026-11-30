using UnityEditor;
using UnityEngine;

namespace io.github.ykysnk.ykyToolkit.Editor
{
    public partial class EnhancedTransformInspector
    {
        private const string LocalEulerAnglesHint = "m_LocalEulerAnglesHint";

        /// <summary>
        ///     The hint of the active target, used to show the angles that were entered instead of the equivalent set
        ///     read back out of the quaternion.
        /// </summary>
        private SerializedProperty? _localEulerHint;

        /// <summary>The property belongs to this editor's SerializedObject, so it is dropped with the editor.</summary>
        private void ReleaseRotationHint() => _localEulerHint = null;

        /// <summary>
        ///     The angles to show for the local rotation. Unity keeps the numbers that were entered in
        ///     m_LocalEulerAnglesHint and only trusts them while they still describe the quaternion, so a rotation
        ///     entered as (180, 90, 0) keeps showing those numbers instead of the (0, 270, 180) that reading the
        ///     quaternion back gives. This is the same rule Unity's own rotation field follows.
        /// </summary>
        private Vector3 ShownLocalEuler(Transform transform)
        {
            // The hint is written through its own SerializedObject, so this one has to be refreshed before reading it.
            serializedObject.Update();

            var hint = _localEulerHint != null ? _localEulerHint.vector3Value : transform.localEulerAngles;
            return IsSameRotation(hint, transform.localRotation) ? hint : transform.localEulerAngles;
        }

        /// <summary>Writes local Euler angles together with the hint that remembers them.</summary>
        private static void SetLocalEuler(Transform transform, Vector3 euler)
        {
            ApplyVector3WhenChanged(transform.localEulerAngles, euler, v => transform.localEulerAngles = v);
            WriteLocalEulerHint(transform, euler);
        }

        /// <summary>Writes world Euler angles, then lets the hint follow the local rotation that comes out of them.</summary>
        private static void SetWorldEuler(Transform transform, Vector3 euler)
        {
            ApplyVector3WhenChanged(transform.eulerAngles, euler, v =>
            {
                transform.eulerAngles = v;
                RefreshLocalEulerHint(transform);
            });
        }

        private static void RefreshLocalEulerHint(Transform transform) =>
            WriteLocalEulerHint(transform, transform.localEulerAngles);

        /// <summary>
        ///     m_LocalEulerAnglesHint has no API besides its SerializedProperty. The transform's undo state is recorded
        ///     by the caller before the rotation is written, so this adds no undo step of its own.
        /// </summary>
        private static void WriteLocalEulerHint(Transform transform, Vector3 euler)
        {
            using var serialized = new SerializedObject(transform);
            var hint = serialized.FindProperty(LocalEulerAnglesHint);
            if (hint == null || hint.vector3Value == euler) return;
            hint.vector3Value = euler;
            serialized.ApplyModifiedPropertiesWithoutUndo();
        }
    }
}
