using io.github.ykysnk.utils.Editor.UIElements;
using io.github.ykysnk.utils.Extensions;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.UIElements;

namespace io.github.ykysnk.ykyToolkit.Editor
{
    public partial class EnhancedTransformInspector
    {
        /// <summary>
        ///     What the field builders share. The inspector body is split across partial files, so the elements,
        ///     the target and its settings travel in one place instead of through a dozen parameters.
        /// </summary>
        private sealed class Parts
        {
            public VisualElement Tree = null!;
            public Transform Target = null!;
            public EnhancedTransformSettingsAccessor Settings = null!;
            public PrefabStage? Stage;

            public Vector3FieldExtra Position = null!;
            public Vector3FieldExtra GlobalPosition = null!;
            public EulerRotationField Rotation = null!;
            public Vector3FieldExtra GlobalRotation = null!;
            public Vector3FieldExtra Scale = null!;
            public Vector3FieldExtra LossyScale = null!;

            // The world values are not serialized properties, so the per-frame refresh has to leave the field alone
            // while the user is typing into it.
            public bool GlobalPositionEditing;
            public bool GlobalRotationEditing;
            public bool ScaleEditing;
            public bool LossyScaleEditing;

            // Kept for the once-per-second prefab override check, which needs the same properties on every run.
            public SerializedProperty? PositionProperty;
            public SerializedProperty? RotationProperty;
            public SerializedProperty? EulerAnglesHintProperty;
            public SerializedProperty? ScaleProperty;
        }

        private static void CleanField(Parts parts)
        {
            parts.Position.value = parts.Position.value.Clean();
            parts.Rotation.value = parts.Rotation.value.Clean();
            parts.Scale.value = parts.Scale.value.Clean();
        }
    }
}
