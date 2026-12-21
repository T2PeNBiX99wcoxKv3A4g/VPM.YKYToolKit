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
    internal sealed class PackageMaterialInfo
    {
        internal string Name = string.Empty;
        internal string ShaderGuid = string.Empty;
        internal Color BaseColor = new Color(0.72f, 0.72f, 0.72f, 1f);
        internal Color EmissionColor = new Color(0f, 0f, 0f, 1f);
        internal float Metallic;
        internal float Smoothness = 0.5f;
        internal readonly List<string> ColorLines = new();
    }

    /// <summary>
    ///     Parses simple material YAML properties for the lit preview sphere. Nothing is loaded through the Unity importer.
    /// </summary>
    internal static class PackageMaterialParser
    {
        internal static bool TryParse(byte[]? data, out PackageMaterialInfo? info, out string summary)
        {
            info = null;
            summary = string.Empty;
            var text = PackagePreviewText.DecodeSafe(data, 512_000, out _, out var binary);
            if (binary || string.IsNullOrEmpty(text)) return false;

            var parsed = new PackageMaterialInfo
            {
                Name = Regex.Match(text, @"^\s*m_Name:\s*(.+)$",
                    RegexOptions.CultureInvariant | RegexOptions.Multiline).Groups[1].Value.Trim(),
                ShaderGuid = Regex.Match(text, @"m_Shader:.*?guid:\s*([0-9a-fA-F]{32})",
                    RegexOptions.CultureInvariant).Groups[1].Value
            };

            var colors = new List<KeyValuePair<string, Color>>();
            var colorMatches = Regex.Matches(text,
                @"([A-Za-z_][A-Za-z0-9_]*):\s*\{\s*r:\s*([-+0-9.eE]+),\s*g:\s*([-+0-9.eE]+),\s*b:\s*([-+0-9.eE]+)" +
                @"(?:,\s*a:\s*([-+0-9.eE]+))?\s*\}",
                RegexOptions.CultureInvariant);
            foreach (Match match in colorMatches)
            {
                var key = match.Groups[1].Value;
                if (!TryParseColor(match, out var value)) continue;
                if (colors.Count < 32) colors.Add(new KeyValuePair<string, Color>(key, value));
                if (parsed.ColorLines.Count < 4)
                    parsed.ColorLines.Add($"{key}: rgba({value.r:0.##}, {value.g:0.##}, {value.b:0.##}, {value.a:0.##})");
            }

            parsed.BaseColor = PickBaseColor(colors);
            foreach (var pair in colors)
            {
                if (string.Equals(pair.Key, "_EmissionColor", StringComparison.OrdinalIgnoreCase) ||
                    string.Equals(pair.Key, "_Emission", StringComparison.OrdinalIgnoreCase))
                {
                    parsed.EmissionColor = pair.Value;
                    break;
                }
            }

            var metallicMatch = Regex.Match(text,
                @"^[ \t]*(?:-[ \t]*)?_Metallic:[ \t]*([-+0-9.eE]+)",
                RegexOptions.CultureInvariant | RegexOptions.Multiline);
            if (metallicMatch.Success && TryFloat(metallicMatch.Groups[1].Value, out var metallic))
                parsed.Metallic = Mathf.Clamp01(metallic);
            var smoothnessMatch = Regex.Match(text,
                @"^[ \t]*(?:-[ \t]*)?_(?:Smoothness|Glossiness):[ \t]*([-+0-9.eE]+)",
                RegexOptions.CultureInvariant | RegexOptions.Multiline);
            if (smoothnessMatch.Success && TryFloat(smoothnessMatch.Groups[1].Value, out var smoothness))
                parsed.Smoothness = Mathf.Clamp01(smoothness);

            var builder = new StringBuilder();
            builder.Append("label.package_preview.material_title".S());
            if (!string.IsNullOrEmpty(parsed.Name)) builder.Append(" • ").Append(parsed.Name);
            if (!string.IsNullOrEmpty(parsed.ShaderGuid))
                builder.Append("\n").Append("label.package_preview.material_shader_guid".Sf(parsed.ShaderGuid));
            if (parsed.ColorLines.Count > 0)
                builder.Append("\n").Append(string.Join("\n", parsed.ColorLines));
            builder.Append("\n").Append("label.package_preview.material_static_note".S());
            summary = builder.ToString();
            info = parsed;
            return true;
        }

        private static Color PickBaseColor(IReadOnlyList<KeyValuePair<string, Color>> colors)
        {
            var fallback = new Color(0.72f, 0.72f, 0.72f, 1f);
            var hasFallback = false;
            foreach (var pair in colors)
            {
                if (string.Equals(pair.Key, "_BaseColor", StringComparison.OrdinalIgnoreCase) ||
                    string.Equals(pair.Key, "_Color", StringComparison.OrdinalIgnoreCase))
                    return pair.Value;
                if (string.Equals(pair.Key, "_EmissionColor", StringComparison.OrdinalIgnoreCase) ||
                    string.Equals(pair.Key, "_Emission", StringComparison.OrdinalIgnoreCase)) continue;
                if (!hasFallback)
                {
                    fallback = pair.Value;
                    hasFallback = true;
                }
            }
            foreach (var pair in colors)
            {
                if (string.Equals(pair.Key, "_MainColor", StringComparison.OrdinalIgnoreCase) ||
                    string.Equals(pair.Key, "_TintColor", StringComparison.OrdinalIgnoreCase))
                    return pair.Value;
            }
            return fallback;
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

    /// <summary>
    ///     Software-rendered material sphere with Unity-style studio lighting highlights. Dragging orbits the key light and
    ///     environment highlights around the ball. No material asset, shader or importer is involved.
    /// </summary>
    internal sealed class PackageMaterialView
    {
        internal const int TextureSize = 256;
        internal const float DefaultYaw = 0f;
        internal const float DefaultPitch = 0f;

        private static readonly Color32 BackgroundEven = new Color32(38, 43, 52, 255);
        private static readonly Color32 BackgroundOdd = new Color32(31, 35, 43, 255);
        private static readonly Vector3 BaseKeyLight = new Vector3(-0.45f, 0.62f, 0.64f).normalized;
        private static readonly Vector3 BaseFillLight = new Vector3(0.65f, 0.20f, 0.55f).normalized;
        private static readonly Vector3 BaseSoftboxA = new Vector3(-0.35f, 0.50f, 0.79f).normalized;
        private static readonly Vector3 BaseSoftboxB = new Vector3(0.55f, -0.25f, 0.80f).normalized;

        private readonly PackageMaterialInfo _info;
        private readonly Texture2D _texture;
        private readonly Color32[] _pixels;
        private readonly int _size;

        internal PackageMaterialView(PackageMaterialInfo info, int size = TextureSize)
        {
            _info = info;
            _size = size;
            _pixels = new Color32[size * size];
            for (var i = 0; i < _pixels.Length; i++) _pixels[i] = BackgroundEven;
            _texture = new Texture2D(size, size, TextureFormat.RGBA32, false)
            {
                hideFlags = HideFlags.HideAndDontSave,
                wrapMode = TextureWrapMode.Clamp,
                filterMode = FilterMode.Bilinear
            };
            _texture.SetPixels32(_pixels);
            _texture.Apply(false, false);
        }

        internal Texture2D Texture => _texture;

        internal void Render(float yawDegrees, float pitchDegrees)
        {
            var yaw = yawDegrees * Mathf.Deg2Rad;
            var pitch = pitchDegrees * Mathf.Deg2Rad;
            var cy = Mathf.Cos(yaw);
            var sy = Mathf.Sin(yaw);
            var cp = Mathf.Cos(pitch);
            var sp = Mathf.Sin(pitch);
            var keyLight = Rotate(BaseKeyLight, cy, sy, cp, sp);
            var fillLight = Rotate(BaseFillLight, cy, sy, cp, sp);
            var softboxA = Rotate(BaseSoftboxA, cy, sy, cp, sp);
            var softboxB = Rotate(BaseSoftboxB, cy, sy, cp, sp);
            var halfKey = (keyLight + Vector3.forward).normalized;
            var view = Vector3.forward;

            var baseColor = _info.BaseColor;
            var emission = _info.EmissionColor;
            var metallic = Mathf.Clamp01(_info.Metallic);
            var smoothness = Mathf.Clamp01(_info.Smoothness);
            var shininess = Mathf.Pow(2f, 1f + 10f * smoothness);
            var specularNorm = (shininess + 8f) / (8f * Mathf.PI);
            var f0r = Mathf.Lerp(0.04f, baseColor.r, metallic);
            var f0g = Mathf.Lerp(0.04f, baseColor.g, metallic);
            var f0b = Mathf.Lerp(0.04f, baseColor.b, metallic);
            var envStrength = Mathf.Lerp(0.55f, 1.15f, smoothness);
            var center = _size * 0.5f;
            var radius = _size * 0.36f;

            for (var y = 0; y < _size; y++)
            for (var x = 0; x < _size; x++)
            {
                var index = y * _size + x;
                var checker = ((x / 16) + (y / 16)) % 2 == 0;
                var background = checker ? BackgroundEven : BackgroundOdd;
                var dx = (x + 0.5f - center) / radius;
                var dy = (y + 0.5f - center) / radius;
                var distanceSq = dx * dx + dy * dy;
                if (distanceSq >= 1f)
                {
                    _pixels[index] = background;
                    continue;
                }

                var distance = Mathf.Sqrt(distanceSq);
                var nz = Mathf.Sqrt(Mathf.Max(0f, 1f - distanceSq));
                var normal = new Vector3(dx, dy, nz);

                var ndlKey = Mathf.Max(0f, Vector3.Dot(normal, keyLight));
                var ndlFill = Mathf.Max(0f, Vector3.Dot(normal, fillLight));
                var diffuseFactor = 0.16f + ndlKey * 0.88f + ndlFill * 0.24f;
                var diffuseScale = (1f - metallic) * diffuseFactor;

                var red = baseColor.r * diffuseScale + emission.r;
                var green = baseColor.g * diffuseScale + emission.g;
                var blue = baseColor.b * diffuseScale + emission.b;

                var ndh = Mathf.Max(0f, Vector3.Dot(normal, halfKey));
                var specStrength = specularNorm * Mathf.Pow(ndh, shininess) * ndlKey;
                red += f0r * specStrength;
                green += f0g * specStrength;
                blue += f0b * specStrength;

                var reflected = 2f * nz * normal - view;
                var spotA = Mathf.Pow(Mathf.Max(0f, Vector3.Dot(reflected, softboxA)), 8f);
                var spotB = Mathf.Pow(Mathf.Max(0f, Vector3.Dot(reflected, softboxB)), 20f);
                var sky = Mathf.Clamp01(reflected.y * 0.5f + 0.5f);
                var environment = 0.16f + sky * 0.38f + spotA * 1.60f + spotB * 0.60f;
                var fresnel = Mathf.Pow(1f - Mathf.Clamp01(nz), 5f);
                var fr = f0r + (1f - f0r) * fresnel;
                var fg = f0g + (1f - f0g) * fresnel;
                var fb = f0b + (1f - f0b) * fresnel;
                red += environment * fr * envStrength;
                green += environment * fg * envStrength;
                blue += environment * fb * envStrength;

                var rim = Mathf.Pow(1f - Mathf.Clamp01(nz), 3f) * 0.07f;
                red += rim * (0.5f + baseColor.r * 0.5f);
                green += rim * (0.5f + baseColor.g * 0.5f);
                blue += rim * (0.5f + baseColor.b * 0.5f);

                var alpha = Mathf.Clamp01((1f - distance) * radius);
                var pixel = new Color(
                    Mathf.Lerp(background.r / 255f, Mathf.Clamp01(red), alpha),
                    Mathf.Lerp(background.g / 255f, Mathf.Clamp01(green), alpha),
                    Mathf.Lerp(background.b / 255f, Mathf.Clamp01(blue), alpha), 1f);
                _pixels[index] = pixel;
            }

            _texture.SetPixels32(_pixels);
            _texture.Apply(false, false);
        }

        private static Vector3 Rotate(Vector3 v, float cy, float sy, float cp, float sp)
        {
            var x1 = v.x * cy + v.z * sy;
            var z1 = -v.x * sy + v.z * cy;
            var y2 = v.y * cp - z1 * sp;
            var z2 = v.y * sp + z1 * cp;
            return new Vector3(x1, y2, z2);
        }
    }
}
#endif
