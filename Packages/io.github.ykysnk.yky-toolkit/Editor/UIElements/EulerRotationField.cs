using System;
using System.Linq;
using System.Reflection;
using io.github.ykysnk.utils.Extensions;
using UnityEditor;
using UnityEditor.UIElements;
using UnityEngine;
using UnityEngine.UIElements;

namespace io.github.ykysnk.ykyToolkit.Editor.UIElements
{
    /// <summary>
    ///     Edits a rotation that is stored as a Quaternion by showing and writing Euler angles the way Unity's own
    ///     Transform inspector does: the entered angles are kept in the Euler hint beside the rotation and shown again
    ///     while they still describe it.
    ///     <para>
    ///         UI Toolkit has no field for a Quaternion property, so the default bindings leave a field bound to
    ///         binding-path="m_LocalRotation" empty. This field takes the property that the binding pass resolves for
    ///         it and drives its value from that property and its hint instead.
    ///     </para>
    /// </summary>
    public class EulerRotationField : Vector3FieldExtra
    {
        private const string BindEventTypeName = "UnityEditor.UIElements.SerializedPropertyBindEvent";
        private const string BindPropertyName = "bindProperty";

        private static readonly PropertyInfo? BindProperty = FindBindProperty();

        private SerializedProperty? _rotation;
        private SerializedProperty? _hint;
        private string _hintPath = EulerRotation.LocalEulerHintProperty;
        private bool _editing;
        private bool _applying;
        private bool _tracking;

        public EulerRotationField()
        {
            RegisterCallback<FocusInEvent>(_ => _editing = true);
            RegisterCallback<FocusOutEvent>(_ =>
            {
                _editing = false;

                // A rotation that changed while the field had focus was not shown, so catch up on the way out.
                Refresh(false);
            });
            RegisterCallback<DetachFromPanelEvent>(_ => Release());
            this.RegisterValueChangedCallback(OnValueChanged);
        }

        /// <summary>Digits the entered angles are rounded to when they are written, or -1 to keep them as they are.</summary>
        public int DecimalPrecision { get; set; } = -1;

        /// <summary>
        ///     Path of the property that remembers the entered angles, relative to the same SerializedObject. Clearing
        ///     it edits the rotation without a hint.
        /// </summary>
        public string HintPath
        {
            get => _hintPath;
            set
            {
                _hintPath = value;
                ResolveHint();
            }
        }

        /// <summary>Binds the field to a rotation property, and to the hint beside it when there is one.</summary>
        public void Bind(SerializedProperty rotation)
        {
            _rotation = rotation;
            ResolveHint();
            Refresh(true);
        }

        /// <summary>Shows the current value again, for example after the rotation was changed from elsewhere.</summary>
        public void RefreshValue() => Refresh(true);

        private void ResolveHint()
        {
            _hint = string.IsNullOrEmpty(_hintPath) || _rotation == null
                ? null
                : _rotation.serializedObject.FindProperty(_hintPath);
            _tracking = false;
            Track();
        }

        /// <summary>
        ///     Follows the properties through the binding updater, which is what makes a bound field show a transform
        ///     that is being dragged in the scene view while it is moving instead of once per timer.
        /// </summary>
        private void Track()
        {
            if (_tracking || _rotation == null) return;
            _tracking = true;

            this.TrackPropertyValue(_rotation, _ => Refresh(false));
            if (_hint != null) this.TrackPropertyValue(_hint, _ => Refresh(false));
        }

        private void Release()
        {
            _rotation = null;
            _hint = null;
            _tracking = false;
        }

        /// <summary>
        ///     The binding pass raises an internal event for elements it cannot bind by itself; that event carries the
        ///     property of this element's binding-path.
        /// </summary>
        protected override void ExecuteDefaultActionAtTarget(EventBase evt)
        {
            base.ExecuteDefaultActionAtTarget(evt);

            if (BindProperty == null || !BindProperty.DeclaringType!.IsInstanceOfType(evt)) return;
            if (BindProperty.GetValue(evt) is SerializedProperty property) Bind(property);
        }

        private static PropertyInfo? FindBindProperty()
        {
            var type = typeof(EditorWindow).Assembly.GetType(BindEventTypeName);
            return type?.GetProperty(BindPropertyName,
                BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
        }

        private void Refresh(bool force)
        {
            var rotation = _rotation;
            if (rotation == null || (_editing && !force)) return;

            var serializedObject = rotation.serializedObject;
            serializedObject.Update();

            showMixedValue = rotation.hasMultipleDifferentValues || _hint is { hasMultipleDifferentValues: true };

            var quaternion = rotation.quaternionValue;
            var hint = _hint?.vector3Value ?? quaternion.eulerAngles;
            var shown = EulerRotation.Shown(quaternion, hint).Clean();

            if (!force && EulerRotation.IsSame(value, shown)) return;

            _applying = true;
            SetValueWithoutNotify(shown);
            _applying = false;
        }

        private void OnValueChanged(ChangeEvent<Vector3> evt)
        {
            if (_applying || !_editing) return;
            Apply(evt.previousValue.Clean(), evt.newValue.Clean());
        }

        /// <summary>
        ///     Applies only the axes that were edited, so a selection of several objects keeps the differences between
        ///     them, and writes the rotation and its hint through the serialized properties, which is what records the
        ///     undo step and the prefab override.
        /// </summary>
        private void Apply(Vector3 previous, Vector3 next)
        {
            if (_rotation == null) return;

            if (DecimalPrecision > -1)
            {
                previous = previous.Round(DecimalPrecision);
                next = next.Round(DecimalPrecision);
            }

            var xChanged = !Mathf.Approximately(previous.x, next.x);
            var yChanged = !Mathf.Approximately(previous.y, next.y);
            var zChanged = !Mathf.Approximately(previous.z, next.z);
            if (!xChanged && !yChanged && !zChanged) return;

            var targets = _rotation.serializedObject.targetObjects.OfType<Transform>().ToArray();
            if (targets.Length == 0) return;

            Undo.IncrementCurrentGroup();
            var group = Undo.GetCurrentGroup();
            Undo.SetCurrentGroupName("Set Local Rotation");

            foreach (var transform in targets)
                Write(transform, next, xChanged, yChanged, zChanged);

            Undo.CollapseUndoOperations(group);

            Refresh(true);
        }

        private void Write(Transform transform, Vector3 next, bool xChanged, bool yChanged, bool zChanged)
        {
            using var serialized = new SerializedObject(transform);
            var rotation = serialized.FindProperty(EulerRotation.LocalRotationProperty);
            if (rotation == null) return;

            var hint = string.IsNullOrEmpty(_hintPath) ? null : serialized.FindProperty(_hintPath);
            var shown = hint != null
                ? EulerRotation.Shown(rotation.quaternionValue, hint.vector3Value)
                : rotation.quaternionValue.eulerAngles;

            var euler = shown;
            if (xChanged) euler.x = next.x;
            if (yChanged) euler.y = next.y;
            if (zChanged) euler.z = next.z;

            if (euler == shown) return;

            rotation.quaternionValue = Quaternion.Euler(euler);
            if (hint != null) hint.vector3Value = euler;

            serialized.ApplyModifiedProperties();
        }

        public new class UxmlFactory : UxmlFactory<EulerRotationField, UxmlTraits>
        {
        }

        public new class UxmlTraits : Vector3FieldExtra.UxmlTraits
        {
            private readonly UxmlStringAttributeDescription _hintPathAttr = new()
            {
                name = "hint-path"
            };

            public override void Init(VisualElement ve, IUxmlAttributes bag, CreationContext cc)
            {
                base.Init(ve, bag, cc);

                var field = (EulerRotationField)ve;
                var hintPath = _hintPathAttr.GetValueFromBag(bag, cc);
                if (!string.IsNullOrEmpty(hintPath)) field.HintPath = hintPath;
            }
        }
    }
}
