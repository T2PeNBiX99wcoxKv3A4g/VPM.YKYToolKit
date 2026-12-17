using System;
using System.Collections.Generic;
using System.Globalization;
using System.Reflection;
using io.github.ykysnk.Localization.Editor;
using io.github.ykysnk.utils;
using UnityEditor;
using UnityEngine;
using UnityEngine.SceneManagement;
using Object = UnityEngine.Object;

namespace io.github.ykysnk.ykyToolkit.Editor
{
    /// <summary>
    ///     Localization lookup with an English fallback. Keys stay usable once translations are added while the window
    ///     remains readable before the shared localization files contain them.
    /// </summary>
    internal static class EventLeakText
    {
        internal static string L(string key, string fallback) =>
            LocalizationHelper.For(typeof(EventLeakText).Assembly).S(key, fallback);

        internal static string Lf(string key, string fallback, params object?[] args)
        {
            var format = L(key, fallback);
            try
            {
                return string.Format(CultureInfo.InvariantCulture, format, args);
            }
            catch (FormatException)
            {
                return string.Format(CultureInfo.InvariantCulture, fallback, args);
            }
        }
    }

    [Flags]
    internal enum EventLeakScope
    {
        None = 0,
        OpenScenes = 1,
        SelectedAssets = 2,
        AllProjectPrefabs = 4
    }

    internal enum EventLeakSeverity
    {
        Info = 0,
        Warning = 1,
        Error = 2
    }

    internal enum EventLeakKind
    {
        BrokenTarget,
        MissingMethod,
        SignatureMismatch,
        DuplicateListener,
        UnresolvedTargetType
    }

    /// <summary>One suspicious persistent listener found in a serialized object.</summary>
    internal sealed class EventLeakFinding
    {
        internal EventLeakFinding(
            EventLeakSeverity severity,
            EventLeakKind kind,
            string description,
            bool isScene,
            string assetPath,
            string locationPath,
            string hierarchyPath,
            Type componentType,
            string eventPropertyPath,
            string targetSummary,
            string methodName,
            int callIndex,
            Object? owner)
        {
            Severity = severity;
            Kind = kind;
            Description = description;
            IsScene = isScene;
            AssetPath = assetPath;
            LocationPath = locationPath;
            HierarchyPath = hierarchyPath;
            ComponentTypeName = componentType.Name;
            ComponentFullTypeName = componentType.FullName ?? componentType.Name;
            EventPropertyPath = eventPropertyPath;
            TargetSummary = targetSummary;
            MethodName = methodName;
            CallIndex = callIndex;
            Owner = owner;
        }

        internal EventLeakSeverity Severity { get; }
        internal EventLeakKind Kind { get; }
        internal string Description { get; }
        internal bool IsScene { get; }
        internal string AssetPath { get; }
        internal string LocationPath { get; }
        internal string HierarchyPath { get; }
        internal string ComponentTypeName { get; }
        internal string ComponentFullTypeName { get; }
        internal string EventPropertyPath { get; }
        internal string TargetSummary { get; }
        internal string MethodName { get; }
        internal int CallIndex { get; }
        internal Object? Owner { get; }

        internal string SeverityLabel => Severity switch
        {
            EventLeakSeverity.Error => EventLeakText.L("label.event_leak.severity.error", "ERROR"),
            EventLeakSeverity.Warning => EventLeakText.L("label.event_leak.severity.warning", "WARN"),
            _ => EventLeakText.L("label.event_leak.severity.info", "INFO")
        };

        internal string KindLabel => Kind switch
        {
            EventLeakKind.BrokenTarget => EventLeakText.L("label.event_leak.kind.missing_target", "Missing target"),
            EventLeakKind.MissingMethod => EventLeakText.L("label.event_leak.kind.missing_method", "Missing method"),
            EventLeakKind.SignatureMismatch => EventLeakText.L("label.event_leak.kind.signature_mismatch", "Signature mismatch"),
            EventLeakKind.DuplicateListener => EventLeakText.L("label.event_leak.kind.duplicate_listener", "Duplicate listener"),
            _ => EventLeakText.L("label.event_leak.kind.unresolved_type", "Unresolved target type")
        };

        internal static int Compare(EventLeakFinding a, EventLeakFinding b)
        {
            var bySeverity = ((int)b.Severity).CompareTo((int)a.Severity);
            if (bySeverity != 0) return bySeverity;

            var byLocation = string.Compare(a.LocationPath, b.LocationPath, StringComparison.OrdinalIgnoreCase);
            if (byLocation != 0) return byLocation;

            var byHierarchy = string.Compare(a.HierarchyPath, b.HierarchyPath, StringComparison.OrdinalIgnoreCase);
            if (byHierarchy != 0) return byHierarchy;

            var byEvent = string.Compare(a.EventPropertyPath, b.EventPropertyPath, StringComparison.Ordinal);
            if (byEvent != 0) return byEvent;

            var byCall = a.CallIndex.CompareTo(b.CallIndex);
            if (byCall != 0) return byCall;

            return string.Compare(a.Description, b.Description, StringComparison.Ordinal);
        }
    }

    internal sealed class EventLeakScanResult
    {
        internal EventLeakScope Scope { get; set; }
        internal List<EventLeakFinding> Findings { get; } = new();
        internal int ScannedObjects { get; set; }
        internal int ScannedEvents { get; set; }
        internal int ScannedListeners { get; set; }
        internal int EnabledListeners { get; set; }
        internal bool Cancelled { get; set; }

        internal int CountBySeverity(EventLeakSeverity severity)
        {
            var count = 0;
            foreach (var finding in Findings)
                if (finding.Severity == severity)
                    count++;

            return count;
        }
    }

    /// <summary>
    ///     Scans serialized UnityEvent persistent call lists (<c>m_PersistentCalls.m_Calls</c>) in open scenes, selected
    ///     assets and prefab assets. Runtime-added C# delegates are not serialized and cannot be inspected here.
    /// </summary>
    internal sealed class EventLeakScanner
    {
        private const int MaxLoggedScanFailures = 10;

        private const BindingFlags DeclaredMethodFlags =
            BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static |
            BindingFlags.DeclaredOnly;

        private readonly Dictionary<string, Type?> _typeCache = new(StringComparer.Ordinal);
        private readonly Dictionary<Type, MethodInfo[]> _methodCache = new();

        private EventLeakScanResult _result = new();
        private string _progressTitle = "Event Leak Detector";
        private bool _progressShown;
        private double _nextProgressTime;
        private bool _cancelled;
        private int _loggedScanFailures;
        private int _totalScanFailures;

        /// <summary>
        ///     Runs a synchronous scan behind a cancelable progress bar. The progress bar is always cleared before
        ///     returning, including when an unexpected exception or a cancel request interrupts the scan.
        /// </summary>
        internal EventLeakScanResult Scan(EventLeakScope scope)
        {
            _result = new EventLeakScanResult { Scope = scope };
            _progressTitle = EventLeakText.L("label.event_leak.window.title", "Event Leak Detector");
            _progressShown = false;
            _nextProgressTime = 0.0;
            _cancelled = false;
            _loggedScanFailures = 0;
            _totalScanFailures = 0;
            _typeCache.Clear();
            _methodCache.Clear();

            try
            {
                var sceneEntries = new List<SceneEntry>();
                var totalWork = 0;

                if ((scope & EventLeakScope.OpenScenes) != 0)
                    CollectScenes(sceneEntries, ref totalWork);

                var assetPaths = CollectAssetPaths(scope);
                totalWork += assetPaths.Count;

                var processed = 0;
                if (totalWork > 0)
                {
                    if (UpdateProgress("Preparing scan...", 0f, true))
                        _cancelled = true;
                }

                if (!_cancelled)
                    ScanScenes(sceneEntries, totalWork, ref processed);

                if (!_cancelled)
                    ScanAssetPaths(assetPaths, totalWork, ref processed);

                _result.Cancelled = _cancelled;
            }
            catch (Exception e)
            {
                Utils.LogError(nameof(EventLeakScanner), $"Event leak scan failed: {e}");
                _result.Cancelled = true;
            }
            finally
            {
                if (_progressShown)
                {
                    EditorUtility.ClearProgressBar();
                    _progressShown = false;
                }
            }

            if (_totalScanFailures > _loggedScanFailures)
                Utils.LogWarning(nameof(EventLeakScanner),
                    $"{_totalScanFailures - _loggedScanFailures} more object(s) could not be scanned; only the first {MaxLoggedScanFailures} failure(s) were logged.");

            _result.Findings.Sort(EventLeakFinding.Compare);
            return _result;
        }

        private static void CollectScenes(List<SceneEntry> sceneEntries, ref int totalWork)
        {
            for (var i = 0; i < SceneManager.sceneCount; i++)
            {
                var scene = SceneManager.GetSceneAt(i);
                if (!scene.IsValid() || !scene.isLoaded) continue;

                GameObject[] roots;
                try
                {
                    roots = scene.GetRootGameObjects();
                }
                catch (Exception e)
                {
                    Utils.LogWarning(nameof(EventLeakScanner),
                        $"Could not read root objects of scene '{scene.name}': {e.Message}");
                    continue;
                }

                var componentCount = 0;
                foreach (var root in roots)
                {
                    if (root == null) continue;
                    try
                    {
                        componentCount += root.GetComponentsInChildren<Component>(true).Length;
                    }
                    catch (Exception e)
                    {
                        Utils.LogWarning(nameof(EventLeakScanner),
                            $"Could not inspect scene object '{root.name}': {e.Message}");
                    }
                }

                if (componentCount == 0) continue;
                sceneEntries.Add(new SceneEntry(scene, roots));
                totalWork += componentCount;
            }
        }

        private static List<string> CollectAssetPaths(EventLeakScope scope)
        {
            var assetPaths = new List<string>();
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            if ((scope & EventLeakScope.SelectedAssets) != 0)
            {
                foreach (var selected in Selection.objects)
                {
                    if (selected == null) continue;

                    var path = AssetDatabase.GetAssetPath(selected);
                    if (string.IsNullOrEmpty(path)) continue;

                    if (AssetDatabase.IsValidFolder(path))
                    {
                        AddFoundAssets("t:Prefab", path, assetPaths, seen);
                        AddFoundAssets("t:ScriptableObject", path, assetPaths, seen);
                        continue;
                    }

                    if (seen.Add(path))
                        assetPaths.Add(path);
                }
            }

            if ((scope & EventLeakScope.AllProjectPrefabs) != 0)
            {
                foreach (var guid in AssetDatabase.FindAssets("t:Prefab", new[] { "Assets" }))
                {
                    var path = AssetDatabase.GUIDToAssetPath(guid);
                    if (!string.IsNullOrEmpty(path) && seen.Add(path))
                        assetPaths.Add(path);
                }
            }

            return assetPaths;
        }

        private static void AddFoundAssets(string filter, string folder, List<string> assetPaths,
            HashSet<string> seen)
        {
            foreach (var guid in AssetDatabase.FindAssets(filter, new[] { folder }))
            {
                var found = AssetDatabase.GUIDToAssetPath(guid);
                if (!string.IsNullOrEmpty(found) && seen.Add(found))
                    assetPaths.Add(found);
            }
        }

        private void ScanScenes(List<SceneEntry> sceneEntries, int totalWork, ref int processed)
        {
            foreach (var entry in sceneEntries)
            {
                if (_cancelled) break;

                var location = string.IsNullOrEmpty(entry.Scene.path)
                    ? EventLeakText.Lf("label.event_leak.location.scene_unsaved", "Scene: {0} (unsaved)", entry.Scene.name)
                    : entry.Scene.path;

                foreach (var root in entry.Roots)
                {
                    if (_cancelled) break;
                    if (root == null) continue;

                    Component[] components;
                    try
                    {
                        components = root.GetComponentsInChildren<Component>(true);
                    }
                    catch (Exception e)
                    {
                        LogScanFailure(root, e);
                        continue;
                    }

                    foreach (var component in components)
                    {
                        if (_cancelled) break;

                        processed++;
                        var info = location + " / " + (component != null ? component.GetType().Name : "Component");
                        if (UpdateProgress(info, totalWork > 0 ? (float)processed / totalWork : 1f))
                        {
                            _cancelled = true;
                            break;
                        }

                        if (component == null || component is Transform) continue;
                        ScanComponent(component, location, string.Empty, true);
                    }
                }
            }
        }

        private void ScanAssetPaths(List<string> assetPaths, int totalWork, ref int processed)
        {
            foreach (var path in assetPaths)
            {
                if (_cancelled) break;

                processed++;
                if (UpdateProgress(path, totalWork > 0 ? (float)processed / totalWork : 1f))
                {
                    _cancelled = true;
                    break;
                }

                Object? asset;
                try
                {
                    asset = AssetDatabase.LoadMainAssetAtPath(path);
                }
                catch (Exception e)
                {
                    Utils.LogWarning(nameof(EventLeakScanner), $"Could not load asset '{path}': {e.Message}");
                    continue;
                }

                if (asset == null) continue;

                if (asset is GameObject prefabRoot)
                {
                    Component[] components;
                    try
                    {
                        components = prefabRoot.GetComponentsInChildren<Component>(true);
                    }
                    catch (Exception e)
                    {
                        LogScanFailure(prefabRoot, e);
                        continue;
                    }

                    foreach (var component in components)
                    {
                        if (_cancelled) break;
                        if (component == null || component is Transform) continue;
                        ScanComponent(component, path, path, false);
                    }
                }
                else
                {
                    var hierarchy = EventLeakText.L("label.event_leak.location.asset_root", "(asset)");
                    ScanSerializedObject(asset, asset, path, path, false, hierarchy, asset.GetType());
                }
            }
        }

        private void ScanComponent(Component component, string locationPath, string assetPath, bool isScene)
        {
            var hierarchy = BuildHierarchyPath(component.transform);
            ScanSerializedObject(component, component, locationPath, assetPath, isScene, hierarchy,
                component.GetType());
        }

        private void ScanSerializedObject(Object owner, Object target, string locationPath, string assetPath,
            bool isScene, string hierarchyPath, Type componentType)
        {
            if (target == null) return;

            _result.ScannedObjects++;

            try
            {
                using var serializedObject = new SerializedObject(target);
                var iterator = serializedObject.GetIterator();
                var enterChildren = true;

                while (iterator.Next(enterChildren))
                {
                    enterChildren = true;

                    if (!iterator.isArray || iterator.name != "m_Calls") continue;

                    var path = iterator.propertyPath;
                    const string suffix = ".m_PersistentCalls.m_Calls";
                    string eventPath;

                    if (path.EndsWith(suffix, StringComparison.Ordinal))
                    {
                        eventPath = path.Substring(0, path.Length - suffix.Length);
                    }
                    else if (path == "m_PersistentCalls.m_Calls")
                    {
                        eventPath = "(root)";
                    }
                    else
                    {
                        continue;
                    }

                    // The calls are read directly through the array property, so skip its children to avoid rescanning.
                    enterChildren = false;
                    ProcessEventCalls(iterator, eventPath, owner, locationPath, assetPath, isScene, hierarchyPath,
                        componentType);
                }
            }
            catch (Exception e)
            {
                LogScanFailure(target, e);
            }
        }

        private void ProcessEventCalls(SerializedProperty calls, string eventPath, Object owner, string locationPath,
            string assetPath, bool isScene, string hierarchyPath, Type componentType)
        {
            _result.ScannedEvents++;

            var count = calls.arraySize;
            Dictionary<string, int>? firstCallByKey = null;

            for (var i = 0; i < count; i++)
            {
                var call = calls.GetArrayElementAtIndex(i);
                if (call == null) continue;

                _result.ScannedListeners++;

                var methodProperty = call.FindPropertyRelative("m_MethodName");
                var methodName = methodProperty != null ? methodProperty.stringValue : string.Empty;

                var callStateProperty = call.FindPropertyRelative("m_CallState");
                var callState = callStateProperty != null ? ReadEnumOrInt(callStateProperty, 2) : 2;
                var enabled = callState != 0;
                if (enabled) _result.EnabledListeners++;

                if (!enabled || string.IsNullOrWhiteSpace(methodName)) continue;

                var eventPropertyPath = $"{eventPath}.m_PersistentCalls.m_Calls[{i}]";
                var targetProperty = call.FindPropertyRelative("m_Target");
                var targetObject = targetProperty?.objectReferenceValue;
                var targetInstanceId = targetProperty != null ? targetProperty.objectReferenceInstanceIDValue : 0;
                var recordedTypeProperty = call.FindPropertyRelative("m_TargetAssemblyTypeName");
                var recordedTypeName = recordedTypeProperty != null ? recordedTypeProperty.stringValue : string.Empty;

                if (!IsTargetAlive(targetObject))
                {
                    var missingTargetSummary = targetInstanceId != 0
                        ? EventLeakText.Lf("label.event_leak.target.missing_fileid", "Missing target (fileID {0})",
                            targetInstanceId)
                        : EventLeakText.L("label.event_leak.target.missing", "Missing or unassigned target");
                    var description = targetInstanceId != 0
                        ? EventLeakText.Lf("label.event_leak.finding.missing_target",
                            "Persistent listener calls '{0}' on a missing or unassigned target. The listener can never fire and cannot clean itself up.",
                            methodName)
                        : EventLeakText.Lf("label.event_leak.finding.missing_target_null",
                            "Persistent listener calls '{0}' with no target assigned. The listener can never fire.",
                            methodName);

                    AddFinding(new EventLeakFinding(EventLeakSeverity.Error, EventLeakKind.BrokenTarget, description,
                        isScene, assetPath, locationPath, hierarchyPath, componentType, eventPropertyPath,
                        missingTargetSummary, methodName, i, owner));
                    continue;
                }

                var targetType = targetObject!.GetType();
                var modeProperty = call.FindPropertyRelative("m_Mode");
                var mode = modeProperty != null ? ReadEnumOrInt(modeProperty, 0) : 0;
                var argumentsProperty = call.FindPropertyRelative("m_Arguments");

                var namedMethods = GetMethodsNamed(targetType, methodName);
                var methodFound = namedMethods.Count > 0;
                var signatureMatched = false;
                if (methodFound)
                {
                    foreach (var method in namedMethods)
                    {
                        if (!MatchesMode(method, mode, argumentsProperty)) continue;
                        signatureMatched = true;
                        break;
                    }
                }

                var targetSummary = EventLeakText.Lf("label.event_leak.target.alive", "{0} ({1})",
                    targetObject.name, targetType.FullName ?? targetType.Name);
                var unresolvedRecordedType = !string.IsNullOrWhiteSpace(recordedTypeName) &&
                                             ResolveTypeName(recordedTypeName) == null;

                if (!methodFound)
                {
                    var description = EventLeakText.Lf("label.event_leak.finding.missing_method",
                        "Method '{0}' was not found on '{1}'. The target exists, so this listener is stale (method renamed or removed).",
                        methodName, targetType.FullName ?? targetType.Name);
                    AddFinding(new EventLeakFinding(EventLeakSeverity.Error, EventLeakKind.MissingMethod, description,
                        isScene, assetPath, locationPath, hierarchyPath, componentType, eventPropertyPath, targetSummary,
                        methodName, i, owner));
                }
                else if (!signatureMatched)
                {
                    var description = EventLeakText.Lf("label.event_leak.finding.signature_mismatch",
                        "Method '{0}' exists on '{1}', but no overload matches persistent call mode '{2}'.",
                        methodName, targetType.FullName ?? targetType.Name, ModeName(mode));
                    AddFinding(new EventLeakFinding(EventLeakSeverity.Warning, EventLeakKind.SignatureMismatch,
                        description, isScene, assetPath, locationPath, hierarchyPath, componentType, eventPropertyPath,
                        targetSummary, methodName, i, owner));
                }
                else if (unresolvedRecordedType)
                {
                    var description = EventLeakText.Lf("label.event_leak.finding.unresolved_type",
                        "Recorded target type '{0}' could not be resolved; the listener was checked against the live target type '{1}'.",
                        recordedTypeName, targetType.FullName ?? targetType.Name);
                    AddFinding(new EventLeakFinding(EventLeakSeverity.Warning, EventLeakKind.UnresolvedTargetType,
                        description, isScene, assetPath, locationPath, hierarchyPath, componentType, eventPropertyPath,
                        targetSummary, methodName, i, owner));
                }

                firstCallByKey ??= new Dictionary<string, int>(StringComparer.Ordinal);
                var duplicateKey = BuildDuplicateKey(targetObject, methodName, mode, argumentsProperty);
                if (firstCallByKey.TryGetValue(duplicateKey, out var firstIndex))
                {
                    var description = EventLeakText.Lf("label.event_leak.finding.duplicate_listener",
                        "Duplicate persistent listener '{0}' on the same event (first registered at call #{1}). The callback fires more than once.",
                        methodName, firstIndex);
                    AddFinding(new EventLeakFinding(EventLeakSeverity.Warning, EventLeakKind.DuplicateListener,
                        description, isScene, assetPath, locationPath, hierarchyPath, componentType, eventPropertyPath,
                        targetSummary, methodName, i, owner));
                }
                else
                {
                    firstCallByKey[duplicateKey] = i;
                }
            }
        }

        private static bool IsTargetAlive(Object? targetObject)
        {
            // UnityEngine.Object's overloaded null check also catches destroyed objects and missing scripts.
            if (targetObject == null) return false;
            if (targetObject is Component component && component.gameObject == null) return false;
            return true;
        }

        private static string BuildDuplicateKey(Object targetObject, string methodName, int mode,
            SerializedProperty? arguments)
        {
            var targetKey = "i:" + targetObject.GetInstanceID().ToString(CultureInfo.InvariantCulture);
            var argKey = "0";

            if (arguments != null)
            {
                var objectArgumentProperty = arguments.FindPropertyRelative("m_ObjectArgument");
                var objectArgument = objectArgumentProperty != null ? objectArgumentProperty.objectReferenceValue : null;
                var objectArgumentKey = objectArgument != null
                    ? "i:" + objectArgument.GetInstanceID().ToString(CultureInfo.InvariantCulture)
                    : "f:" + (objectArgumentProperty != null
                        ? objectArgumentProperty.objectReferenceInstanceIDValue.ToString(CultureInfo.InvariantCulture)
                        : "0");
                var objectArgumentType = arguments.FindPropertyRelative("m_ObjectArgumentAssemblyTypeName");
                var intArgument = arguments.FindPropertyRelative("m_IntArgument");
                var floatArgument = arguments.FindPropertyRelative("m_FloatArgument");
                var stringArgument = arguments.FindPropertyRelative("m_StringArgument");
                var boolArgument = arguments.FindPropertyRelative("m_BoolArgument");

                argKey = string.Join("|",
                    objectArgumentKey,
                    objectArgumentType != null ? objectArgumentType.stringValue : string.Empty,
                    intArgument != null ? intArgument.intValue.ToString(CultureInfo.InvariantCulture) : "0",
                    floatArgument != null
                        ? floatArgument.floatValue.ToString("R", CultureInfo.InvariantCulture)
                        : "0",
                    stringArgument != null ? stringArgument.stringValue : string.Empty,
                    boolArgument != null && boolArgument.boolValue ? "1" : "0");
            }

            return string.Join("|", targetKey, methodName, mode.ToString(CultureInfo.InvariantCulture), argKey);
        }

        private List<MethodInfo> GetMethodsNamed(Type type, string methodName)
        {
            if (!_methodCache.TryGetValue(type, out var allMethods))
            {
                var methods = new List<MethodInfo>();
                var seen = new HashSet<MethodInfo>();

                for (var current = type; current != null; current = current.BaseType)
                    AddDeclaredMethods(current, methods, seen);

                foreach (var interfaceType in type.GetInterfaces())
                    AddDeclaredMethods(interfaceType, methods, seen);

                allMethods = methods.ToArray();
                _methodCache[type] = allMethods;
            }

            var named = new List<MethodInfo>();
            foreach (var method in allMethods)
                if (method.Name == methodName)
                    named.Add(method);

            return named;
        }

        private static void AddDeclaredMethods(Type type, List<MethodInfo> methods, HashSet<MethodInfo> seen)
        {
            try
            {
                foreach (var method in type.GetMethods(DeclaredMethodFlags))
                    if (seen.Add(method))
                        methods.Add(method);
            }
            catch (Exception)
            {
                // A dynamic or otherwise unreadable type should not abort the whole scan.
            }
        }

        private bool MatchesMode(MethodInfo method, int mode, SerializedProperty? arguments)
        {
            var parameters = method.GetParameters();

            switch (mode)
            {
                // EventDefined: the parameter list comes from a custom UnityEvent<T>; do not guess it.
                case 0:
                    return true;
                case 1:
                    return parameters.Length == 0;
                case 2:
                    if (parameters.Length != 1) return false;
                    var objectArgumentTypeProperty = arguments?.FindPropertyRelative("m_ObjectArgumentAssemblyTypeName");
                    var objectArgumentType = ResolveTypeName(objectArgumentTypeProperty?.stringValue);
                    return objectArgumentType == null ||
                           parameters[0].ParameterType.IsAssignableFrom(objectArgumentType);
                case 3:
                    return parameters.Length == 1 && parameters[0].ParameterType.IsAssignableFrom(typeof(int));
                case 4:
                    return parameters.Length == 1 && parameters[0].ParameterType.IsAssignableFrom(typeof(float));
                case 5:
                    return parameters.Length == 1 && parameters[0].ParameterType.IsAssignableFrom(typeof(string));
                case 6:
                    return parameters.Length == 1 && parameters[0].ParameterType.IsAssignableFrom(typeof(bool));
                default:
                    return true;
            }
        }

        private static string ModeName(int mode) => mode switch
        {
            0 => EventLeakText.L("label.event_leak.mode.event_defined", "EventDefined"),
            1 => EventLeakText.L("label.event_leak.mode.void", "Void"),
            2 => EventLeakText.L("label.event_leak.mode.object", "Object"),
            3 => EventLeakText.L("label.event_leak.mode.int", "Int"),
            4 => EventLeakText.L("label.event_leak.mode.float", "Float"),
            5 => EventLeakText.L("label.event_leak.mode.string", "String"),
            6 => EventLeakText.L("label.event_leak.mode.bool", "Bool"),
            _ => mode.ToString(CultureInfo.InvariantCulture)
        };

        private Type? ResolveTypeName(string? rawTypeName)
        {
            if (string.IsNullOrWhiteSpace(rawTypeName)) return null;

            var key = rawTypeName!.Trim();
            if (_typeCache.TryGetValue(key, out var cached)) return cached;

            Type? resolved = null;
            try
            {
                resolved = Type.GetType(key, false);
            }
            catch (Exception)
            {
                // Malformed type names are reported as unresolved below.
            }

            if (resolved == null)
            {
                var typeName = key;
                var assemblyName = string.Empty;
                var comma = FindTopLevelComma(key);
                if (comma >= 0)
                {
                    typeName = key.Substring(0, comma).Trim();
                    assemblyName = key.Substring(comma + 1).Trim();
                    var nextComma = assemblyName.IndexOf(',');
                    if (nextComma >= 0) assemblyName = assemblyName.Substring(0, nextComma).Trim();
                }

                if (typeName.Length > 0)
                {
                    foreach (var assembly in AppDomain.CurrentDomain.GetAssemblies())
                    {
                        try
                        {
                            if (assemblyName.Length > 0 && !string.Equals(assembly.GetName().Name, assemblyName,
                                    StringComparison.OrdinalIgnoreCase))
                                continue;

                            resolved = assembly.GetType(typeName, false);
                            if (resolved != null) break;
                        }
                        catch (Exception)
                        {
                            // Ignore assemblies that cannot be reflected over.
                        }
                    }

                    // A renamed assembly still resolves the type when the full type name is unique.
                    if (resolved == null && assemblyName.Length > 0)
                    {
                        foreach (var assembly in AppDomain.CurrentDomain.GetAssemblies())
                        {
                            try
                            {
                                resolved = assembly.GetType(typeName, false);
                                if (resolved != null) break;
                            }
                            catch (Exception)
                            {
                                // Ignore assemblies that cannot be reflected over.
                            }
                        }
                    }
                }
            }

            _typeCache[key] = resolved;
            return resolved;
        }

        private static int FindTopLevelComma(string value)
        {
            var depth = 0;
            for (var i = 0; i < value.Length; i++)
            {
                var c = value[i];
                if (c == '[')
                {
                    depth++;
                }
                else if (c == ']')
                {
                    if (depth > 0) depth--;
                }
                else if (c == ',' && depth == 0)
                {
                    return i;
                }
            }

            return -1;
        }

        private static int ReadEnumOrInt(SerializedProperty property, int fallback)
        {
            if (property.propertyType == SerializedPropertyType.Enum) return property.enumValueIndex;
            if (property.propertyType == SerializedPropertyType.Integer) return property.intValue;
            return fallback;
        }

        private static string BuildHierarchyPath(Transform? transform)
        {
            if (transform == null) return string.Empty;

            var names = new List<string>();
            for (var current = transform; current != null; current = current.parent)
                names.Add(current.name);

            names.Reverse();
            return string.Join("/", names);
        }

        private void AddFinding(EventLeakFinding finding) => _result.Findings.Add(finding);

        private bool UpdateProgress(string info, float progress, bool force = false)
        {
            if (_cancelled) return true;

            var now = EditorApplication.timeSinceStartup;
            if (!force && now < _nextProgressTime) return false;

            _nextProgressTime = now + 0.05;
            _progressShown = true;
            _cancelled = EditorUtility.DisplayCancelableProgressBar(_progressTitle, info, Mathf.Clamp01(progress));
            return _cancelled;
        }

        private void LogScanFailure(Object? target, Exception exception)
        {
            _totalScanFailures++;
            if (_loggedScanFailures >= MaxLoggedScanFailures) return;

            _loggedScanFailures++;
            var label = target != null ? $"{target.name} ({target.GetType().Name})" : "unknown object";
            Utils.LogWarning(nameof(EventLeakScanner), $"Could not scan {label}: {exception.Message}");
        }

        private readonly struct SceneEntry
        {
            internal readonly Scene Scene;
            internal readonly GameObject[] Roots;

            internal SceneEntry(Scene scene, GameObject[] roots)
            {
                Scene = scene;
                Roots = roots;
            }
        }
    }
}
