#if YKYTOOLKIT_VRC_AVATARS
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using io.github.ykysnk.utils;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace io.github.ykysnk.ykyToolkit.Editor
{
    internal static partial class AvatarUploadRegistryStore
    {
        private static string GetGlobalObjectIdString(UnityEngine.Object target)
        {
            if (target == null) return string.Empty;
            try
            {
                return GlobalObjectId.GetGlobalObjectIdSlow(target).ToString();
            }
            catch (Exception)
            {
                return string.Empty;
            }
        }

        private static string BuildTransformPath(Transform? transform)
        {
            if (transform == null) return string.Empty;
            var names = new Stack<string>();
            var current = transform;
            while (current != null)
            {
                names.Push(current.name);
                current = current.parent;
            }

            return string.Join("/", names);
        }

        private static bool DedupeEntries(AvatarUploadRegistry registry)
        {
            var changed = false;
            for (var i = registry.entries.Count - 1; i >= 0; i--)
            {
                if (registry.entries[i] != null) continue;
                registry.entries.RemoveAt(i);
                changed = true;
            }

            // Walk from the end so the last registered entry of each id is kept and earlier duplicates are removed.
            var seen = new HashSet<string>(StringComparer.Ordinal);
            for (var i = registry.entries.Count - 1; i >= 0; i--)
            {
                var entry = registry.entries[i];
                if (entry == null || string.IsNullOrEmpty(entry.id)) continue;
                if (seen.Add(entry.id)) continue;
                registry.entries.RemoveAt(i);
                changed = true;
            }

            return changed;
        }

        private static bool StringListEquals(IList<string>? left, IList<string>? right)
        {
            if (ReferenceEquals(left, right)) return true;
            if (left == null || right == null) return false;
            if (left.Count != right.Count) return false;
            for (var i = 0; i < left.Count; i++)
            {
                if (!string.Equals(left[i] ?? string.Empty, right[i] ?? string.Empty, StringComparison.Ordinal)) return false;
            }

            return true;
        }

        private static bool ContainsIgnoreCase(IList<string> list, string value)
        {
            for (var i = 0; i < list.Count; i++)
            {
                if (string.Equals(list[i], value, StringComparison.OrdinalIgnoreCase)) return true;
            }

            return false;
        }

        private sealed class SuppressionScope : IDisposable
        {
            private bool _disposed;

            public void Dispose()
            {
                if (_disposed) return;
                _disposed = true;
                if (_suppressDepth > 0) _suppressDepth--;
            }
        }
    }
}
#endif
