#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.Text;
using System.Text.RegularExpressions;
using io.github.ykysnk.Localization.Editor;

namespace io.github.ykysnk.ykyToolkit.Editor
{
    /// <summary>
    ///     Safe, non-importing preview generators. Prefabs are summarized from YAML text; materials are parsed by
    ///     PackageMaterialParser and previewed with PackageMaterialView. Nothing is assigned to Unity's asset database,
    ///     instantiated or executed.
    /// </summary>
    internal static class PackagePreviewRenderers
    {
        internal static string SummarizePrefab(byte[]? data)
        {
            var text = PackagePreviewText.DecodeSafe(data, 512_000, out var truncated, out var binary);
            if (binary || string.IsNullOrEmpty(text))
                return "label.package_preview.prefab_unreadable".S();

            var classNames = new Dictionary<string, string>(StringComparer.Ordinal)
            {
                { "1", "GameObject" }, { "4", "Transform" }, { "20", "Camera" }, { "23", "MeshRenderer" },
                { "33", "MeshFilter" }, { "54", "Rigidbody" }, { "64", "MeshCollider" }, { "65", "BoxCollider" },
                { "95", "Animator" }, { "111", "Animation" }, { "114", "MonoBehaviour" },
                { "137", "SkinnedMeshRenderer" }, { "198", "ParticleSystem" }, { "212", "SpriteRenderer" },
                { "222", "CanvasRenderer" }, { "223", "Canvas" }, { "224", "RectTransform" }
            };
            var counts = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
            var names = new List<string>();
            var seenNames = new HashSet<string>(StringComparer.Ordinal);
            var inGameObject = false;
            foreach (var line in text.Split('\n'))
            {
                if (line.StartsWith("--- !u!", StringComparison.Ordinal))
                {
                    var end = 7;
                    while (end < line.Length && line[end] >= '0' && line[end] <= '9') end++;
                    var id = line.Substring(7, end - 7);
                    inGameObject = id == "1";
                    if (id.Length == 0) continue;
                    var name = classNames.TryGetValue(id, out var mapped)
                        ? mapped
                        : "label.package_preview.prefab_class_fallback".Sf(id);
                    counts.TryGetValue(name, out var count);
                    counts[name] = count + 1;
                    continue;
                }

                if (!inGameObject) continue;
                var trimmedStart = line.TrimStart();
                if (line.Length - trimmedStart.Length != 2 || !trimmedStart.StartsWith("m_Name:", StringComparison.Ordinal))
                    continue;
                var value = trimmedStart.Substring("m_Name:".Length).Trim();
                if (value.Length == 0 || value == "Prefab" || !seenNames.Add(value)) continue;
                if (names.Count < 16) names.Add(value);
            }

            var scriptReferences = Regex.Matches(text, @"m_Script:\s*\{fileID:\s*11500000,\s*guid:\s*[0-9a-fA-F]{32}",
                RegexOptions.CultureInvariant).Count;
            var builder = new StringBuilder();
            builder.Append("label.package_preview.prefab_summary".S());
            if (names.Count > 0) builder.Append(" • ").Append(string.Join(", ", names));
            builder.Append("\n").Append("label.package_preview.prefab_components".S());
            if (counts.Count == 0)
            {
                builder.Append("label.package_preview.prefab_no_components".S());
            }
            else
            {
                foreach (var pair in counts)
                    builder.Append("\n  ").Append(pair.Key).Append(": ").Append(pair.Value);
            }
            if (scriptReferences > 0)
                builder.Append("\n").Append("label.package_preview.prefab_script_refs".Sf(scriptReferences));
            builder.Append("\n").Append("label.package_preview.prefab_not_instantiated".S());
            if (truncated) builder.Append("\n").Append("label.package_preview.summary_truncated".S());
            return builder.ToString();
        }
    }
}
#endif
