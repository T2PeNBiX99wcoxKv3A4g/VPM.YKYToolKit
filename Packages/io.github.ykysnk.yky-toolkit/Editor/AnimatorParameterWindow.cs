using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Reflection;
using System.Text;
using io.github.ykysnk.Localization.Editor;
using io.github.ykysnk.utils.NonUdon;
using UnityEditor;
using UnityEditor.Animations;
using UnityEditor.UIElements;
using UnityEngine;
using UnityEngine.UIElements;

namespace io.github.ykysnk.ykyToolkit.Editor
{
    /// <summary>
    ///     Adds and edits root Animator parameter curves in an <see cref="AnimationClip" />. Unity stores these as float
    ///     curves on the Animator component whose property name is the parameter name; the Animation window only
    ///     exposes Float parameters, so the window makes it possible to set values at chosen frames directly.
    /// </summary>
    internal sealed class AnimatorParameterWindow : EditorWindow
    {
        private const string Title = "Animator Parameter Curves";
        private const string UxmlPath = "Packages/io.github.ykysnk.yky-toolkit/Editor/AnimatorParameterWindow.uxml";
        private const BindingFlags InstanceAny = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;

        private static readonly Type? AnimationWindowType = ReflectionUtils.FindType("UnityEditor.AnimationWindow");

        private static readonly PropertyInfo? AnimationClipProperty =
            AnimationWindowType?.GetProperty("animationClip", InstanceAny);

        private static readonly PropertyInfo? AnimationWindowStateProperty =
            AnimationWindowType?.GetProperty("state", InstanceAny);

        private static readonly PropertyInfo? AnimationWindowAnimEditorProperty =
            AnimationWindowType?.GetProperty("animEditor", InstanceAny);

        [SerializeField] private AnimationClip? clip;
        [SerializeField] private AnimatorController? controller;

        private ObjectField? _clipField;
        private Toggle? _constantToggle;
        private ObjectField? _controllerField;
        private Label? _curveCount;
        private ScrollView? _curveList;
        private Label? _emptyCurves;
        private Label? _emptyKeys;
        private IntegerField? _frameField;
        private Label? _frameInfo;
        private ScrollView? _keyList;
        private Label? _parameterHint;
        private TextField? _parameterName;
        private DropdownField? _parameterPicker;
        private Label? _selectedParameterName;
        private Label? _keysTitle;

        private string _selectedParameter = "";
        private Button? _setKey;
        private Button? _setWholeClip;
        private bool _syncing;
        private FloatField? _valueField;
        private string _lastSignature = "";
        private double _nextPollTime;
        private bool _savingClip;

        private float FrameRate => clip != null && clip.frameRate > 0f ? clip.frameRate : 60f;

        private EditorCurveBinding SelectedBinding =>
            EditorCurveBinding.FloatCurve("", typeof(Animator), _selectedParameter);

        private void OnEnable()
        {
            EditorApplication.update += PollExternalChanges;
            Undo.undoRedoPerformed += RefreshFromExternalChange;
            EditorApplication.projectChanged += RefreshFromExternalChange;
        }

        private void OnDisable()
        {
            EditorApplication.update -= PollExternalChanges;
            Undo.undoRedoPerformed -= RefreshFromExternalChange;
            EditorApplication.projectChanged -= RefreshFromExternalChange;
        }

        private void OnFocus() => RefreshFromExternalChange();

        private void CreateGUI()
        {
            var uxml = AssetDatabase.LoadAssetAtPath<VisualTreeAsset>(UxmlPath);
            if (uxml == null)
            {
                rootVisualElement.Add(new Label(UxmlPath));
                return;
            }

            var tree = uxml.CloneTree();
            tree.style.flexGrow = 1;
            tree.UILocalize(false);
            YkyTheme.Apply(tree);
            rootVisualElement.Add(tree);

            _clipField = tree.Q<ObjectField>("clip");
            _controllerField = tree.Q<ObjectField>("controller");
            _parameterPicker = tree.Q<DropdownField>("parameterPicker");
            _parameterName = tree.Q<TextField>("parameterName");
            _parameterHint = tree.Q<Label>("parameterHint");
            _selectedParameterName = tree.Q<Label>("selectedParameterName");
            _keysTitle = tree.Q<Label>("keysTitle");
            _frameField = tree.Q<IntegerField>("frame");
            _valueField = tree.Q<FloatField>("value");
            _constantToggle = tree.Q<Toggle>("constantTangent");
            _frameInfo = tree.Q<Label>("frameInfo");
            _curveList = tree.Q<ScrollView>("curveList");
            _emptyCurves = tree.Q<Label>("emptyCurves");
            _curveCount = tree.Q<Label>("curveCount");
            _keyList = tree.Q<ScrollView>("keyList");
            _emptyKeys = tree.Q<Label>("emptyKeys");
            _setWholeClip = tree.Q<Button>("setWholeClip");
            _setKey = tree.Q<Button>("setKey");

            _clipField!.objectType = typeof(AnimationClip);
            _clipField.allowSceneObjects = false;
            _clipField.RegisterValueChangedCallback(evt =>
            {
                clip = evt.newValue as AnimationClip;
                _selectedParameter = "";
                if (controller == null)
                {
                    controller = FindInitialController(clip);
                    if (_controllerField != null) _controllerField.SetValueWithoutNotify(controller);
                }

                RefreshAll();
            });

            _controllerField!.objectType = typeof(AnimatorController);
            _controllerField.allowSceneObjects = false;
            _controllerField.RegisterValueChangedCallback(evt =>
            {
                controller = evt.newValue as AnimatorController;
                RefreshControllerParameters();
                RefreshCurveList();
                UpdateParameterHint();
                RefreshKeys();
            });

            if (clip == null)
            {
                clip = FindInitialClip();
                if (clip == null) clip = Selection.activeObject as AnimationClip;
            }

            if (controller == null) controller = FindInitialController(clip);

            _clipField.SetValueWithoutNotify(clip);
            _controllerField.SetValueWithoutNotify(controller);

            _parameterName!.RegisterValueChangedCallback(evt =>
            {
                if (_syncing) return;
                SetSelectedParameter(evt.newValue);
            });

            _parameterPicker!.RegisterValueChangedCallback(evt =>
            {
                if (_syncing) return;
                SetSelectedParameter(evt.newValue);
            });

            _frameField!.value = 0;
            _valueField!.value = 0f;
            _constantToggle!.value = true;
            _frameField.RegisterValueChangedCallback(_ => UpdateFrameInfo());
            _setKey!.clicked += AddOrUpdateKey;
            _setWholeClip!.clicked += SetWholeClip;

            RefreshControllerParameters();
            RefreshAll();
        }

        internal static void Open(AnimationClip? targetClip = null, AnimatorController? targetController = null)
        {
            var window = GetWindow<AnimatorParameterWindow>();
            window.titleContent = ToolkitIcons.Content(Title, "animator-parameter-curves");
            window.minSize = new Vector2(620, 560);
            if (targetClip != null) window.clip = targetClip;
            if (targetController != null) window.controller = targetController;
            window.Show();
            // GetWindow may build the UI before the target is assigned, so push the fields into the built tree.
            if (window._clipField != null) window._clipField.SetValueWithoutNotify(window.clip);
            if (window._controllerField != null) window._controllerField.SetValueWithoutNotify(window.controller);
            window.RefreshAll();
        }

        internal static AnimationClip? GetClipFromAnimationWindow(object? window)
        {
            if (window == null) return null;
            try
            {
                return AnimationClipProperty?.GetValue(window) as AnimationClip;
            }
            catch
            {
                return null;
            }
        }

        private static object? GetStateFromAnimEditor(object? animEditor)
        {
            if (animEditor == null) return null;
            try
            {
                return animEditor.GetType().GetProperty("state", InstanceAny)?.GetValue(animEditor);
            }
            catch
            {
                return null;
            }
        }

        private static AnimationClip? FindInitialClip()
        {
            if (AnimationWindowType == null) return null;
            foreach (var window in Resources.FindObjectsOfTypeAll(AnimationWindowType))
            {
                var found = GetClipFromAnimationWindow(window);
                if (found != null) return found;
            }

            return null;
        }

        private static AnimatorController? FindInitialController(AnimationClip? targetClip)
        {
            if (AnimationWindowType != null)
            {
                foreach (var window in Resources.FindObjectsOfTypeAll(AnimationWindowType))
                {
                    var windowClip = GetClipFromAnimationWindow(window);
                    if (targetClip != null && windowClip != targetClip) continue;

                    var animator = GetAnimatorFromAnimationWindow(window);
                    var found = GetController(animator);
                    if (found != null) return found;
                }
            }

            foreach (var gameObject in Selection.gameObjects)
            {
                if (gameObject == null) continue;
                var animator = gameObject.GetComponent<Animator>();
                if (animator == null) animator = gameObject.GetComponentInParent<Animator>();
                if (animator == null) animator = gameObject.GetComponentInChildren<Animator>();
                var found = GetController(animator);
                if (found != null) return found;
            }

            return null;
        }

        private static Animator? GetAnimatorFromAnimationWindow(object window)
        {
            try
            {
                var state = AnimationWindowStateProperty?.GetValue(window);
                if (state == null)
                {
                    var animEditor = AnimationWindowAnimEditorProperty?.GetValue(window);
                    state = GetStateFromAnimEditor(animEditor);
                }

                if (state == null) return null;

                var player = state.GetType().GetProperty("activeAnimationPlayer", InstanceAny)?.GetValue(state);
                if (player is Animator animator && animator != null) return animator;

                var root = state.GetType().GetProperty("activeRootGameObject", InstanceAny)
                    ?.GetValue(state) as GameObject;
                return root != null ? root.GetComponent<Animator>() : null;
            }
            catch
            {
                return null;
            }
        }

        private static AnimatorController? GetController(Animator? animator)
        {
            if (animator == null) return null;
            var runtime = animator.runtimeAnimatorController;
            if (runtime is AnimatorController controller) return controller;
            if (runtime is AnimatorOverrideController overrideController)
                return overrideController.runtimeAnimatorController as AnimatorController;
            return null;
        }

        private void RefreshAll()
        {
            RefreshControllerParameters();
            RefreshCurveList();
            UpdateParameterHint();
            UpdateSelectedParameterLabel();
            RefreshKeys();
            UpdateFrameInfo();
            UpdateSignature();
        }

        private void RefreshFromExternalChange()
        {
            if (_curveList == null || _savingClip) return;
            RefreshAll();
        }

        private void PollExternalChanges()
        {
            if (_curveList == null) return;
            var now = EditorApplication.timeSinceStartup;
            if (now < _nextPollTime) return;
            _nextPollTime = now + 0.2;

            var signature = BuildSignature();
            if (signature == _lastSignature) return;
            _lastSignature = signature;
            RefreshControllerParameters();
            RefreshCurveList();
            UpdateParameterHint();
            UpdateSelectedParameterLabel();
            RefreshKeys();
            UpdateFrameInfo();
        }

        private void UpdateSignature() => _lastSignature = BuildSignature();

        private string BuildSignature()
        {
            var builder = new StringBuilder();
            if (controller != null)
            {
                foreach (var parameter in controller.parameters)
                {
                    builder.Append(parameter.name).Append(':').Append((int)parameter.type).Append(':')
                        .Append(parameter.defaultFloat).Append('|');
                }
            }

            builder.Append('#').Append(clip != null ? clip.GetInstanceID() : 0).Append('#');
            if (clip != null)
            {
                foreach (var binding in GetAnimatorBindings().OrderBy(binding => binding.propertyName,
                             StringComparer.Ordinal))
                {
                    builder.Append(binding.propertyName).Append('=');
                    var curve = AnimationUtility.GetEditorCurve(clip, binding);
                    if (curve == null) continue;
                    foreach (var key in curve.keys)
                    {
                        builder.Append(key.time.ToString("R", CultureInfo.InvariantCulture)).Append(',')
                            .Append(key.value.ToString("R", CultureInfo.InvariantCulture)).Append(';');
                    }

                    builder.Append('|');
                }
            }

            builder.Append('#').Append(_selectedParameter);
            return builder.ToString();
        }

        private void UpdateSelectedParameterLabel()
        {
            if (_selectedParameterName != null)
            {
                _selectedParameterName.text = string.IsNullOrEmpty(_selectedParameter)
                    ? "label.animator_parameter.no_parameter_selected".S()
                    : _selectedParameter;
            }

            if (_keysTitle != null)
            {
                _keysTitle.text = string.IsNullOrEmpty(_selectedParameter)
                    ? "label.animator_parameter.keys".S()
                    : "label.animator_parameter.keys_of".Sf(_selectedParameter);
            }
        }

        private void RefreshControllerParameters()
        {
            if (_parameterPicker == null) return;
            var names = controller != null
                ? controller.parameters.Select(p => p.name).Where(n => !string.IsNullOrEmpty(n)).Distinct().ToList()
                : new List<string>();

            _syncing = true;
            _parameterPicker.choices = names;
            var visible = names.Count > 0;
            _parameterPicker.style.display = visible ? DisplayStyle.Flex : DisplayStyle.None;
            if (visible && names.Contains(_selectedParameter)) _parameterPicker.SetValueWithoutNotify(_selectedParameter);
            _syncing = false;
        }

        private void SyncPicker()
        {
            if (_parameterPicker == null) return;
            var choices = _parameterPicker.choices;
            if (choices == null) return;
            _syncing = true;
            if (choices.Contains(_selectedParameter)) _parameterPicker.SetValueWithoutNotify(_selectedParameter);
            _syncing = false;
        }

        private void SetSelectedParameter(string? name)
        {
            _selectedParameter = name?.Trim() ?? "";
            if (_parameterName != null)
            {
                _syncing = true;
                _parameterName.SetValueWithoutNotify(_selectedParameter);
                _syncing = false;
            }

            SyncPicker();
            UpdateParameterHint();
            UpdateSelectedParameterLabel();
            RefreshCurveList();
            RefreshKeys();
            UpdateSignature();
        }

        private void UpdateFrameInfo()
        {
            if (_frameInfo == null) return;
            if (clip == null)
            {
                _frameInfo.text = "";
                return;
            }

            var frame = _frameField != null ? Mathf.Max(0, _frameField.value) : 0;
            var time = frame / FrameRate;
            _frameInfo.text = string.Format(CultureInfo.InvariantCulture,
                "label.animator_parameter.frame_info".S(), frame, time, FrameRate,
                Mathf.Max(0, clip.length));
        }

        private void UpdateParameterHint()
        {
            if (_parameterHint == null) return;
            if (controller == null)
            {
                _parameterHint.text = "label.animator_parameter.no_controller_hint".S();
                return;
            }

            if (string.IsNullOrEmpty(_selectedParameter))
            {
                _parameterHint.text = "label.animator_parameter.choose_parameter_hint".S();
                return;
            }

            var parameter = controller.parameters.FirstOrDefault(p => p.name == _selectedParameter);
            if (parameter == null)
            {
                _parameterHint.text = "label.animator_parameter.missing_parameter_hint".S();
                return;
            }

            _parameterHint.text = parameter.type == AnimatorControllerParameterType.Float
                ? "label.animator_parameter.float_hint".S()
                : "label.animator_parameter.non_float_hint".S();
        }

        private IEnumerable<EditorCurveBinding> GetAnimatorBindings()
        {
            if (clip == null) yield break;

            HashSet<string>? parameterNames = null;
            if (controller != null)
                parameterNames = new HashSet<string>(controller.parameters.Select(p => p.name));

            foreach (var binding in AnimationUtility.GetCurveBindings(clip))
            {
                if (binding.type != typeof(Animator) || !string.IsNullOrEmpty(binding.path)) continue;
                if (parameterNames != null && !parameterNames.Contains(binding.propertyName)) continue;
                yield return binding;
            }
        }

        private string SummarizeCurve(AnimationCurve? curve)
        {
            if (curve == null || curve.keys.Length == 0) return "—";
            var values = curve.keys.Select(key =>
                $"{Mathf.RoundToInt(key.time * FrameRate)}: {key.value.ToString("0.###", CultureInfo.InvariantCulture)}");
            return string.Join(", ", values);
        }

        private void RefreshCurveList()
        {
            if (_curveList == null || _emptyCurves == null || _curveCount == null) return;
            _curveList.Clear();

            var bindings = clip == null
                ? new List<EditorCurveBinding>()
                : GetAnimatorBindings().OrderBy(b => b.propertyName, StringComparer.Ordinal).ToList();
            _curveCount.text = bindings.Count.ToString();
            _emptyCurves.style.display = bindings.Count > 0 ? DisplayStyle.None : DisplayStyle.Flex;

            foreach (var binding in bindings)
            {
                var curve = clip != null ? AnimationUtility.GetEditorCurve(clip, binding) : null;
                var name = binding.propertyName;

                var row = new VisualElement();
                row.AddToClassList("anim-parameter-curve-row");
                if (string.Equals(name, _selectedParameter, StringComparison.Ordinal))
                    row.AddToClassList("anim-parameter-curve-row--selected");
                row.tooltip = "label.animator_parameter.select_curve_tooltip".S();
                row.RegisterCallback<ClickEvent>(_ => SetSelectedParameter(name));

                var nameLabel = new Label(name);
                nameLabel.AddToClassList("anim-parameter-curve-row__name");
                row.Add(nameLabel);

                var summary = new Label(SummarizeCurve(curve));
                summary.AddToClassList("anim-parameter-curve-row__summary");
                row.Add(summary);

                var remove = new Button
                {
                    text = "✕",
                    tooltip = "label.animator_parameter.remove_curve".S()
                };
                remove.AddToClassList("anim-parameter-row__button");
                remove.RegisterCallback<ClickEvent>(evt => evt.StopPropagation());
                remove.clicked += () => RemoveCurve(binding);
                row.Add(remove);

                _curveList.Add(row);
            }
        }

        private void RefreshKeys()
        {
            if (_keyList == null || _emptyKeys == null) return;
            _keyList.Clear();

            var keys = new List<Keyframe>();
            if (clip != null && !string.IsNullOrEmpty(_selectedParameter))
            {
                var curve = AnimationUtility.GetEditorCurve(clip, SelectedBinding);
                if (curve != null) keys.AddRange(curve.keys);
            }

            _emptyKeys.style.display = keys.Count > 0 ? DisplayStyle.None : DisplayStyle.Flex;

            for (var i = 0; i < keys.Count; i++)
            {
                var index = i;
                var key = keys[i];
                var row = new VisualElement();
                row.AddToClassList("anim-parameter-key-row");

                var frame = new Label(string.Format(CultureInfo.InvariantCulture,
                    "label.animator_parameter.key_frame".S(), Mathf.RoundToInt(key.time * FrameRate), key.time));
                frame.AddToClassList("anim-parameter-key-row__frame");
                row.Add(frame);

                var valueField = new FloatField("label.animator_parameter.value".S())
                {
                    value = key.value,
                    isDelayed = true
                };
                valueField.AddToClassList("anim-parameter-key-row__value");
                valueField.RegisterValueChangedCallback(evt => UpdateKeyValue(index, evt.newValue));
                row.Add(valueField);

                var remove = new Button
                {
                    text = "✕",
                    tooltip = "label.animator_parameter.remove_key".S()
                };
                remove.AddToClassList("anim-parameter-row__button");
                remove.clicked += () => RemoveKeyAt(index);
                row.Add(remove);

                _keyList.Add(row);
            }
        }

        private void AddOrUpdateKey()
        {
            if (clip == null || string.IsNullOrEmpty(_selectedParameter) || _frameField == null || _valueField == null)
                return;

            var frameRate = FrameRate;
            var frame = Mathf.Max(0, _frameField.value);
            var time = frame / frameRate;
            var value = _valueField.value;
            var binding = SelectedBinding;

            Undo.RegisterCompleteObjectUndo(clip, "Edit Animator Parameter Curve");
            var curve = AnimationUtility.GetEditorCurve(clip, binding) ?? new AnimationCurve();
            var keys = curve.keys.ToList();
            var existing = keys.FindIndex(key => Mathf.Abs(key.time - time) < 1e-4f);
            var key = existing >= 0 ? keys[existing] : new Keyframe(time, value);
            key.time = time;
            key.value = value;
            if (existing >= 0)
            {
                keys[existing] = key;
            }
            else
            {
                keys.Add(key);
            }

            keys.Sort((a, b) => a.time.CompareTo(b.time));
            var rebuilt = new AnimationCurve(keys.ToArray());
            var changedIndex = keys.FindIndex(k => Mathf.Abs(k.time - time) < 1e-4f);
            if (_constantToggle == null || _constantToggle.value)
                SetConstantTangents(rebuilt, changedIndex >= 0 ? changedIndex : 0);

            AnimationUtility.SetEditorCurve(clip, binding, rebuilt);
            SaveClip();
            RefreshCurveList();
            RefreshKeys();
        }

        private void SetWholeClip()
        {
            if (clip == null || string.IsNullOrEmpty(_selectedParameter) || _valueField == null) return;

            var binding = SelectedBinding;
            var curve = clip.length > 0f
                ? AnimationCurve.Constant(0f, clip.length, _valueField.value)
                : new AnimationCurve(new Keyframe(0f, _valueField.value));
            SetConstantTangents(curve, -1);

            Undo.RegisterCompleteObjectUndo(clip, "Edit Animator Parameter Curve");
            AnimationUtility.SetEditorCurve(clip, binding, curve);
            SaveClip();
            RefreshCurveList();
            RefreshKeys();
        }

        private static void SetConstantTangents(AnimationCurve curve, int onlyIndex)
        {
            var keys = curve.keys;
            for (var i = 0; i < keys.Length; i++)
            {
                if (onlyIndex >= 0 && i != onlyIndex) continue;
                AnimationUtility.SetKeyLeftTangentMode(curve, i, AnimationUtility.TangentMode.Constant);
                AnimationUtility.SetKeyRightTangentMode(curve, i, AnimationUtility.TangentMode.Constant);
            }
        }

        private void RemoveCurve(EditorCurveBinding binding)
        {
            if (clip == null) return;
            Undo.RegisterCompleteObjectUndo(clip, "Remove Animator Parameter Curve");
            AnimationUtility.SetEditorCurve(clip, binding, null);
            SaveClip();
            RefreshCurveList();
            if (_selectedParameter == binding.propertyName) RefreshKeys();
        }

        private void UpdateKeyValue(int index, float value)
        {
            if (clip == null || string.IsNullOrEmpty(_selectedParameter)) return;
            var binding = SelectedBinding;
            var curve = AnimationUtility.GetEditorCurve(clip, binding);
            if (curve == null || index < 0 || index >= curve.keys.Length) return;
            var key = curve.keys[index];
            if (Mathf.Approximately(key.value, value)) return;
            key.value = value;
            Undo.RegisterCompleteObjectUndo(clip, "Edit Animator Parameter Key Value");
            curve.MoveKey(index, key);
            AnimationUtility.SetEditorCurve(clip, binding, curve);
            SaveClip();
            RefreshCurveList();
        }

        private void RemoveKeyAt(int index)
        {
            if (clip == null || string.IsNullOrEmpty(_selectedParameter)) return;
            var curve = AnimationUtility.GetEditorCurve(clip, SelectedBinding);
            if (curve == null || index < 0 || index >= curve.keys.Length) return;

            var keys = curve.keys.ToList();
            keys.RemoveAt(index);
            Undo.RegisterCompleteObjectUndo(clip, "Remove Animator Parameter Key");
            if (keys.Count == 0)
                AnimationUtility.SetEditorCurve(clip, SelectedBinding, null);
            else
                AnimationUtility.SetEditorCurve(clip, SelectedBinding, new AnimationCurve(keys.ToArray()));
            SaveClip();
            RefreshCurveList();
            RefreshKeys();
        }

        private void SaveClip()
        {
            if (clip == null) return;
            _savingClip = true;
            try
            {
                EditorUtility.SetDirty(clip);
                AssetDatabase.SaveAssets();
                UpdateSignature();
            }
            finally
            {
                _savingClip = false;
            }

            Repaint();
        }

        [MenuItem("Tools/YKYToolkit/Animator Parameter Curves", false, Util.Three)]
        private static void OpenFromTools()
        {
            var selected = Selection.activeObject as AnimationClip;
            Open(selected ?? FindInitialClip());
        }

        [MenuItem("Assets/YKYToolkit/Edit Animator Parameter Curves...", false, Util.One3)]
        private static void OpenFromContext() =>
            Open(Selection.activeObject as AnimationClip);

        [MenuItem("Assets/YKYToolkit/Edit Animator Parameter Curves...", true)]
        private static bool ValidateOpenFromContext() =>
            Selection.objects.Any(o => o is AnimationClip);
    }
}