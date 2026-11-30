using System.Linq;
using System.Reflection;
using io.github.ykysnk.utils.Extensions;
using UnityEditor;
using UnityEngine;
using UnityEngine.UIElements;

namespace io.github.ykysnk.ykyToolkit.Editor.UIElements
{
    /// <summary>
    ///     Edits a rotation that Unity stores as a Quaternion, showing and writing Euler angles the way Unity's own
    ///     Transform inspector does: the entered angles are kept in the Euler hint beside the rotation and shown again
    ///     while they still describe it.
    ///     <para>
    ///         The element implements <see cref="INotifyValueChanged{T}" /> for the Quaternion, so a
    ///         binding-path="m_LocalRotation" resolves into a normal binding instead of being rejected as a Vector3
    ///         field that does not match a Quaternion property. The value that is displayed and typed stays Euler
    ///         angles; the binding hands the Quaternion over and asks for it back.
    ///     </para>
    /// </summary>
    public class EulerRotationField : Vector3FieldExtra, INotifyValueChanged<Quaternion>
    {
        private const string BindEventTypeName = "UnityEditor.UIElements.SerializedPropertyBindEvent";
        private const string BindPropertyName = "bindProperty";

        private static readonly PropertyInfo? BindPropertyInfo = FindBindProperty();

        // A SerializedProperty is invalidated by the next SerializedObject.Update(), so only the object and the paths
        // are kept and the properties are looked up again whenever one is needed.
        private SerializedObject? _serializedObject;
        private string _rotationPath = EulerRotation.LocalRotationProperty;
        private string _hintPath = EulerRotation.LocalEulerHintProperty;
        private bool _editing;

        /// <summary>
        ///     Counts the nested writes of this field. A composite field can report a change for a value that was just
        ///     given to it, and turning that into another edit applies the same rotation again, without end.
        /// </summary>
        private int _applying;

        public EulerRotationField()
        {
            RegisterCallback<FocusInEvent>(_ => _editing = true);
            RegisterCallback<FocusOutEvent>(_ =>
            {
                _editing = false;

                // A delayed axis field applies its text while the focus is leaving, so the value is refreshed on the
                // next update instead of here: showing the old value first would wipe the text that is being applied.
                schedule.Execute(() => Refresh(true)).ExecuteLater(0);
            });
            RegisterCallback<DetachFromPanelEvent>(_ => Release());

            // The element is both a Vector3 field and a Quaternion field, so the generic RegisterValueChangedCallback
            // cannot pick a type: the Euler edits are the ChangeEvent<Vector3> ones.
            RegisterCallback<ChangeEvent<Vector3>>(OnValueChanged);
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
            set => _hintPath = value;
        }

        /// <summary>Binds the field to a rotation property, and to the hint beside it when there is one.</summary>
        public void Bind(SerializedProperty rotation)
        {
            _serializedObject = rotation.serializedObject;
            _rotationPath = rotation.propertyPath;
            Refresh(true);
        }

        /// <summary>Shows the current value again, for example after the rotation was changed from elsewhere.</summary>
        public void RefreshValue() => Refresh(true);

        /// <summary>The Quaternion the bindings read; what is shown is the Euler angles of the same rotation.</summary>
        Quaternion INotifyValueChanged<Quaternion>.value
        {
            get => Quaternion.Euler(value);
            set => Show(value);
        }

        void INotifyValueChanged<Quaternion>.SetValueWithoutNotify(Quaternion newValue) => Show(newValue);

        private void Show(Quaternion rotation)
        {
            if (_editing || _applying > 0) return;

            var hint = FindHint()?.vector3Value ?? rotation.eulerAngles;
            var shown = EulerRotation.Shown(rotation, hint).Clean();
            if (EulerRotation.IsSame(value, shown)) return;

            SetShown(shown);
        }

        /// <summary>Writes the displayed angles, ignoring any change event the composite field reports for it.</summary>
        private void SetShown(Vector3 shown)
        {
            _applying++;

            try
            {
                SetValueWithoutNotify(shown);
            }
            finally
            {
                _applying--;
            }
        }

        private SerializedProperty? FindRotation() => _serializedObject?.FindProperty(_rotationPath);

        private SerializedProperty? FindHint() =>
            string.IsNullOrEmpty(_hintPath) ? null : _serializedObject?.FindProperty(_hintPath);

        private void Release() => _serializedObject = null;

        /// <summary>
        ///     The binding pass raises an internal event for elements it binds itself; that event carries the property
        ///     of this element's binding-path, which is where the hint is found.
        /// </summary>
        protected override void ExecuteDefaultActionAtTarget(EventBase evt)
        {
            base.ExecuteDefaultActionAtTarget(evt);

            if (BindPropertyInfo == null || !BindPropertyInfo.DeclaringType!.IsInstanceOfType(evt)) return;
            if (BindPropertyInfo.GetValue(evt) is SerializedProperty property) Bind(property);
        }

        private static PropertyInfo? FindBindProperty()
        {
            var type = typeof(EditorWindow).Assembly.GetType(BindEventTypeName);
            return type?.GetProperty(BindPropertyName,
                BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
        }

        private void Refresh(bool force)
        {
            var serialized = _serializedObject;
            if (serialized == null || _applying > 0 || (_editing && !force)) return;

            serialized.Update();

            // The properties are looked up after the update: updating a SerializedObject invalidates the ones taken
            // from it before.
            var rotation = FindRotation();
            if (rotation == null) return;

            var hint = FindHint()?.vector3Value ?? rotation.quaternionValue.eulerAngles;
            var shown = EulerRotation.Shown(rotation.quaternionValue, hint).Clean();
            if (!force && EulerRotation.IsSame(value, shown)) return;

            SetShown(shown);
        }

        private void OnValueChanged(ChangeEvent<Vector3> evt)
        {
            // Delayed axis fields commit their text when the field loses focus, which happens after the focus event,
            // so an edit does not have to be made while the field still counts as focused.
            if (_applying > 0) return;
            Apply(evt.previousValue.Clean(), evt.newValue.Clean());
        }

        /// <summary>
        ///     Applies only the axes that were edited, so a selection of several objects keeps the differences between
        ///     them, and writes the rotation and its hint through the serialized properties, which is what records the
        ///     undo step and the prefab override.
        /// </summary>
        private void Apply(Vector3 previous, Vector3 next)
        {
            var serialized = _serializedObject;
            if (serialized == null || _applying > 0) return;

            _applying++;

            try
            {
                if (DecimalPrecision > -1)
                {
                    previous = previous.Round(DecimalPrecision);
                    next = next.Round(DecimalPrecision);
                }

                var xChanged = !Mathf.Approximately(previous.x, next.x);
                var yChanged = !Mathf.Approximately(previous.y, next.y);
                var zChanged = !Mathf.Approximately(previous.z, next.z);
                if (!xChanged && !yChanged && !zChanged) return;

                var targets = serialized.targetObjects.OfType<Transform>().ToArray();
                if (targets.Length == 0) return;

                Undo.IncrementCurrentGroup();
                var group = Undo.GetCurrentGroup();
                Undo.SetCurrentGroupName("Set Local Rotation");

                foreach (var transform in targets)
                    Write(transform, next, xChanged, yChanged, zChanged);

                Undo.CollapseUndoOperations(group);

                Refresh(true);
            }
            finally
            {
                _applying--;
            }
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
