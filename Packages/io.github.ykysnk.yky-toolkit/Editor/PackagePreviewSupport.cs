#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using System.Threading;
using io.github.ykysnk.Localization.Editor;
using UnityEngine;
using UnityEngine.UIElements;

namespace io.github.ykysnk.ykyToolkit.Editor
{
    internal sealed class PackagePreviewIndex
    {
        internal Dictionary<string, byte[]> Previews { get; } = new(StringComparer.OrdinalIgnoreCase);
        internal Dictionary<string, byte[]> SmallAssets { get; } = new(StringComparer.OrdinalIgnoreCase);
        internal Dictionary<string, string> GuidToPaths { get; } = new(StringComparer.OrdinalIgnoreCase);
        internal string Error { get; set; } = string.Empty;
        internal bool Cancelled { get; set; }

        internal byte[]? FindPreview(string path) =>
            Previews.TryGetValue(PackageArchiveReader.NormalizePath(path), out var bytes) ? bytes : null;

        internal byte[]? FindAsset(string path) =>
            SmallAssets.TryGetValue(PackageArchiveReader.NormalizePath(path), out var bytes) ? bytes : null;

        internal string? FindPathByGuid(string? guid)
        {
            if (string.IsNullOrEmpty(guid)) return null;
            return GuidToPaths.TryGetValue(guid!, out var path) ? path : null;
        }
    }

    /// <summary>
    ///     Loads small archive payloads and preview.png thumbnails on a background thread for row icons and quick
    ///     previews. Nothing is extracted to disk and no Unity asset APIs are called here.
    /// </summary>
    internal static class PackagePreviewIndexLoader
    {
        private const int MaxArchiveAssetBytes = 8 * 1024 * 1024;
        private const int MaxArchivePreviewBytes = 1024 * 1024;
        private const long MaxTotalAssetBytes = 64L * 1024 * 1024;
        private const long MaxTotalPreviewBytes = 16L * 1024 * 1024;

        internal static PackagePreviewIndex Load(string packagePath, CancellationToken cancellationToken)
        {
            var index = new PackagePreviewIndex();
            try
            {
                long totalAssets = 0;
                long totalPreviews = 0;
                PackageArchiveReader.ForEachEntry(packagePath, MaxArchiveAssetBytes, MaxArchivePreviewBytes,
                    entry =>
                    {
                        if (cancellationToken.IsCancellationRequested) throw new OperationCanceledException();
                        var path = PackageArchiveReader.NormalizePath(entry.Path);
                        if (path.Length == 0) return true;
                        if (!string.IsNullOrEmpty(entry.Guid)) index.GuidToPaths[entry.Guid] = path;

                        if (entry.Preview != null && entry.Preview.Length <= MaxArchivePreviewBytes &&
                            totalPreviews + entry.Preview.Length <= MaxTotalPreviewBytes)
                        {
                            index.Previews[path] = entry.Preview;
                            totalPreviews += entry.Preview.Length;
                        }

                        if (entry.Asset == null || entry.Asset.Length > MaxArchiveAssetBytes) return true;
                        var extension = PackagePreviewFileTypes.GetExtension(path);
                        var keep = entry.Asset.Length <= 1024 * 1024 ||
                                   PackagePreviewFileTypes.IsImageExtension(extension) && entry.Asset.Length <= MaxArchiveAssetBytes ||
                                   (PackagePreviewFileTypes.IsModelExtension(extension) ||
                                    PackagePreviewFileTypes.IsMaterialExtension(extension) ||
                                    PackagePreviewFileTypes.IsPrefabExtension(extension)) &&
                                   entry.Asset.Length <= MaxArchiveAssetBytes;
                        if (!keep || totalAssets + entry.Asset.Length > MaxTotalAssetBytes) return true;
                        index.SmallAssets[path] = entry.Asset;
                        totalAssets += entry.Asset.Length;
                        return true;
                    }, cancellationToken, out var error);
                index.Error = error;
            }
            catch (OperationCanceledException)
            {
                index.Cancelled = true;
            }
            catch (Exception exception)
            {
                index.Error = exception.Message;
            }

            return index;
        }
    }

    internal static class PackagePreviewFileTypes
    {
        private static readonly char[] Separators = { '/', '\\' };

        private static readonly HashSet<string> ImageExtensions = new(StringComparer.OrdinalIgnoreCase)
        {
            ".png", ".jpg", ".jpeg", ".bmp", ".gif"
        };

        private static readonly HashSet<string> ModelExtensions = new(StringComparer.OrdinalIgnoreCase)
        {
            ".fbx", ".obj", ".mesh", ".dae", ".3ds", ".dxf", ".blend", ".gltf", ".glb", ".vrm", ".max", ".ma", ".mb"
        };

        private static readonly HashSet<string> MaterialExtensions = new(StringComparer.OrdinalIgnoreCase)
        {
            ".mat"
        };

        private static readonly HashSet<string> PrefabExtensions = new(StringComparer.OrdinalIgnoreCase)
        {
            ".prefab"
        };

        private static readonly HashSet<string> TextExtensions = new(StringComparer.OrdinalIgnoreCase)
        {
            ".cs", ".csx", ".txt", ".json", ".xml", ".yaml", ".yml", ".md", ".shader", ".cginc",
            ".hlsl", ".compute", ".uss", ".uxml", ".asmdef", ".asmref", ".csv", ".log", ".meta",
            ".asset", ".anim", ".controller", ".overridecontroller", ".mask", ".playable", ".preset",
            ".lighting", ".unity", ".inputactions", ".shadergraph", ".shadersubgraph", ".vfx", ".svg"
        };

        /// <summary>
        ///     Extracts a lower-case extension from an untrusted archive path without Path.GetExtension, which
        ///     validates characters on Windows and throws on names that are valid inside a tar archive.
        /// </summary>
        internal static string GetExtension(string? path)
        {
            if (string.IsNullOrEmpty(path)) return string.Empty;
            var value = path!;
            var slash = value.LastIndexOfAny(Separators);
            var dot = value.LastIndexOf('.');
            if (dot <= slash || dot >= value.Length - 1) return string.Empty;
            var length = value.Length - dot;
            if (length > 24) return string.Empty;
            return value.Substring(dot).ToLowerInvariant();
        }

        internal static bool IsImageExtension(string extension) =>
            !string.IsNullOrEmpty(extension) && ImageExtensions.Contains(extension);

        internal static bool IsModelExtension(string extension) =>
            !string.IsNullOrEmpty(extension) && ModelExtensions.Contains(extension);

        internal static bool IsMaterialExtension(string extension) =>
            !string.IsNullOrEmpty(extension) && MaterialExtensions.Contains(extension);

        internal static bool IsPrefabExtension(string extension) =>
            !string.IsNullOrEmpty(extension) && PrefabExtensions.Contains(extension);

        internal static bool IsTextExtension(string extension) =>
            !string.IsNullOrEmpty(extension) && TextExtensions.Contains(extension);
    }

    /// <summary>
    ///     Bounded image decoding for untrusted package images. Dimensions are checked from image headers before Unity
    ///     decodes pixels, so a small header cannot request an unbounded texture allocation.
    /// </summary>
    internal static class PackageImageLoader
    {
        private const int MaxDimension = 4096;
        private const int MaxPixels = 4 * 1024 * 1024;
        private const int MaxMaterialPixels = 16 * 1024 * 1024;
        private const int MaxImageBytes = 32 * 1024 * 1024;

        internal static bool TryDecode(byte[]? data, out Texture2D? texture, out int width, out int height,
            out string error) =>
            TryDecode(data, MaxPixels, out texture, out width, out height, out error);

        internal static bool TryDecodeMaterialTexture(byte[]? data, out Texture2D? texture, out int width,
            out int height, out string error) =>
            TryDecode(data, MaxMaterialPixels, out texture, out width, out height, out error);

        private static bool TryDecode(byte[]? data, int maxPixels, out Texture2D? texture, out int width,
            out int height, out string error)
        {
            texture = null;
            width = 0;
            height = 0;
            error = string.Empty;
            if (data == null || data.Length == 0)
            {
                error = "label.package_preview.image_empty".S();
                return false;
            }
            if (data.Length > MaxImageBytes)
            {
                error = "label.package_import_window.image_too_large".S();
                return false;
            }
            if (!TryReadDimensions(data, out width, out height))
            {
                error = "label.package_preview.image_invalid_header".S();
                return false;
            }
            if (width <= 0 || height <= 0 || width > MaxDimension || height > MaxDimension ||
                (long)width * height > maxPixels)
            {
                error = "label.package_preview.image_dimensions_limit".Sf(width, height);
                return false;
            }

            var candidate = new Texture2D(2, 2, TextureFormat.RGBA32, false);
            try
            {
                if (!candidate.LoadImage(data, false))
                {
                    UnityEngine.Object.DestroyImmediate(candidate);
                    error = "label.package_preview.image_unity_decode".S();
                    return false;
                }
                if (candidate.width <= 0 || candidate.height <= 0 ||
                    candidate.width > MaxDimension || candidate.height > MaxDimension ||
                    (long)candidate.width * candidate.height > maxPixels)
                {
                    UnityEngine.Object.DestroyImmediate(candidate);
                    error = "label.package_preview.image_decoded_limit".S();
                    return false;
                }

                texture = candidate;
                width = candidate.width;
                height = candidate.height;
                return true;
            }
            catch (Exception exception)
            {
                try { UnityEngine.Object.DestroyImmediate(candidate); }
                catch (Exception) { }
                error = exception.Message;
                return false;
            }
        }

        internal static bool TryCreateThumbnail(byte[]? data, int size, out Texture2D? thumbnail, out string error)
        {
            thumbnail = null;
            if (!TryDecode(data, out var full, out _, out _, out error) || full == null) return false;
            try
            {
                var sourceWidth = full.width;
                var sourceHeight = full.height;
                var source = full.GetPixels32();
                if (source == null || source.Length < sourceWidth * sourceHeight)
                {
                    error = "label.package_preview.image_pixels_unreadable".S();
                    return false;
                }

                var square = new Color32[size * size];
                var background = new Color32(0, 0, 0, 0);
                for (var i = 0; i < square.Length; i++) square[i] = background;
                var scale = Math.Min((float)size / sourceWidth, (float)size / sourceHeight);
                var targetWidth = Math.Max(1, Mathf.RoundToInt(sourceWidth * scale));
                var targetHeight = Math.Max(1, Mathf.RoundToInt(sourceHeight * scale));
                var offsetX = (size - targetWidth) / 2;
                var offsetY = (size - targetHeight) / 2;
                for (var y = 0; y < targetHeight; y++)
                {
                    var sy = Mathf.Clamp(Mathf.FloorToInt((y + 0.5f) * sourceHeight / targetHeight), 0, sourceHeight - 1);
                    for (var x = 0; x < targetWidth; x++)
                    {
                        var sx = Mathf.Clamp(Mathf.FloorToInt((x + 0.5f) * sourceWidth / targetWidth), 0, sourceWidth - 1);
                        square[(offsetY + y) * size + offsetX + x] = source[sy * sourceWidth + sx];
                    }
                }

                var result = new Texture2D(size, size, TextureFormat.RGBA32, false);
                result.SetPixels32(square);
                result.Apply(false, true);
                thumbnail = result;
                return true;
            }
            catch (Exception exception)
            {
                error = exception.Message;
                return false;
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(full);
            }
        }

        private static bool TryReadDimensions(byte[] data, out int width, out int height)
        {
            width = 0;
            height = 0;
            if (data.Length >= 24 && data[0] == 0x89 && data[1] == 0x50 && data[2] == 0x4E && data[3] == 0x47 &&
                data[4] == 0x0D && data[5] == 0x0A && data[6] == 0x1A && data[7] == 0x0A)
            {
                width = ReadBigEndianInt32(data, 16);
                height = ReadBigEndianInt32(data, 20);
                return true;
            }

            if (data.Length >= 26 && data[0] == (byte)'B' && data[1] == (byte)'M')
            {
                width = SafeAbs(BitConverter.ToInt32(data, 18));
                height = SafeAbs(BitConverter.ToInt32(data, 22));
                return width > 0 && height > 0;
            }

            if (data.Length >= 10 && data[0] == (byte)'G' && data[1] == (byte)'I' && data[2] == (byte)'F')
            {
                width = data[6] | (data[7] << 8);
                height = data[8] | (data[9] << 8);
                return width > 0 && height > 0;
            }

            if (data.Length >= 4 && data[0] == 0xFF && data[1] == 0xD8)
            {
                var offset = 2;
                while (offset + 3 < data.Length)
                {
                    if (data[offset] != 0xFF)
                    {
                        offset++;
                        continue;
                    }
                    while (offset < data.Length && data[offset] == 0xFF) offset++;
                    if (offset >= data.Length) break;
                    var marker = data[offset++];
                    if (marker == 0xD8 || marker == 0xD9 || marker == 0x01 ||
                        marker >= 0xD0 && marker <= 0xD7) continue;
                    if (offset + 2 > data.Length) break;
                    var length = (data[offset] << 8) | data[offset + 1];
                    if (length < 2 || offset + length > data.Length) break;
                    if (marker >= 0xC0 && marker <= 0xCF && marker != 0xC4 && marker != 0xC8 && marker != 0xCC)
                    {
                        if (offset + 7 > data.Length) return false;
                        height = (data[offset + 3] << 8) | data[offset + 4];
                        width = (data[offset + 5] << 8) | data[offset + 6];
                        return width > 0 && height > 0;
                    }
                    offset += length;
                }
            }

            return false;
        }

        private static int ReadBigEndianInt32(byte[] data, int offset) =>
            (data[offset] << 24) | (data[offset + 1] << 16) | (data[offset + 2] << 8) | data[offset + 3];

        private static int SafeAbs(int value) => value == int.MinValue ? int.MaxValue : Math.Abs(value);
    }

    internal static class PackagePreviewText
    {
        // Each chunk is rendered into its own UI Toolkit Label (4 vertices per glyph), so stay well below Unity's
        // 65535-vertex limit per VisualElement: 8000 characters allocate at most about 32000 vertices.
        internal const int MaxPreviewChars = 8_000;
        // The gutter label carries one number per logical line, so many short lines can exceed the vertex limit
        // even when the code chunk is within MaxPreviewChars.
        internal const int MaxPreviewLines = 800;

        internal sealed class Chunk
        {
            internal readonly int Start;
            internal readonly int Length;
            internal readonly int StartLine;
            internal readonly bool Continuation;

            internal Chunk(int start, int length, int startLine = 1, bool continuation = false)
            {
                Start = start;
                Length = length;
                StartLine = startLine;
                Continuation = continuation;
            }
        }

        internal static string DecodeSafe(byte[]? data, int maxChars, out bool truncated, out bool binary) =>
            Decode(data, maxChars, out truncated, out binary);

        internal static string DecodeAll(byte[]? data, out bool binary) =>
            Decode(data, int.MaxValue, out _, out binary);

        internal static List<Chunk> SplitChunks(string text, int maxChars)
        {
            var chunks = new List<Chunk>();
            if (text.Length == 0)
            {
                chunks.Add(new Chunk(0, 0));
                return chunks;
            }

            var start = 0;
            var line = 1;
            var continuation = false;
            while (start < text.Length)
            {
                var remaining = text.Length - start;
                var limit = start + Math.Min(maxChars, remaining);
                var lineLimit = -1;
                var newlineCount = 0;
                for (var i = start; i < limit; i++)
                {
                    if (text[i] != '\n') continue;
                    newlineCount++;
                    if (newlineCount == MaxPreviewLines)
                    {
                        lineLimit = i;
                        break;
                    }
                }

                if (lineLimit >= 0)
                {
                    // Omit the boundary newline; the next chunk's label already starts on a new line.
                    var length = lineLimit - start;
                    chunks.Add(new Chunk(start, length, line, continuation));
                    line += CountNewlines(text, start, length) + 1;
                    start = lineLimit + 1;
                    continuation = false;
                    continue;
                }

                if (limit >= text.Length)
                {
                    chunks.Add(new Chunk(start, remaining, line, continuation));
                    break;
                }

                var newline = text.LastIndexOf('\n', limit - 1, limit - start);
                if (newline > start)
                {
                    var length = newline - start;
                    chunks.Add(new Chunk(start, length, line, continuation));
                    line += CountNewlines(text, start, length) + 1;
                    start = newline + 1;
                    continuation = false;
                    continue;
                }

                var end = limit;
                if (end < text.Length && char.IsLowSurrogate(text[end])) end--;
                var hardLength = end - start;
                chunks.Add(new Chunk(start, hardLength, line, continuation));
                line += CountNewlines(text, start, hardLength);
                continuation = hardLength > 0 && text[end - 1] != '\n';
                start = end;
            }

            return chunks;
        }

        private static int CountNewlines(string text, int start, int length)
        {
            var count = 0;
            var end = start + length;
            for (var i = start; i < end; i++)
                if (text[i] == '\n') count++;
            return count;
        }

        internal static float EstimateGutterWidth(int maxLineNumber, bool markerColumn)
        {
            var digits = Math.Max(2, maxLineNumber.ToString(CultureInfo.InvariantCulture).Length);
            return 14f + (digits + (markerColumn ? 2 : 0)) * 6.2f;
        }

        internal static string BuildLineNumberGutter(string text, int startLine, bool continuation, int markedLine,
            Func<string, int> countVisualLines)
        {
            var lines = text.Split('\n');
            var builder = new StringBuilder(lines.Length * 6);
            var lineNumber = startLine;
            for (var i = 0; i < lines.Length; i++)
            {
                if (i > 0) builder.Append('\n');
                var showNumber = !(i == 0 && continuation) && startLine > 0;
                if (showNumber)
                {
                    if (markedLine > 0) builder.Append(lineNumber == markedLine ? "> " : "  ");
                    builder.Append(lineNumber.ToString(CultureInfo.InvariantCulture));
                }

                var visualLines = Math.Max(1, countVisualLines(lines[i]));
                for (var visualLine = 1; visualLine < visualLines; visualLine++) builder.Append('\n');
                lineNumber++;
            }

            return builder.ToString();
        }

        private static string Decode(byte[]? data, int maxChars, out bool truncated, out bool binary)
        {
            truncated = false;
            binary = false;
            if (data == null || data.Length == 0) return string.Empty;

            var sample = Math.Min(data.Length, 4096);
            for (var i = 0; i < sample; i++)
                if (data[i] == 0)
                {
                    binary = true;
                    break;
                }
            if (binary) return string.Empty;

            var byteLimit = maxChars >= int.MaxValue / 4
                ? data.Length
                : Math.Min(data.Length, Math.Max(4096, maxChars * 4));
            var text = Encoding.UTF8.GetString(data, 0, byteLimit);
            if (text.Length > 0 && text[0] == '\uFEFF') text = text.Substring(1);
            if (byteLimit < data.Length || text.Length > maxChars) truncated = true;

            var builder = new StringBuilder(Math.Min(text.Length, maxChars));
            for (var i = 0; i < text.Length && builder.Length < maxChars; i++)
            {
                var c = text[i];
                if (c == '\r') continue;
                if (c == '\n')
                {
                    builder.Append('\n');
                    continue;
                }
                if (c == '\t')
                {
                    builder.Append("    ");
                    continue;
                }
                if (c < 0x20 || c == 0x7F || c == '\uFFFD')
                {
                    builder.Append(' ');
                    continue;
                }
                // Strip bidi overrides and invisible format characters so previewed text cannot spoof its display.
                if (c >= '\u202A' && c <= '\u202E' || c >= '\u2066' && c <= '\u2069' ||
                    c == '\u200E' || c == '\u200F' || c == '\u061C' || c == '\uFEFF' || c == '\u00AD')
                    continue;
                if (c >= '\u200B' && c <= '\u200D') continue;
                if (char.IsControl(c))
                {
                    builder.Append(' ');
                    continue;
                }
                builder.Append(c);
            }

            if (builder.Length >= maxChars) truncated = true;
            return builder.ToString();
        }

        internal static string SanitizeForLabel(string text)
        {
            if (string.IsNullOrEmpty(text) || text.IndexOf('\\') < 0) return text;
            var builder = new StringBuilder(text.Length + 8);
            for (var i = 0; i < text.Length; i++)
            {
                builder.Append(text[i]);
                if (text[i] == '\\' && i + 1 < text.Length &&
                    (text[i + 1] == 'u' || text[i + 1] == 'U'))
                    builder.Append('\u200B');
            }

            return builder.ToString();
        }

        internal static string FormatBytes(long bytes)
        {
            if (bytes < 1024) return bytes.ToString(CultureInfo.InvariantCulture) + " B";
            if (bytes < 1024 * 1024)
                return (bytes / 1024.0).ToString("0.#", CultureInfo.InvariantCulture) + " KB";
            return (bytes / (1024.0 * 1024.0)).ToString("0.##", CultureInfo.InvariantCulture) + " MB";
        }
    }

    internal sealed class PackagePreviewMeasuredLabel : Label
    {
        private float _singleLineHeight = -1f;
        private float _lineStep = -1f;

        internal int CountVisualLines(string line, float width)
        {
            if (string.IsNullOrEmpty(line) || width <= 0f) return 1;
            EnsureMetrics();
            if (_lineStep <= 0f) return 1;
            var height = MeasureAtMost(PackagePreviewText.SanitizeForLabel(line), width).y;
            if (float.IsNaN(height) || height <= _singleLineHeight + 0.5f) return 1;
            return Mathf.Max(1, Mathf.RoundToInt((height - _singleLineHeight) / _lineStep) + 1);
        }

        private void EnsureMetrics()
        {
            if (_lineStep > 0f) return;
            var single = MeasureAtMost("A", 100000f).y;
            if (float.IsNaN(single) || single <= 0f) return;
            _singleLineHeight = single;
            var sample = new StringBuilder(128);
            const int sampleLines = 50;
            for (var i = 0; i < sampleLines; i++)
            {
                if (i > 0) sample.Append('\n');
                sample.Append('A');
            }

            var multi = MeasureAtMost(sample.ToString(), 100000f).y;
            if (float.IsNaN(multi) || multi <= single) return;
            _lineStep = (multi - single) / (sampleLines - 1);
        }

        private Vector2 MeasureAtMost(string text, float width) =>
            MeasureTextSize(text, width, MeasureMode.AtMost, 0f, MeasureMode.Undefined);
    }
}
#endif
