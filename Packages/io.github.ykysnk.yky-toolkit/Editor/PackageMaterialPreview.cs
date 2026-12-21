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
        internal string BaseTextureGuid = string.Empty;
        internal string EmissionTextureGuid = string.Empty;
        internal readonly List<string> ColorLines = new();
    }

    /// <summary>
    ///     Decoded texture pixels sampled by the lit material sphere. The source Texture2D is destroyed immediately.
    /// </summary>
    internal sealed class PackageMaterialTexture
    {
        private const int MaxSampledSize = 512;

        internal Color32[] Pixels = Array.Empty<Color32>();
        internal int Width;
        internal int Height;

        internal static PackageMaterialTexture? Create(byte[]? data)
        {
            if (data == null || data.Length == 0) return null;
            if (!PackageImageLoader.TryDecodeMaterialTexture(data, out var texture, out var width, out var height,
                    out _) || texture == null) return null;
            try
            {
                if (width <= 0 || height <= 0) return null;
                var source = texture.GetPixels32();
                if (source == null || source.Length < width * height) return null;
                if (Math.Max(width, height) <= MaxSampledSize)
                    return new PackageMaterialTexture { Pixels = source, Width = width, Height = height };

                // Keep large textures bounded; the preview is only rendered at 256 px anyway.
                var targetWidth = Math.Max(1, Mathf.Min(MaxSampledSize, width));
                var targetHeight = Math.Max(1, Mathf.Min(MaxSampledSize, height));
                var reduced = new Color32[targetWidth * targetHeight];
                for (var y = 0; y < targetHeight; y++)
                {
                    var sy = Mathf.Clamp(Mathf.FloorToInt((y + 0.5f) * height / targetHeight), 0, height - 1);
                    for (var x = 0; x < targetWidth; x++)
                    {
                        var sx = Mathf.Clamp(Mathf.FloorToInt((x + 0.5f) * width / targetWidth), 0, width - 1);
                        reduced[y * targetWidth + x] = source[sy * width + sx];
                    }
                }
                return new PackageMaterialTexture { Pixels = reduced, Width = targetWidth, Height = targetHeight };
            }
            catch (Exception)
            {
                return null;
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(texture);
            }
        }

        internal Color32 Sample(float u, float v)
        {
            if (Pixels.Length == 0 || Width <= 0 || Height <= 0) return new Color32(255, 255, 255, 255);
            var fx = Mathf.Repeat(u, 1f) * Width - 0.5f;
            var fy = Mathf.Clamp01(v) * (Height - 1);
            var x0 = Mathf.FloorToInt(fx);
            var y0 = Mathf.FloorToInt(fy);
            var tx = fx - x0;
            var ty = fy - y0;
            var x1 = Wrap(x0 + 1, Width);
            x0 = Wrap(x0, Width);
            var y1 = Mathf.Clamp(y0 + 1, 0, Height - 1);
            y0 = Mathf.Clamp(y0, 0, Height - 1);
            var c00 = Pixels[y0 * Width + x0];
            var c10 = Pixels[y0 * Width + x1];
            var c01 = Pixels[y1 * Width + x0];
            var c11 = Pixels[y1 * Width + x1];
            return new Color32(
                LerpByte(c00.r, c10.r, c01.r, c11.r, tx, ty),
                LerpByte(c00.g, c10.g, c01.g, c11.g, tx, ty),
                LerpByte(c00.b, c10.b, c01.b, c11.b, tx, ty),
                LerpByte(c00.a, c10.a, c01.a, c11.a, tx, ty));
        }

        private static byte LerpByte(byte a, byte b, byte c, byte d, float tx, float ty) =>
            (byte)Mathf.Clamp(Mathf.RoundToInt(Mathf.Lerp(Mathf.Lerp(a, b, tx), Mathf.Lerp(c, d, tx), ty)), 0, 255);

        private static int Wrap(int value, int size) => value >= 0 ? value % size : size - 1 - (-value - 1) % size;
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

            ParseTextureReferences(text, parsed);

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

        private static void ParseTextureReferences(string text, PackageMaterialInfo info)
        {
            var textures = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            string? currentProperty = null;
            foreach (var rawLine in text.Split('\n'))
            {
                var line = rawLine.TrimEnd('\r').Trim();
                if (line.Length == 0) continue;
                if (line.StartsWith("- ", StringComparison.Ordinal)) line = line.Substring(2).TrimStart();
                var colon = line.IndexOf(':');
                if (colon <= 0) continue;
                var key = line.Substring(0, colon).Trim();
                var value = line.Substring(colon + 1).Trim();
                if (key.Length == 0 || !(char.IsLetter(key[0]) || key[0] == '_')) continue;
                if (key.StartsWith("m_", StringComparison.Ordinal))
                {
                    if (key == "m_Texture" && !string.IsNullOrEmpty(currentProperty))
                    {
                        var guid = ExtractGuid(value);
                        if (!string.IsNullOrEmpty(guid)) textures[currentProperty!] = guid!;
                    }
                    continue;
                }

                currentProperty = key;
                if (value.Length > 0 && value.IndexOf("guid:", StringComparison.OrdinalIgnoreCase) >= 0)
                {
                    var guid = ExtractGuid(value);
                    if (!string.IsNullOrEmpty(guid)) textures[key] = guid!;
                }
            }

            info.BaseTextureGuid = PickTextureGuid(textures, new[]
            {
                "_BaseMap", "_MainTex", "_BaseColorMap", "_BaseColorTexture", "_Albedo", "_AlbedoMap",
                "_MainTexture", "_Texture", "_Tex", "_Diffuse"
            });
            info.EmissionTextureGuid = PickTextureGuid(textures, new[]
            {
                "_EmissionMap", "_EmissionTexture", "_EmissionTex"
            });
        }

        private static string PickTextureGuid(Dictionary<string, string> textures, string[] keys)
        {
            foreach (var key in keys)
                if (textures.TryGetValue(key, out var guid) && !string.IsNullOrEmpty(guid)) return guid;
            return string.Empty;
        }

        private static string? ExtractGuid(string text)
        {
            var match = Regex.Match(text, @"\bguid:\s*([0-9a-fA-F]{32})", RegexOptions.CultureInvariant);
            return match.Success ? match.Groups[1].Value : null;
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
        private readonly PackageMaterialTexture? _baseTexture;
        private readonly PackageMaterialTexture? _emissionTexture;
        private readonly Texture2D _texture;
        private readonly Color32[] _pixels;
        private readonly int _size;

        internal PackageMaterialView(PackageMaterialInfo info, PackageMaterialTexture? baseTexture = null,
            PackageMaterialTexture? emissionTexture = null, int size = TextureSize)
        {
            _info = info;
            _baseTexture = baseTexture;
            _emissionTexture = emissionTexture;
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
            // Studio lighting stays fixed in view space like Unity's material preview; dragging rotates the
            // material (textures) under those lights.
            var keyLight = BaseKeyLight;
            var fillLight = BaseFillLight;
            var softboxA = BaseSoftboxA;
            var softboxB = BaseSoftboxB;
            var halfKey = (keyLight + Vector3.forward).normalized;
            var view = Vector3.forward;

            var baseColor = _info.BaseColor;
            var emissionColor = _info.EmissionColor;
            var metallic = Mathf.Clamp01(_info.Metallic);
            var smoothness = Mathf.Clamp01(_info.Smoothness);
            var shininess = Mathf.Pow(2f, 1f + 10f * smoothness);
            var specularNorm = (shininess + 8f) / (8f * Mathf.PI);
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

                var baseR = baseColor.r;
                var baseG = baseColor.g;
                var baseB = baseColor.b;
                var emissionR = emissionColor.r;
                var emissionG = emissionColor.g;
                var emissionB = emissionColor.b;
                if (_baseTexture != null || _emissionTexture != null)
                {
                    var textureNormal = RotateInverse(normal, cy, sy, cp, sp);
                    var u = 0.5f + Mathf.Atan2(textureNormal.x, textureNormal.z) / (2f * Mathf.PI);
                    var v = 0.5f + Mathf.Asin(Mathf.Clamp(textureNormal.y, -1f, 1f)) / Mathf.PI;
                    if (_baseTexture != null)
                    {
                        var sample = _baseTexture.Sample(u, v);
                        baseR *= sample.r / 255f;
                        baseG *= sample.g / 255f;
                        baseB *= sample.b / 255f;
                    }
                    if (_emissionTexture != null)
                    {
                        var sample = _emissionTexture.Sample(u, v);
                        emissionR *= sample.r / 255f;
                        emissionG *= sample.g / 255f;
                        emissionB *= sample.b / 255f;
                    }
                }

                var f0r = Mathf.Lerp(0.04f, baseR, metallic);
                var f0g = Mathf.Lerp(0.04f, baseG, metallic);
                var f0b = Mathf.Lerp(0.04f, baseB, metallic);
                var ndlKey = Mathf.Max(0f, Vector3.Dot(normal, keyLight));
                var ndlFill = Mathf.Max(0f, Vector3.Dot(normal, fillLight));
                var diffuseFactor = 0.16f + ndlKey * 0.88f + ndlFill * 0.24f;
                var diffuseScale = (1f - metallic) * diffuseFactor;

                var red = baseR * diffuseScale + emissionR;
                var green = baseG * diffuseScale + emissionG;
                var blue = baseB * diffuseScale + emissionB;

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
                red += rim * (0.5f + baseR * 0.5f);
                green += rim * (0.5f + baseG * 0.5f);
                blue += rim * (0.5f + baseB * 0.5f);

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

        private static Vector3 RotateInverse(Vector3 v, float cy, float sy, float cp, float sp)
        {
            // Inverse of Rx(pitch) * Ry(yaw): first Rx(-pitch), then Ry(-yaw).
            var y1 = v.y * cp + v.z * sp;
            var z1 = -v.y * sp + v.z * cp;
            var x2 = v.x * cy - z1 * sy;
            var z2 = v.x * sy + z1 * cy;
            return new Vector3(x2, y1, z2);
        }
    }
}
#endif
