#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Text;
using System.Threading;

namespace io.github.ykysnk.ykyToolkit.Editor
{
    internal sealed class PackageArchiveEntry
    {
        internal string Guid = string.Empty;
        internal string Path = string.Empty;
        internal byte[]? Asset;
        internal bool AssetTooLarge;
        internal byte[]? Preview;
    }

    /// <summary>
    ///     Streams a .unitypackage tar.gz without extracting anything to disk. Only one asset's bytes are held at a
    ///     time, capped by the caller's size limit; the callback receives pathname, asset and preview.png for each
    ///     GUID group and may stop iteration by returning false.
    /// </summary>
    internal static class PackageArchiveReader
    {
        internal static string NormalizePath(string? path)
        {
            if (string.IsNullOrEmpty(path)) return string.Empty;
            var normalized = path!.Replace('\\', '/').Trim();
            while (normalized.StartsWith("./", StringComparison.Ordinal))
                normalized = normalized.Substring(2);
            if (normalized.Length > 0 && normalized[0] == '\uFEFF') normalized = normalized.Substring(1);
            return normalized.TrimEnd('\r', '\n');
        }

        internal static bool ForEachEntry(string? packagePath, int maxAssetBytes, int maxPreviewBytes,
            Func<PackageArchiveEntry, bool> onEntry, CancellationToken cancellationToken, out string error)
        {
            error = string.Empty;
            if (string.IsNullOrEmpty(packagePath) || !File.Exists(packagePath))
            {
                error = "label.package_preview.archive_not_found";
                return false;
            }

            try
            {
                using var file = File.OpenRead(packagePath!);
                using var gzip = new GZipStream(file, CompressionMode.Decompress);
                var header = new byte[512];
                string currentGuid = string.Empty;
                string currentPath = string.Empty;
                byte[]? currentAsset = null;
                byte[]? currentPreview = null;
                bool currentAssetTooLarge = false;
                var count = 0;

                bool FlushCurrent()
                {
                    if (currentPath.Length == 0)
                    {
                        currentAsset = null;
                        currentPreview = null;
                        currentAssetTooLarge = false;
                        return true;
                    }

                    var entry = new PackageArchiveEntry
                    {
                        Guid = currentGuid,
                        Path = currentPath,
                        Asset = currentAsset,
                        AssetTooLarge = currentAssetTooLarge,
                        Preview = currentPreview
                    };
                    currentPath = string.Empty;
                    currentAsset = null;
                    currentPreview = null;
                    currentAssetTooLarge = false;
                    count++;
                    return onEntry(entry);
                }

                while (true)
                {
                    if (cancellationToken.IsCancellationRequested) throw new OperationCanceledException();
                    if (!ReadExactly(gzip, header, 0, 512)) break;
                    if (IsZeroBlock(header)) break;

                    var name = ReadTarString(header, 0, 100);
                    var prefix = ReadTarString(header, 345, 155);
                    if (prefix.Length > 0) name = prefix + "/" + name;
                    var size = ParseTarSize(header, 124, 12);
                    var type = (char)header[156];
                    var normalizedName = name.Replace('\\', '/');
                    while (normalizedName.StartsWith("./", StringComparison.Ordinal))
                        normalizedName = normalizedName.Substring(2);

                    var slash = normalizedName.IndexOf('/');
                    var guid = slash > 0 ? normalizedName.Substring(0, slash) : string.Empty;
                    var member = slash > 0 ? normalizedName.Substring(slash + 1) : string.Empty;

                    if (currentGuid.Length > 0 && guid.Length > 0 &&
                        !string.Equals(guid, currentGuid, StringComparison.Ordinal))
                    {
                        if (!FlushCurrent()) return true;
                        currentGuid = string.Empty;
                    }
                    if (guid.Length > 0 && currentGuid.Length == 0) currentGuid = guid;

                    if (type == '5' || size <= 0)
                        continue;

                    if (member == "pathname")
                    {
                        var payload = ReadSmallPayload(gzip, size, 4096);
                        SkipPadding(gzip, size);
                        currentPath = NormalizePath(Encoding.UTF8.GetString(payload));
                        continue;
                    }

                    if (member == "asset")
                    {
                        if (size <= maxAssetBytes)
                        {
                            currentAsset = ReadSmallPayload(gzip, size, maxAssetBytes);
                        }
                        else
                        {
                            currentAssetTooLarge = true;
                            currentAsset = null;
                            SkipBytes(gzip, size);
                        }
                        SkipPadding(gzip, size);
                        continue;
                    }

                    if (member == "preview.png")
                    {
                        if (size <= maxPreviewBytes)
                            currentPreview = ReadSmallPayload(gzip, size, maxPreviewBytes);
                        else
                            SkipBytes(gzip, size);
                        SkipPadding(gzip, size);
                        continue;
                    }

                    SkipBytes(gzip, size);
                    SkipPadding(gzip, size);
                }

                if (!FlushCurrent()) return true;
                if (count == 0) error = "label.package_preview.archive_no_entries";
                return true;
            }
            catch (OperationCanceledException)
            {
                throw;
            }
            catch (Exception exception)
            {
                error = exception.Message;
                return false;
            }
        }

        internal static bool TryReadEntry(string? packagePath, string destinationPath, int maxAssetBytes,
            CancellationToken cancellationToken, out PackageArchiveEntry? entry, out string error)
        {
            entry = null;
            var target = NormalizePath(destinationPath);
            PackageArchiveEntry? foundEntry = null;
            var ok = ForEachEntry(packagePath, maxAssetBytes, 2 * 1024 * 1024, candidate =>
            {
                if (!string.Equals(NormalizePath(candidate.Path), target, StringComparison.OrdinalIgnoreCase))
                    return true;
                foundEntry = candidate;
                return false;
            }, cancellationToken, out error);
            entry = foundEntry;
            return ok && foundEntry != null;
        }

        internal static bool TryReadEntries(string? packagePath, IReadOnlyCollection<string> destinationPaths,
            int maxAssetBytes, CancellationToken cancellationToken,
            out Dictionary<string, PackageArchiveEntry> entries, out string error)
        {
            entries = new Dictionary<string, PackageArchiveEntry>(StringComparer.OrdinalIgnoreCase);
            var found = new Dictionary<string, PackageArchiveEntry>(StringComparer.OrdinalIgnoreCase);
            var targets = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var destinationPath in destinationPaths)
            {
                var normalized = NormalizePath(destinationPath);
                if (normalized.Length > 0) targets.Add(normalized);
            }
            if (targets.Count == 0)
            {
                error = string.Empty;
                return true;
            }

            var ok = ForEachEntry(packagePath, maxAssetBytes, 2 * 1024 * 1024, candidate =>
            {
                var normalized = NormalizePath(candidate.Path);
                if (!targets.Contains(normalized)) return true;
                found[normalized] = candidate;
                return found.Count < targets.Count;
            }, cancellationToken, out error);
            entries = found;
            return ok;
        }

        private static byte[] ReadSmallPayload(Stream stream, long size, int maxBytes)
        {
            var length = (int)Math.Min(size, maxBytes);
            var data = new byte[length];
            if (!ReadExactly(stream, data, 0, length)) throw new EndOfStreamException();
            if (size > length) SkipBytes(stream, size - length);
            return data;
        }

        private static bool ReadExactly(Stream stream, byte[] buffer, int offset, int count)
        {
            var read = 0;
            while (read < count)
            {
                var n = stream.Read(buffer, offset + read, count - read);
                if (n <= 0)
                {
                    if (read == 0) return false;
                    throw new EndOfStreamException();
                }
                read += n;
            }

            return true;
        }

        private static void SkipBytes(Stream stream, long count)
        {
            var buffer = new byte[8192];
            var remaining = count;
            while (remaining > 0)
            {
                var want = (int)Math.Min(buffer.Length, remaining);
                var n = stream.Read(buffer, 0, want);
                if (n <= 0) throw new EndOfStreamException();
                remaining -= n;
            }
        }

        private static void SkipPadding(Stream stream, long size)
        {
            var padding = (int)((512 - size % 512) % 512);
            if (padding > 0) SkipBytes(stream, padding);
        }

        private static bool IsZeroBlock(byte[] header)
        {
            for (var i = 0; i < header.Length; i++)
                if (header[i] != 0) return false;
            return true;
        }

        private static string ReadTarString(byte[] block, int offset, int length)
        {
            var end = offset;
            var max = offset + length;
            while (end < max && block[end] != 0) end++;
            return Encoding.UTF8.GetString(block, offset, end - offset).Trim();
        }

        private static long ParseTarSize(byte[] block, int offset, int length)
        {
            var value = 0L;
            var started = false;
            for (var i = offset; i < offset + length; i++)
            {
                var b = block[i];
                if (b == 0 || b == (byte)' ') continue;
                if (b < (byte)'0' || b > (byte)'7') break;
                started = true;
                value = (value << 3) + (b - (byte)'0');
            }

            return started ? value : 0;
        }
    }
}
#endif
