#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using io.github.ykysnk.Localization.Editor;
using UnityEngine;

namespace io.github.ykysnk.ykyToolkit.Editor
{
    /// <summary>
    ///     Safe, non-importing preview generators. Materials are parsed from YAML values into a colour swatch; prefabs are
    ///     summarized from YAML text. Models are built by PackageModelParser and rasterized by PackageModelView. Nothing is
    ///     assigned to Unity's asset database, instantiated or executed.
    /// </summary>
    internal static class PackagePreviewRenderers
    {
        private const int PreviewSize = 256;

        internal static bool TryRenderMaterial(byte[]? data, out Texture2D? texture, out string summary)
        {
            texture = null;
            summary = "label.package_preview.material_preview".S();
            var text = PackagePreviewText.DecodeSafe(data, 512_000, out _, out var binary);
            if (binary || string.IsNullOrEmpty(text)) return false;

            var name = Regex.Match(text, @"^\s*m_Name:\s*(.+)$", RegexOptions.CultureInvariant | RegexOptions.Multiline)
                .Groups[1].Value.Trim();
            var shaderGuid = Regex.Match(text, @"m_Shader:.*?guid:\s*([0-9a-fA-F]{32})",
                RegexOptions.CultureInvariant).Groups[1].Value;
            var colorMatches = Regex.Matches(text,
                @"([A-Za-z_][A-Za-z0-9_]*):\s*\{\s*r:\s*([-+0-9.eE]+),\s*g:\s*([-+0-9.eE]+),\s*b:\s*([-+0-9.eE]+)" +
                @"(?:,\s*a:\s*([-+0-9.eE]+))?\s*\}",
                RegexOptions.CultureInvariant);
            var color = new Color(0.72f, 0.72f, 0.72f, 1f);
            var colorLines = new List<string>();
            foreach (Match match in colorMatches)
            {
                var key = match.Groups[1].Value;
                var parsed = TryParseColor(match, out var value);
                if (!parsed) continue;
                if (colorLines.Count == 0) color = value;
                if (colorLines.Count < 8)
                    colorLines.Add($"{key}: rgba({value.r:0.##}, {value.g:0.##}, {value.b:0.##}, {value.a:0.##})");
            }

            texture = BuildMaterialSwatch(color);
            var builder = new StringBuilder();
            builder.Append("label.package_preview.material_title".S());
            if (!string.IsNullOrEmpty(name)) builder.Append(" • ").Append(name);
            if (!string.IsNullOrEmpty(shaderGuid)) builder.Append("\n").Append("label.package_preview.material_shader_guid".Sf(shaderGuid));
            if (colorLines.Count > 0) builder.Append("\n").Append(string.Join("\n", colorLines));
            builder.Append("\n").Append("label.package_preview.material_static_note".S());
            summary = builder.ToString();
            return true;
        }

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
                    var name = classNames.TryGetValue(id, out var mapped) ? mapped : "label.package_preview.prefab_class_fallback".Sf(id);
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

        private static Texture2D BuildMaterialSwatch(Color baseColor)
        {
            var pixels = new Color32[PreviewSize * PreviewSize];
            var radius = PreviewSize * 0.38f;
            var center = PreviewSize * 0.5f;
            var light = new Vector3(-0.45f, 0.55f, 0.70f).normalized;
            for (var y = 0; y < PreviewSize; y++)
            for (var x = 0; x < PreviewSize; x++)
            {
                var dx = (x + 0.5f - center) / radius;
                var dy = (y + 0.5f - center) / radius;
                var distSq = dx * dx + dy * dy;
                var index = y * PreviewSize + x;
                if (distSq > 1f)
                {
                    var checker = ((x / 16) + (y / 16)) % 2 == 0;
                    pixels[index] = checker ? new Color32(38, 43, 52, 255) : new Color32(31, 35, 43, 255);
                    continue;
                }

                var nz = Mathf.Sqrt(Mathf.Max(0f, 1f - distSq));
                var normal = new Vector3(dx, -dy, nz).normalized;
                var diffuse = Mathf.Clamp01(Vector3.Dot(normal, light));
                var halfVector = (light + new Vector3(0f, 0f, 1f)).normalized;
                var specular = Mathf.Pow(Mathf.Clamp01(Vector3.Dot(normal, halfVector)), 24f) * 0.35f;
                var brightness = 0.24f + diffuse * 0.76f;
                var r = Mathf.Clamp01(baseColor.r * brightness + specular);
                var g = Mathf.Clamp01(baseColor.g * brightness + specular);
                var b = Mathf.Clamp01(baseColor.b * brightness + specular);
                pixels[index] = new Color32((byte)(r * 255f), (byte)(g * 255f), (byte)(b * 255f), 255);
            }

            var texture = new Texture2D(PreviewSize, PreviewSize, TextureFormat.RGBA32, false);
            texture.SetPixels32(pixels);
            texture.Apply(false, true);
            return texture;
        }

        private static bool TryParseColor(Match match, out Color color)
        {
            color = Color.white;
            if (!TryFloat(match.Groups[2].Value, out var r) ||
                !TryFloat(match.Groups[3].Value, out var g) ||
                !TryFloat(match.Groups[4].Value, out var b)) return false;
            var a = 1f;
            if (match.Groups[5].Success) TryFloat(match.Groups[5].Value, out a);
            color = new Color(Mathf.Clamp01(r), Mathf.Clamp01(g), Mathf.Clamp01(b), Mathf.Clamp01(a));
            return true;
        }

        private static bool TryFloat(string text, out float value) =>
            float.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out value) &&
            !float.IsNaN(value) && !float.IsInfinity(value);
    }
}
#endif
