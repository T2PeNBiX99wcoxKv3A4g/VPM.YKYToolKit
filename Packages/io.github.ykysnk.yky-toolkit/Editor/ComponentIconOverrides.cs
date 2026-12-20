using System;
using System.Collections.Generic;
using io.github.ykysnk.utils.NonUdon;
using UnityEditor;
using UnityEditorInternal;
using UnityEngine;

namespace io.github.ykysnk.ykyToolkit.Editor
{
    /// <summary>
    ///     Persists the user-configured component icon replacements in EditorPrefs and resolves the runtime types and
    ///     textures for the icon patch. The resolved lookup is cached until the list changes or an asset is reimported,
    ///     so the patch does not scan assemblies or load assets on every repaint.
    /// </summary>
    internal static class ComponentIconOverrides
    {
        private const string PrefsKey = "YKYToolkit/ComponentIconOverrides";

        private static readonly Dictionary<string, Type?> TypeCache = new();
        private static Dictionary<Type, Texture2D> _iconsByType = new();
        private static bool _cacheDirty = true;

        internal static List<ComponentIconOverride> List
        {
            get
            {
                var json = EditorPrefs.GetString(PrefsKey, "");
                if (!JsonUtils.TryFromJson<ListWrapper<ComponentIconOverride>>(json, out var overrides, out _))
                    return new();
                var items = overrides?.items;
                return items != null ? new(items) : new();
            }
            set
            {
                if (!JsonUtils.TryToJson(Wrapper.Create(value), out var json, out _)) return;
                EditorPrefs.SetString(PrefsKey, json!);
                Invalidate();
                InternalEditorUtility.RepaintAllViews();
            }
        }

        internal static void Reset() => List = new();

        internal static void Invalidate() => _cacheDirty = true;

        internal static Texture2D? LoadIcon(string? guid)
        {
            if (string.IsNullOrEmpty(guid)) return null;
            var path = AssetDatabase.GUIDToAssetPath(guid);
            if (string.IsNullOrEmpty(path)) return null;
            return AssetDatabase.LoadAssetAtPath<Texture2D>(path);
        }

        /// <summary>
        ///     Finds the replacement icon for a runtime component type, checking the exact type first and then its base
        ///     types so derived components inherit a mapping. Returns null when no mapping matches or its icon is
        ///     missing.
        /// </summary>
        internal static Texture2D? FindIcon(Type componentType)
        {
            EnsureCache();
            if (_iconsByType.Count == 0) return null;

            for (Type? type = componentType; type != null; type = type.BaseType)
                if (_iconsByType.TryGetValue(type, out var icon) && icon)
                    return icon;
            return null;
        }

        private static void EnsureCache()
        {
            if (!_cacheDirty) return;
            _cacheDirty = false;
            _iconsByType = new();

            foreach (var entry in List)
            {
                if (entry == null) continue;
                var type = ResolveType(entry.componentType);
                if (type == null || !typeof(Component).IsAssignableFrom(type)) continue;
                var icon = LoadIcon(entry.iconGuid);
                if (icon != null) _iconsByType[type] = icon;
            }
        }

        private static Type? ResolveType(string? fullName)
        {
            fullName = fullName?.Trim();
            if (string.IsNullOrEmpty(fullName)) return null;
            var key = fullName!;
            if (TypeCache.TryGetValue(key, out var cached)) return cached;

            var type = Type.GetType(key, false);
            if (type == null)
            {
                foreach (var assembly in AppDomain.CurrentDomain.GetAssemblies())
                {
                    type = assembly.GetType(key, false);
                    if (type != null) break;
                }
            }

            TypeCache[key] = type;
            return type;
        }
    }

    /// <summary>Rebuilds the icon cache after assets are imported, moved or deleted, so reimports recover.</summary>
    internal sealed class ComponentIconOverridesPostprocessor : AssetPostprocessor
    {
        private static void OnPostprocessAllAssets(string[] importedAssets, string[] deletedAssets,
            string[] movedAssets, string[] movedFromAssetPaths)
        {
            if (importedAssets.Length == 0 && deletedAssets.Length == 0 && movedAssets.Length == 0) return;
            ComponentIconOverrides.Invalidate();
        }
    }
}
