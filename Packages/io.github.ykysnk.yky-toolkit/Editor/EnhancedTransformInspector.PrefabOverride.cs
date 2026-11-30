using io.github.ykysnk.utils.Extensions;
using UnityEditor;
using UnityEngine;

namespace io.github.ykysnk.ykyToolkit.Editor
{
    public partial class EnhancedTransformInspector
    {
        // Reused by the once-per-second override check; creating a SerializedObject there every second was the
        // expensive part. It is disposed in OnDestroy.
        private SerializedProperty? _prefabTargetPosition;
        private SerializedProperty? _prefabTargetRotation;
        private SerializedProperty? _prefabTargetEulerHint;
        private SerializedProperty? _prefabTargetScale;

        private void BuildPrefabOverrideCleaner(Parts parts)
        {
            parts.Tree.schedule.Execute(() => ClearOverride(parts)).Every(1000);
            ClearOverride(parts);
        }

        private void EnsurePrefabProperties(Parts parts)
        {
            if (_prefabTargetSerializedObject != null || parts.Target == null) return;

            var prefabTarget = PrefabUtility.GetCorrespondingObjectFromSource(parts.Target);
            if (prefabTarget == null) return;

            _prefabTargetSerializedObject = new(prefabTarget);
            _prefabTargetPosition = _prefabTargetSerializedObject.FindProperty("m_LocalPosition");
            _prefabTargetRotation = _prefabTargetSerializedObject.FindProperty("m_LocalRotation");
            _prefabTargetEulerHint = _prefabTargetSerializedObject.FindProperty("m_LocalEulerAnglesHint");
            _prefabTargetScale = _prefabTargetSerializedObject.FindProperty("m_LocalScale");
        }

        /// <summary>
        ///     Drops a prefab override that no longer changes anything. The fields are edited directly on the
        ///     Transform, so the cached SerializedObject values are stale; applying pending field edits first and
        ///     then updating keeps them while refreshing the values the prefab check compares against.
        /// </summary>
        private void ClearOverride(Parts parts)
        {
            if (parts.Target == null) return;
            if (AnimationMode.InAnimationMode()) return;

            serializedObject.ApplyModifiedPropertiesWithoutUndo();
            serializedObject.Update();

            EnsurePrefabProperties(parts);
            if (_prefabTargetSerializedObject == null) return;

            var isChanged = false;

            if (parts.PositionProperty != null && _prefabTargetPosition != null &&
                parts.PositionProperty.prefabOverride &&
                parts.PositionProperty.vector3Value.IsNearly(_prefabTargetPosition.vector3Value))
            {
                PrefabUtility.RevertPropertyOverride(parts.PositionProperty, InteractionMode.AutomatedAction);
                isChanged = true;
            }

            if (parts.RotationProperty != null && _prefabTargetRotation != null &&
                parts.RotationProperty.prefabOverride &&
                Quaternion.Dot(parts.RotationProperty.quaternionValue, _prefabTargetRotation.quaternionValue) > 0.999999f)
            {
                PrefabUtility.RevertPropertyOverride(parts.RotationProperty, InteractionMode.AutomatedAction);
                isChanged = true;
            }

            if (parts.EulerAnglesHintProperty != null && _prefabTargetEulerHint != null &&
                parts.EulerAnglesHintProperty.prefabOverride &&
                parts.EulerAnglesHintProperty.vector3Value.IsNearly(_prefabTargetEulerHint.vector3Value))
            {
                PrefabUtility.RevertPropertyOverride(parts.EulerAnglesHintProperty, InteractionMode.AutomatedAction);
                isChanged = true;
            }

            if (parts.ScaleProperty != null && _prefabTargetScale != null && parts.ScaleProperty.prefabOverride &&
                parts.ScaleProperty.vector3Value.IsNearly(_prefabTargetScale.vector3Value))
            {
                PrefabUtility.RevertPropertyOverride(parts.ScaleProperty, InteractionMode.AutomatedAction);
                isChanged = true;
            }

            if (!isChanged) return;
            serializedObject.Update();
            serializedObject.ApplyModifiedPropertiesWithoutUndo();
        }
    }
}
