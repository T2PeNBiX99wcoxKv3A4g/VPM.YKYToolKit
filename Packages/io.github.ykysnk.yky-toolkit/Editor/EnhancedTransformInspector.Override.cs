using System.Collections;
using System.Linq;
using System.Reflection;
using io.github.ykysnk.utils.NonUdon;
using UnityEditor;
using UnityEditorInternal;
using UnityEngine;
using SystemType = System.Type;

namespace io.github.ykysnk.ykyToolkit.Editor
{
    public partial class EnhancedTransformInspector
    {
        private const string EnabledKey = "YKYToolkit/EnhancedTransformInspector";
        private const string CustomEditorAttributesTypeName = "UnityEditor.CustomEditorAttributes";
        private const string InspectorWindowTypeName = "UnityEditor.InspectorWindow";
        private const BindingFlags StaticNonPublic = BindingFlags.Static | BindingFlags.NonPublic;
        private const BindingFlags InstanceAny = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;

        /// <summary>Whether this inspector replaces Unity's Transform inspector; defaults to on and is stored per user.</summary>
        internal static bool IsEnabled
        {
            get => EditorPrefs.GetBool(EnabledKey, true);
            set
            {
                if (IsEnabled == value) return;
                EditorPrefs.SetBool(EnabledKey, value);
                SetOverrideRegistered(value);
                RefreshInspectors();
            }
        }

        internal static void ResetSettings() => IsEnabled = true;

        [InitializeOnLoadMethod]
        private static void ApplySavedOverrideState()
        {
            EditorApplication.playModeStateChanged -= OnPlayModeStateChanged;
            EditorApplication.playModeStateChanged += OnPlayModeStateChanged;

            // Enabled is already Unity's natural state, so only a disabled override has to be removed after the
            // custom editor table is populated.
            if (!IsEnabled) SetOverrideRegistered(false);
        }

        private static void OnPlayModeStateChanged(PlayModeStateChange state)
        {
            if (IsEnabled) return;
            if (state != PlayModeStateChange.EnteredEditMode && state != PlayModeStateChange.EnteredPlayMode) return;
            SetOverrideRegistered(false);
            RefreshInspectors();
        }

        /// <summary>
        ///     Adds or removes this type from Unity's custom editor table. The <see cref="CustomEditorAttribute" /> stays
        ///     on the class, so Unity adds the entry back whenever it rebuilds the table; removing it after the scan is
        ///     what lets the built-in Transform inspector win while the feature is off.
        /// </summary>
        private static void SetOverrideRegistered(bool registered)
        {
            var attributes = ReflectionUtils.FindType(CustomEditorAttributesTypeName);
            if (attributes == null) return;

            if (registered)
                attributes.GetMethod("Rebuild", StaticNonPublic)?.Invoke(null, null);
            else
                RemoveOverride(attributes);
        }

        private static void RemoveOverride(SystemType attributes)
        {
            // FindCustomEditorTypeByType fills the table and sets s_Initialized on its first call, so removing the
            // entry after this call is not undone by a later lazy initialization.
            attributes.GetMethod("FindCustomEditorTypeByType", StaticNonPublic)
                ?.Invoke(null, new object[]
                {
                    typeof(Transform), false
                });

            foreach (var fieldName in new[]
                     {
                         "kSCustomEditors", "kSCustomMultiEditors"
                     })
            {
                if (attributes.GetField(fieldName, StaticNonPublic)?.GetValue(null) is not IDictionary editors) continue;

                foreach (var list in editors.Values.Cast<object>().OfType<IList>())
                {
                    for (var i = list.Count - 1; i >= 0; i--)
                    {
                        if (IsOurEditor(list[i])) list.RemoveAt(i);
                    }
                }
            }
        }

        private static bool IsOurEditor(object? entry)
        {
            if (entry == null) return false;
            var inspectorType = entry.GetType().GetField("m_InspectorType", InstanceAny)?.GetValue(entry) as SystemType;
            return inspectorType == typeof(EnhancedTransformInspector);
        }

        private static void RefreshInspectors()
        {
            var refresh = ReflectionUtils.FindType(InspectorWindowTypeName)
                ?.GetMethod("RefreshInspectors", StaticNonPublic);
            if (refresh != null)
                refresh.Invoke(null, null);
            else
                ActiveEditorTracker.sharedTracker.ForceRebuild();

            InternalEditorUtility.RepaintAllViews();
        }
    }
}