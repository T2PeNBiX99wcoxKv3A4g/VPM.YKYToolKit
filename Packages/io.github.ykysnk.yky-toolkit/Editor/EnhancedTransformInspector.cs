using System.Linq;
using io.github.ykysnk.Localization.Editor;
using io.github.ykysnk.utils.Editor;
using io.github.ykysnk.utils.Editor.UIElements;
using io.github.ykysnk.utils.Extensions;
using io.github.ykysnk.utils.NonUdon;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEditor.UIElements;
using UnityEngine;
using UnityEngine.UIElements;

namespace io.github.ykysnk.ykyToolkit.Editor
{
    public enum AlignMode
    {
        Pivot,
        Bottom,
        Center
    }

    [CustomEditor(typeof(Transform))]
    [CanEditMultipleObjects]
    public partial class EnhancedTransformInspector : BasicEditor
    {
        [SerializeField] private VisualTreeAsset? uxml;

        private UnityEditor.Editor? _defaultEditor;
        private SerializedObject? _prefabTargetSerializedObject;
        private VisualElement? _root;

        private static bool IsDefaultUIExpanded
        {
            get => EditorPrefs.GetBool("YKYToolkit/TransformDefaultUIExpanded");
            set => EditorPrefs.SetBool("YKYToolkit/TransformDefaultUIExpanded", value);
        }

        private static AlignMode AlignModeSave
        {
            get => (AlignMode)EditorPrefs.GetInt("YKYToolkit/TransformAlignMode", 1);
            set => EditorPrefs.SetInt("YKYToolkit/TransformAlignMode", (int)value);
        }

        protected override void OnEnable()
        {
            Undo.undoRedoPerformed -= RefreshTransformFields;
            Undo.undoRedoPerformed += RefreshTransformFields;
        }

        private void OnDisable()
        {
            Undo.undoRedoPerformed -= RefreshTransformFields;
        }

        private void OnDestroy()
        {
            _prefabTargetSerializedObject?.Dispose();

            if (_defaultEditor != null)
                DestroyImmediate(_defaultEditor);
        }

        private void RefreshTransformFields()
        {
            if (target == null || _root == null) return;
            var theTarget = (Transform)target;

            _root.Q<Vector3FieldExtra>("position")?.SetValueWithoutNotify(theTarget.localPosition.Clean());
            _root.Q<EulerRotationField>("rotation")?.RefreshValue();
            _root.Q<Vector3FieldExtra>("scale")?.SetValueWithoutNotify(theTarget.localScale.Clean());
            _root.Q<Vector3FieldExtra>("globalPosition")?.SetValueWithoutNotify(theTarget.position.Clean());
            SetEulerWithoutNotify(_root.Q<Vector3FieldExtra>("globalRotation"), ShownWorldEuler(theTarget.eulerAngles));
            _root.Q<Vector3FieldExtra>("lossyScale")?.SetValueWithoutNotify(theTarget.lossyScale.Clean());
        }

        protected override VisualElement CreateErrorHandleInspectorGUI()
        {
            var type = ReflectionWrapper.GetType("UnityEditor.TransformInspector, UnityEditor");

            // A selection can still hold a destroyed object, and Editor.CreateEditor throws when the target list
            // contains null, so the default inspector is only created from the targets that still exist.
            if (_defaultEditor == null)
            {
                var validTargets = targets.Where(t => t != null).ToArray();
                if (validTargets.Length > 0) _defaultEditor = CreateEditor(validTargets, type);
            }

            var tree = uxml!.CloneTree();
            _root = tree;
            tree.UILocalize(false);
            YkyTheme.Apply(tree);

            // Every axis label explains that the field accepts expressions, which is where the user needs it.
            foreach (var field in tree.Query<Vector3FieldExtra>().ToList())
                AttachExpressionHint(field);

            // The link button says what pressing it does; the control itself does not know the project's localization.
            foreach (var field in tree.Query<Vector3FieldExtra>().ToList().Where(field => field.showLinkButton))
            {
                field.LinkedTooltip = "label.enhanced_transform_inspector.scale_link_disable".S();
                field.UnlinkedTooltip = "label.enhanced_transform_inspector.scale_link_enable".S();
            }

            tree.Bind(serializedObject);

            // Expressions are applied when the field is committed. Enter is handled by the axis fields; these
            // catch a click elsewhere or a focus change before the numeric field can revert the text.
            tree.RegisterCallback<PointerDownEvent>(_ => ApplyPendingExpression(), TrickleDown.TrickleDown);
            tree.RegisterCallback<FocusOutEvent>(ApplyExpressionOnFocusOut, TrickleDown.TrickleDown);
            tree.RegisterCallback<FocusOutEvent>(ApplyExpressionOnFocusOut, TrickleDown.NoTrickleDown);
            tree.RegisterCallback<FocusInEvent>(OnExpressionFocusIn, TrickleDown.TrickleDown);
            tree.RegisterCallback<FocusInEvent>(OnExpressionFocusIn, TrickleDown.NoTrickleDown);

            // A suggestion list pinned to a field would stay behind while the inspector scrolls, so close it instead.
            tree.RegisterCallback<WheelEvent>(_ => HideSuggestions());
            tree.RegisterCallback<DetachFromPanelEvent>(_ => RemoveSuggestionPopup());

            var parts = CreateParts(tree, (Transform)target);

            BuildDefaultGUI(parts);
            BuildPositionFields(parts);
            BuildRotationFields(parts);
            BuildScaleFields(parts);
            BuildWorldFieldRefresh(parts);
            BuildRowActions(parts);
            BuildHierarchyPath(parts);
            BuildPrecisionSliders(parts);
            BuildAlignButtons(parts);
            BuildUtilityButtons(parts);
            BuildPrefabOverrideCleaner(parts);

            UpdateLockTransformToggle(parts);

            return tree;
        }

        private Parts CreateParts(VisualElement tree, Transform theTarget) => new()
        {
            Tree = tree,
            Target = theTarget,
            Settings = EnhancedTransformSettingsAccessor.Get(theTarget),
            Stage = PrefabStageUtility.GetCurrentPrefabStage(),
            PositionProperty = serializedObject.FindProperty("m_LocalPosition"),
            RotationProperty = serializedObject.FindProperty("m_LocalRotation"),
            EulerAnglesHintProperty = serializedObject.FindProperty("m_LocalEulerAnglesHint"),
            ScaleProperty = serializedObject.FindProperty("m_LocalScale"),
            Position = tree.Q<Vector3FieldExtra>("position"),
            GlobalPosition = tree.Q<Vector3FieldExtra>("globalPosition"),
            Rotation = tree.Q<EulerRotationField>("rotation"),
            GlobalRotation = tree.Q<Vector3FieldExtra>("globalRotation"),
            Scale = tree.Q<Vector3FieldExtra>("scale"),
            LossyScale = tree.Q<Vector3FieldExtra>("lossyScale")
        };

        /// <summary>
        ///     Shows Unity's own Transform inspector in the collapsible section at the bottom, greyed out while the
        ///     transform is locked.
        /// </summary>
        private void BuildDefaultGUI(Parts parts)
        {
            var defaultUIFoldOut = parts.Tree.Q<Foldout>("defaultGUIFoldout");
            defaultUIFoldOut.SetValueWithoutNotify(IsDefaultUIExpanded);
            defaultUIFoldOut.RegisterValueChangedCallback(evt => IsDefaultUIExpanded = evt.newValue);

            var defaultGUI = parts.Tree.Q<IMGUIContainer>("defaultGUI");
            defaultGUI.onGUIHandler = () =>
            {
                GUI.enabled = !parts.Settings.lockTransform;
                _defaultEditor?.OnInspectorGUI();
            };
        }
    }
}
