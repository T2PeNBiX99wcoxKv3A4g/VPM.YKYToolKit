#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Text;
using System.Text.RegularExpressions;
using io.github.ykysnk.Localization.Editor;
using UnityEngine;

namespace io.github.ykysnk.ykyToolkit.Editor
{
    /// <summary>
    ///     Normalized, in-memory mesh for the static, non-importing model preview. Vertices are centered and scaled to a
    ///     unit radius so a render can rotate the mesh freely without clipping.
    /// </summary>
    internal sealed class PackageModelMesh
    {
        internal string Format = "Mesh";
        internal Vector3[] Vertices = Array.Empty<Vector3>();
        internal int[] Triangles = Array.Empty<int>();
        internal Vector3[] FaceNormals = Array.Empty<Vector3>();
        internal bool Truncated;

        internal int VertexCount => Vertices.Length;
        internal int TriangleCount => Triangles.Length / 3;

        internal string BuildSummary()
        {
            var summary = "label.package_preview.model_mesh_summary".Sf(Format, TriangleCount, VertexCount);
            if (Truncated)
                summary += " " + "label.package_preview.model_mesh_truncated".S();
            return summary;
        }
    }

    internal sealed class PackageModelBuilder
    {
        internal const int MaxVertices = 150_000;
        internal const int MaxTriangles = 60_000;

        private readonly List<Vector3> _vertices = new();
        private readonly List<int> _triangles = new();

        internal string Format = "Mesh";
        internal bool Truncated;

        internal int VertexCount => _vertices.Count;
        internal int TriangleCount => _triangles.Count / 3;
        internal bool IsFull => VertexCount >= MaxVertices || TriangleCount >= MaxTriangles;

        internal int AddVertex(Vector3 value)
        {
            if (_vertices.Count >= MaxVertices)
            {
                Truncated = true;
                return -1;
            }

            if (float.IsNaN(value.x) || float.IsNaN(value.y) || float.IsNaN(value.z) ||
                float.IsInfinity(value.x) || float.IsInfinity(value.y) || float.IsInfinity(value.z))
                value = Vector3.zero;
            _vertices.Add(value);
            return _vertices.Count - 1;
        }

        internal bool AddTriangle(int a, int b, int c)
        {
            if (TriangleCount >= MaxTriangles)
            {
                Truncated = true;
                return false;
            }
            if (a < 0 || b < 0 || c < 0 || a >= _vertices.Count || b >= _vertices.Count || c >= _vertices.Count)
                return false;

            _triangles.Add(a);
            _triangles.Add(b);
            _triangles.Add(c);
            return true;
        }

        internal void AppendGeometry(Vector3[]? vertices, int vertexCount, int[]? indices, int indexCount)
        {
            if (vertices == null || indices == null || vertexCount < 3 || indexCount < 3) return;
            var available = MaxVertices - _vertices.Count;
            if (available < 3)
            {
                Truncated = true;
                return;
            }

            var add = Math.Min(vertexCount, available);
            if (add < vertexCount) Truncated = true;
            var baseIndex = _vertices.Count;
            for (var i = 0; i < add; i++) AddVertex(vertices[i]);

            var trianglesBefore = _triangles.Count;
            var first = -1;
            var previous = -1;
            var polygonValid = true;
            for (var i = 0; i < indexCount; i++)
            {
                var raw = indices[i];
                var isEnd = raw < 0;
                var local = isEnd ? ~raw : raw;
                if (local >= 0 && local < add)
                {
                    if (polygonValid)
                    {
                        var mapped = baseIndex + local;
                        if (first < 0)
                        {
                            first = mapped;
                        }
                        else if (previous < 0)
                        {
                            previous = mapped;
                        }
                        else
                        {
                            if (TriangleCount >= MaxTriangles)
                            {
                                Truncated = true;
                                break;
                            }
                            _triangles.Add(first);
                            _triangles.Add(previous);
                            _triangles.Add(mapped);
                            previous = mapped;
                        }
                    }
                }
                else
                {
                    polygonValid = false;
                }

                if (isEnd)
                {
                    first = -1;
                    previous = -1;
                    polygonValid = true;
                }
            }

            if (_triangles.Count == trianglesBefore) _vertices.RemoveRange(baseIndex, add);
        }

        internal PackageModelMesh? Build()
        {
            if (_triangles.Count < 3 || _vertices.Count < 3) return null;

            var min = _vertices[0];
            var max = _vertices[0];
            foreach (var vertex in _vertices)
            {
                min = Vector3.Min(min, vertex);
                max = Vector3.Max(max, vertex);
            }

            var center = (min + max) * 0.5f;
            var radiusSquared = 0f;
            foreach (var vertex in _vertices)
            {
                var offset = vertex - center;
                var distance = offset.sqrMagnitude;
                if (distance > radiusSquared) radiusSquared = distance;
            }
            if (radiusSquared <= 1e-12f || float.IsNaN(radiusSquared) || float.IsInfinity(radiusSquared)) return null;

            var inverseRadius = 1f / Mathf.Sqrt(radiusSquared);
            var normalized = new Vector3[_vertices.Count];
            for (var i = 0; i < normalized.Length; i++) normalized[i] = (_vertices[i] - center) * inverseRadius;

            var triangles = _triangles.ToArray();
            var normals = new Vector3[triangles.Length / 3];
            for (var i = 0; i < normals.Length; i++)
            {
                var a = normalized[triangles[i * 3]];
                var b = normalized[triangles[i * 3 + 1]];
                var c = normalized[triangles[i * 3 + 2]];
                var normal = Vector3.Cross(b - a, c - a);
                var magnitude = normal.magnitude;
                normals[i] = magnitude > 1e-8f ? normal / magnitude : Vector3.zero;
            }

            return new PackageModelMesh
            {
                Format = Format,
                Vertices = normalized,
                Triangles = triangles,
                FaceNormals = normals,
                Truncated = Truncated
            };
        }
    }

    /// <summary>
    ///     Software renderer for the rotatable model preview. It consumes only parsed plain numeric vertex/index data and
    ///     never creates a Unity Mesh, imports the asset or invokes the model importer.
    /// </summary>
    internal sealed class PackageModelView
    {
        internal const int TextureSize = 256;
        internal const float DefaultYaw = 120f;
        internal const float DefaultPitch = -20f;

        private static readonly Vector3 LightDirection = new Vector3(-0.45f, 0.55f, 0.70f).normalized;
        private static readonly Color32 Background = new Color32(28, 32, 40, 255);

        private readonly PackageModelMesh _mesh;
        private readonly Texture2D _texture;
        private readonly Vector3[] _rotated;
        private readonly Vector3[] _projected;
        private readonly float[] _depth;
        private readonly Color32[] _pixels;
        private readonly int _size;

        internal PackageModelView(PackageModelMesh mesh, int size = TextureSize)
        {
            _mesh = mesh;
            _size = size;
            _rotated = new Vector3[mesh.Vertices.Length];
            _projected = new Vector3[mesh.Vertices.Length];
            _depth = new float[size * size];
            _pixels = new Color32[size * size];
            for (var i = 0; i < _pixels.Length; i++) _pixels[i] = Background;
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
            var center = _size * 0.5f;
            var half = _size * 0.42f;

            var vertices = _mesh.Vertices;
            for (var i = 0; i < vertices.Length; i++)
            {
                var v = vertices[i];
                var x1 = v.x * cy + v.z * sy;
                var z1 = -v.x * sy + v.z * cy;
                var y2 = v.y * cp - z1 * sp;
                var z2 = v.y * sp + z1 * cp;
                _rotated[i] = new Vector3(x1, y2, z2);
                // Texture2D row 0 is the bottom row, so project Y upward like Unity's camera view.
                _projected[i] = new Vector3(center + x1 * half, center + y2 * half, z2);
            }

            for (var i = 0; i < _pixels.Length; i++)
            {
                _pixels[i] = Background;
                _depth[i] = float.PositiveInfinity;
            }

            var triangles = _mesh.Triangles;
            var faceNormals = _mesh.FaceNormals;
            var light = LightDirection;
            for (var t = 0; t < faceNormals.Length; t++)
            {
                var normal = faceNormals[t];
                var nx1 = normal.x * cy + normal.z * sy;
                var nz1 = -normal.x * sy + normal.z * cy;
                var ny2 = normal.y * cp - nz1 * sp;
                var nz2 = normal.y * sp + nz1 * cp;
                var brightness = 0.34f + 0.66f * Mathf.Clamp01(Mathf.Abs(
                    nx1 * light.x + ny2 * light.y + nz2 * light.z));
                var color = new Color32((byte)Mathf.Clamp(132f * brightness, 0f, 255f),
                    (byte)Mathf.Clamp(170f * brightness, 0f, 255f),
                    (byte)Mathf.Clamp(235f * brightness, 0f, 255f), 255);

                var ia = triangles[t * 3];
                var ib = triangles[t * 3 + 1];
                var ic = triangles[t * 3 + 2];
                if (ia < 0 || ib < 0 || ic < 0 || ia >= _projected.Length || ib >= _projected.Length ||
                    ic >= _projected.Length) continue;

                var a = _projected[ia];
                var b = _projected[ib];
                var c = _projected[ic];
                var area = (b.x - a.x) * (c.y - a.y) - (b.y - a.y) * (c.x - a.x);
                if (Mathf.Abs(area) < 1e-5f) continue;

                var minX = Mathf.Clamp(Mathf.FloorToInt(Mathf.Min(a.x, Mathf.Min(b.x, c.x))), 0, _size - 1);
                var maxX = Mathf.Clamp(Mathf.CeilToInt(Mathf.Max(a.x, Mathf.Max(b.x, c.x))), 0, _size - 1);
                var minY = Mathf.Clamp(Mathf.FloorToInt(Mathf.Min(a.y, Mathf.Min(b.y, c.y))), 0, _size - 1);
                var maxY = Mathf.Clamp(Mathf.CeilToInt(Mathf.Max(a.y, Mathf.Max(b.y, c.y))), 0, _size - 1);
                for (var y = minY; y <= maxY; y++)
                for (var x = minX; x <= maxX; x++)
                {
                    var px = x + 0.5f;
                    var py = y + 0.5f;
                    var w0 = ((b.x - a.x) * (py - a.y) - (b.y - a.y) * (px - a.x)) / area;
                    var w1 = ((c.x - b.x) * (py - b.y) - (c.y - b.y) * (px - b.x)) / area;
                    var w2 = 1f - w0 - w1;
                    if (w0 < 0f || w1 < 0f || w2 < 0f) continue;
                    var z = a.z * w2 + b.z * w0 + c.z * w1;
                    var index = y * _size + x;
                    if (z >= _depth[index]) continue;
                    _depth[index] = z;
                    _pixels[index] = color;
                }
            }

            _texture.SetPixels32(_pixels);
            _texture.Apply(false, false);
        }
    }

    /// <summary>
    ///     Static parsers for OBJ, ASCII FBX and binary FBX triangle/polygon data. Everything is bounds checked and capped;
    ///     no importer, asset database or package code is involved.
    /// </summary>
    internal static class PackageModelParser
    {
        private const int MaxPolygonIndices = 200_000;
        private const int MaxFbxNodes = 200_000;
        private const int MaxFbxGeometryChildren = 4096;
        private const int MaxFbxCompressedBytes = 16 * 1024 * 1024;
        private static readonly byte[] FbxBinarySignature = Encoding.ASCII.GetBytes("Kaydara FBX Binary  ");

        private struct FbxNodeHeader
        {
            internal string Name;
            internal int EndOffset;
            internal int PropsStart;
            internal int ChildrenStart;
            internal bool IsNull;
        }

        internal static bool TryParse(byte[]? data, string extension, out PackageModelMesh? mesh, out string error)
        {
            mesh = null;
            error = string.Empty;
            if (data == null || data.Length == 0)
            {
                error = "label.package_preview.model_no_data".S();
                return false;
            }

            switch (extension)
            {
                case ".obj":
                    return TryParseObj(data, out mesh, out error);
                case ".fbx":
                    if (IsBinaryFbx(data)) return TryParseBinaryFbx(data, out mesh, out error);
                    return TryParseAsciiFbx(data, out mesh, out error);
                case ".mesh":
                    if (IsBinaryFbx(data)) return TryParseBinaryFbx(data, out mesh, out error);
                    var meshText = PackagePreviewText.DecodeSafe(data, 4_000_000, out _, out var meshBinary);
                    if (!meshBinary && meshText.IndexOf("Vertices:", StringComparison.Ordinal) >= 0)
                        return TryParseAsciiFbx(data, out mesh, out error);
                    if (!meshBinary &&
                        (meshText.StartsWith("f ", StringComparison.Ordinal) ||
                         meshText.IndexOf("\nf ", StringComparison.Ordinal) >= 0) &&
                        (meshText.StartsWith("v ", StringComparison.Ordinal) ||
                         meshText.IndexOf("\nv ", StringComparison.Ordinal) >= 0))
                        return TryParseObj(data, out mesh, out error);
                    error = "label.package_preview.mesh_no_mesh".S();
                    return false;
                default:
                    error = "label.package_preview.model_rotation_unsupported".S();
                    return false;
            }
        }

        private static bool IsBinaryFbx(byte[] data)
        {
            if (data.Length < 27 || data.Length < 20 + 3) return false;
            for (var i = 0; i < FbxBinarySignature.Length; i++)
                if (data[i] != FbxBinarySignature[i]) return false;
            return data[20] == 0 && data[21] == 0x1A && data[22] == 0;
        }

        // ---------- OBJ ----------

        private static bool TryParseObj(byte[] data, out PackageModelMesh? mesh, out string error)
        {
            mesh = null;
            error = string.Empty;
            var text = PackagePreviewText.DecodeSafe(data, 4_000_000, out _, out var binary);
            if (binary)
            {
                error = "label.package_preview.obj_binary".S();
                return false;
            }

            var builder = new PackageModelBuilder { Format = "OBJ" };
            var sourceVertexCount = 0;
            foreach (var rawLine in text.Split('\n'))
            {
                var line = rawLine.Trim();
                if (line.Length == 0 || line[0] == '#') continue;
                if (line.StartsWith("v ", StringComparison.Ordinal) ||
                    line.StartsWith("v\t", StringComparison.Ordinal))
                {
                    var parts = SplitWhitespace(line);
                    if (parts.Length < 4) continue;
                    if (!TryFloat(parts[1], out var x) || !TryFloat(parts[2], out var y) ||
                        !TryFloat(parts[3], out var z)) continue;
                    sourceVertexCount++;
                    builder.AddVertex(new Vector3(x, y, z));
                    continue;
                }

                if (!line.StartsWith("f ", StringComparison.Ordinal) &&
                    !line.StartsWith("f\t", StringComparison.Ordinal)) continue;
                if (builder.TriangleCount >= PackageModelBuilder.MaxTriangles)
                {
                    builder.Truncated = true;
                    break;
                }

                var faceParts = SplitWhitespace(line);
                if (faceParts.Length < 4) continue;
                var polygon = new List<int>(faceParts.Length - 1);
                for (var i = 1; i < faceParts.Length; i++)
                {
                    var indexText = faceParts[i].Split('/')[0];
                    if (!int.TryParse(indexText, NumberStyles.Integer, CultureInfo.InvariantCulture, out var index))
                        continue;
                    if (index < 0) index = sourceVertexCount + index;
                    else index--;
                    if (index >= 0 && index < builder.VertexCount) polygon.Add(index);
                }
                if (polygon.Count < 3) continue;

                for (var i = 1; i + 1 < polygon.Count; i++)
                    if (!builder.AddTriangle(polygon[0], polygon[i], polygon[i + 1])) break;
            }

            mesh = builder.Build();
            if (mesh != null) return true;
            error = "label.package_preview.obj_no_faces".S();
            return false;
        }

        // ---------- ASCII FBX ----------

        private static bool TryParseAsciiFbx(byte[] data, out PackageModelMesh? mesh, out string error)
        {
            mesh = null;
            error = string.Empty;
            var text = PackagePreviewText.DecodeSafe(data, 4_000_000, out _, out var binary);
            if (binary || text.IndexOf("Vertices:", StringComparison.Ordinal) < 0)
            {
                error = "label.package_preview.fbx_no_mesh".S();
                return false;
            }

            var builder = new PackageModelBuilder { Format = "FBX" };
            var foundGeometry = false;
            var searchFrom = 0;
            while (searchFrom < text.Length && !builder.IsFull)
            {
                var geometryIndex = text.IndexOf("Geometry:", searchFrom, StringComparison.Ordinal);
                if (geometryIndex < 0) break;
                var openBrace = text.IndexOf('{', geometryIndex);
                if (openBrace < 0) break;
                var closeBrace = FindMatchingBrace(text, openBrace);
                if (closeBrace < 0) break;
                var block = text.Substring(openBrace + 1, closeBrace - openBrace - 1);
                searchFrom = closeBrace + 1;
                if (block.IndexOf("Vertices:", StringComparison.Ordinal) < 0) continue;

                var verticesMatch = Regex.Match(block,
                    @"Vertices:\s*\*\d+\s*\{\s*a:\s*([^}]*)\}",
                    RegexOptions.CultureInvariant | RegexOptions.Singleline);
                var indicesMatch = Regex.Match(block,
                    @"PolygonVertexIndex:\s*\*\d+\s*\{\s*a:\s*([^}]*)\}",
                    RegexOptions.CultureInvariant | RegexOptions.Singleline);
                if (!verticesMatch.Success || !indicesMatch.Success) continue;
                if (!AppendAsciiGeometry(builder, verticesMatch.Groups[1].Value, indicesMatch.Groups[1].Value)) continue;
                foundGeometry = true;
            }

            if (!foundGeometry)
            {
                var verticesMatch = Regex.Match(text,
                    @"Vertices:\s*\*\d+\s*\{\s*a:\s*([^}]+)\}",
                    RegexOptions.CultureInvariant | RegexOptions.Singleline);
                var indicesMatch = Regex.Match(text,
                    @"PolygonVertexIndex:\s*\*\d+\s*\{\s*a:\s*([^}]+)\}",
                    RegexOptions.CultureInvariant | RegexOptions.Singleline);
                if (verticesMatch.Success && indicesMatch.Success &&
                    AppendAsciiGeometry(builder, verticesMatch.Groups[1].Value, indicesMatch.Groups[1].Value))
                    foundGeometry = true;
            }

            if (!foundGeometry)
            {
                error = "label.package_preview.fbx_no_mesh".S();
                return false;
            }

            mesh = builder.Build();
            if (mesh != null) return true;
            error = "label.package_preview.fbx_no_faces".S();
            return false;
        }

        private static bool AppendAsciiGeometry(PackageModelBuilder builder, string verticesText, string indicesText)
        {
            var remainingVertices = PackageModelBuilder.MaxVertices - builder.VertexCount;
            var remainingTriangles = PackageModelBuilder.MaxTriangles - builder.TriangleCount;
            if (remainingVertices < 3 || remainingTriangles <= 0)
            {
                builder.Truncated = true;
                return false;
            }

            var vertexValues = ParseFloatList(verticesText, remainingVertices * 3, out var verticesCapped);
            var indexValues = ParseIntList(indicesText,
                Math.Min(MaxPolygonIndices, Math.Max(64, remainingTriangles * 6)), out var indicesCapped);
            var vertexCount = Math.Min(vertexValues.Count / 3, remainingVertices);
            if (vertexCount < 3 || indexValues.Count < 3) return false;

            var vertices = new Vector3[vertexCount];
            for (var i = 0; i < vertexCount; i++)
                vertices[i] = new Vector3(vertexValues[i * 3], vertexValues[i * 3 + 1], vertexValues[i * 3 + 2]);
            if (verticesCapped || indicesCapped) builder.Truncated = true;
            builder.AppendGeometry(vertices, vertexCount, indexValues.ToArray(), indexValues.Count);
            return true;
        }

        private static int FindMatchingBrace(string text, int openBrace)
        {
            var depth = 0;
            var inString = false;
            for (var i = openBrace; i < text.Length; i++)
            {
                var c = text[i];
                if (c == '"')
                {
                    inString = !inString;
                    continue;
                }
                if (inString) continue;
                if (c == '{') depth++;
                else if (c == '}')
                {
                    depth--;
                    if (depth == 0) return i;
                }
            }
            return -1;
        }

        private static List<float> ParseFloatList(string text, int maxValues, out bool capped)
        {
            var result = new List<float>();
            capped = false;
            var parts = text.Split(',');
            foreach (var raw in parts)
            {
                if (result.Count >= maxValues)
                {
                    capped = true;
                    break;
                }
                if (TryFloat(raw.Trim(), out var value)) result.Add(value);
            }
            return result;
        }

        private static List<int> ParseIntList(string text, int maxValues, out bool capped)
        {
            var result = new List<int>();
            capped = false;
            var parts = text.Split(',');
            foreach (var raw in parts)
            {
                if (result.Count >= maxValues)
                {
                    capped = true;
                    break;
                }
                if (int.TryParse(raw.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var value))
                    result.Add(value);
            }
            return result;
        }

        // ---------- binary FBX ----------

        private static bool TryParseBinaryFbx(byte[] data, out PackageModelMesh? mesh,
            out string error)
        {
            mesh = null;
            error = string.Empty;
            if (data.Length < 27)
            {
                error = "label.package_preview.fbx_truncated".S();
                return false;
            }

            var version = BitConverter.ToUInt32(data, 23);
            var wide = version >= 7500;
            var builder = new PackageModelBuilder { Format = "FBX" };
            var foundObjects = false;
            var nodesVisited = 0;
            var position = 27;
            while (position < data.Length && nodesVisited++ < MaxFbxNodes)
            {
                if (!TryReadFbxNode(data, position, wide, data.Length, out var header)) break;
                if (header.IsNull) break;
                if (header.Name == "Objects")
                {
                    foundObjects = true;
                    ParseFbxObjects(data, header, wide, builder, ref nodesVisited);
                    break;
                }
                if (header.EndOffset <= position) break;
                position = header.EndOffset;
            }

            if (!foundObjects)
            {
                error = "label.package_preview.fbx_no_mesh".S();
                return false;
            }

            mesh = builder.Build();
            if (mesh != null) return true;
            error = "label.package_preview.fbx_no_mesh".S();
            return false;
        }

        private static void ParseFbxObjects(byte[] data, FbxNodeHeader objects, bool wide,
            PackageModelBuilder builder, ref int nodesVisited)
        {
            var position = objects.ChildrenStart;
            while (position < objects.EndOffset && nodesVisited++ < MaxFbxNodes)
            {
                if (!TryReadFbxNode(data, position, wide, objects.EndOffset, out var child)) break;
                if (child.IsNull || child.EndOffset <= position) break;
                if (child.Name == "Geometry")
                {
                    ParseFbxGeometry(data, child, wide, builder);
                    if (builder.IsFull) break;
                }
                position = child.EndOffset;
            }
        }

        private static void ParseFbxGeometry(byte[] data, FbxNodeHeader geometry, bool wide,
            PackageModelBuilder builder)
        {
            var remainingVertices = PackageModelBuilder.MaxVertices - builder.VertexCount;
            var remainingTriangles = PackageModelBuilder.MaxTriangles - builder.TriangleCount;
            if (remainingVertices < 3 || remainingTriangles <= 0)
            {
                builder.Truncated = true;
                return;
            }

            Vector3[]? vertices = null;
            var vertexCount = 0;
            int[]? indices = null;
            var indexCount = 0;
            var maxVertexValues = remainingVertices * 3;
            var maxIndexValues = Math.Min(MaxPolygonIndices, Math.Max(64, remainingTriangles * 6));
            var position = geometry.ChildrenStart;
            var childrenVisited = 0;
            while (position < geometry.EndOffset && childrenVisited++ < MaxFbxGeometryChildren)
            {
                if (!TryReadFbxNode(data, position, wide, geometry.EndOffset, out var child)) break;
                if (child.IsNull || child.EndOffset <= position) break;
                if (child.Name == "Vertices" && vertices == null)
                {
                    if (TryDecodeFbxVertices(data, child, maxVertexValues, out vertices, out vertexCount,
                            out var capped))
                        if (capped) builder.Truncated = true;
                }
                else if (child.Name == "PolygonVertexIndex" && indices == null)
                {
                    if (TryDecodeFbxIndices(data, child, maxIndexValues, out indices, out indexCount,
                            out var capped))
                        if (capped) builder.Truncated = true;
                }
                position = child.EndOffset;
                if (vertices != null && indices != null) break;
            }

            if (vertices == null || indices == null || vertexCount < 3 || indexCount < 3) return;
            builder.AppendGeometry(vertices, vertexCount, indices, indexCount);
        }

        private static bool TryReadFbxNode(byte[] data, int offset, bool wide, int limit,
            out FbxNodeHeader header)
        {
            header = default;
            if (offset < 0 || offset >= limit || offset >= data.Length) return false;
            long endOffset;
            long propertiesLength;
            int position;
            if (wide)
            {
                if (offset + 24 > data.Length) return false;
                var end = BitConverter.ToUInt64(data, offset);
                var props = BitConverter.ToUInt64(data, offset + 16);
                if (end > int.MaxValue || props > int.MaxValue) return false;
                endOffset = (long)end;
                propertiesLength = (long)props;
                position = offset + 24;
            }
            else
            {
                if (offset + 12 > data.Length) return false;
                endOffset = BitConverter.ToUInt32(data, offset);
                propertiesLength = BitConverter.ToUInt32(data, offset + 8);
                position = offset + 12;
            }

            if (endOffset == 0)
            {
                header = new FbxNodeHeader { IsNull = true };
                return true;
            }
            if (endOffset <= offset || endOffset > limit || endOffset > data.Length) return false;
            if (position >= data.Length) return false;
            var nameLength = data[position++];
            if (nameLength <= 0 || nameLength > 128 || position + nameLength > endOffset) return false;
            var name = Encoding.ASCII.GetString(data, position, nameLength);
            var propertiesStart = position + nameLength;
            var childrenStart = propertiesStart + propertiesLength;
            if (childrenStart < propertiesStart || childrenStart > endOffset) return false;
            header = new FbxNodeHeader
            {
                Name = name,
                EndOffset = (int)endOffset,
                PropsStart = propertiesStart,
                ChildrenStart = (int)childrenStart
            };
            return true;
        }

        private static bool TryDecodeFbxVertices(byte[] data, FbxNodeHeader node, int maxValues,
            out Vector3[]? vertices, out int vertexCount, out bool capped)
        {
            vertices = null;
            vertexCount = 0;
            if (!TryReadFbxArrayRaw(data, node, maxValues, out var type, out var raw, out var valueCount,
                    out capped)) return false;
            if (type != 'd' && type != 'f') return false;
            var elementSize = type == 'd' ? 8 : 4;
            var usableValues = Math.Min(valueCount, raw.Length / elementSize);
            var count = usableValues / 3;
            if (count <= 0) return false;
            var result = new Vector3[count];
            var offset = 0;
            for (var i = 0; i < count; i++)
            {
                float x, y, z;
                if (type == 'd')
                {
                    x = (float)BitConverter.ToDouble(raw, offset);
                    y = (float)BitConverter.ToDouble(raw, offset + 8);
                    z = (float)BitConverter.ToDouble(raw, offset + 16);
                }
                else
                {
                    x = BitConverter.ToSingle(raw, offset);
                    y = BitConverter.ToSingle(raw, offset + 4);
                    z = BitConverter.ToSingle(raw, offset + 8);
                }
                offset += elementSize * 3;
                result[i] = new Vector3(SafeFloat(x), SafeFloat(y), SafeFloat(z));
            }
            vertices = result;
            vertexCount = count;
            return true;
        }

        private static bool TryDecodeFbxIndices(byte[] data, FbxNodeHeader node, int maxValues,
            out int[]? indices, out int indexCount, out bool capped)
        {
            indices = null;
            indexCount = 0;
            if (!TryReadFbxArrayRaw(data, node, maxValues, out var type, out var raw, out var valueCount,
                    out capped)) return false;
            if (type != 'i' && type != 'l') return false;
            var elementSize = type == 'i' ? 4 : 8;
            var count = Math.Min(valueCount, raw.Length / elementSize);
            if (count < 3) return false;
            var result = new int[count];
            var offset = 0;
            for (var i = 0; i < count; i++)
            {
                long value = type == 'i'
                    ? BitConverter.ToInt32(raw, offset)
                    : BitConverter.ToInt64(raw, offset);
                offset += elementSize;
                result[i] = value < int.MinValue || value > int.MaxValue ? int.MaxValue : (int)value;
            }
            indices = result;
            indexCount = count;
            return true;
        }

        private static bool TryReadFbxArrayRaw(byte[] data, FbxNodeHeader node, int maxValues,
            out char type, out byte[] raw, out int valueCount, out bool capped)
        {
            type = '\0';
            raw = Array.Empty<byte>();
            valueCount = 0;
            capped = false;
            var offset = node.PropsStart;
            if (offset < 0 || offset + 13 > node.EndOffset || offset + 13 > data.Length) return false;
            type = (char)data[offset++];
            var elementSize = type switch
            {
                'f' or 'i' => 4,
                'd' or 'l' => 8,
                _ => 0
            };
            if (elementSize == 0) return false;
            var length = BitConverter.ToUInt32(data, offset);
            offset += 4;
            var encoding = BitConverter.ToUInt32(data, offset);
            offset += 4;
            var compressedLength = BitConverter.ToUInt32(data, offset);
            offset += 4;
            if (length == 0) return false;
            var needed = (int)Math.Min((long)length, (long)maxValues);
            if (needed <= 0) return false;
            capped = length > (uint)needed;
            var neededBytesLong = (long)needed * elementSize;
            if (neededBytesLong > int.MaxValue) return false;
            var neededBytes = (int)neededBytesLong;

            if (encoding == 0)
            {
                var totalBytes = (long)length * elementSize;
                if (totalBytes > node.EndOffset - offset) return false;
                raw = new byte[neededBytes];
                Buffer.BlockCopy(data, offset, raw, 0, neededBytes);
                valueCount = needed;
                return true;
            }

            if (encoding == 1)
            {
                if (compressedLength == 0 || compressedLength > MaxFbxCompressedBytes) return false;
                if (compressedLength > (uint)(node.EndOffset - offset)) return false;
                var headerBytes = 0;
                if (compressedLength >= 2)
                {
                    var cmf = data[offset];
                    var flg = data[offset + 1];
                    if ((cmf & 0x0F) == 8 && ((cmf << 8) | flg) % 31 == 0) headerBytes = 2;
                }
                var payloadLength = (int)compressedLength - headerBytes;
                if (payloadLength <= 0) return false;
                using var source = new MemoryStream(data, offset + headerBytes, payloadLength, false);
                using var deflate = new DeflateStream(source, CompressionMode.Decompress);
                var buffer = new byte[neededBytes];
                var total = 0;
                while (total < buffer.Length)
                {
                    var read = deflate.Read(buffer, total, buffer.Length - total);
                    if (read <= 0) break;
                    total += read;
                }
                if (total < elementSize) return false;
                valueCount = total / elementSize;
                if (total == neededBytes)
                {
                    raw = buffer;
                }
                else
                {
                    raw = new byte[valueCount * elementSize];
                    Buffer.BlockCopy(buffer, 0, raw, 0, raw.Length);
                }
                return true;
            }

            return false;
        }

        // ---------- helpers ----------

        private static bool TryFloat(string text, out float value) =>
            float.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out value) &&
            !float.IsNaN(value) && !float.IsInfinity(value);

        private static float SafeFloat(float value) =>
            float.IsNaN(value) || float.IsInfinity(value) ? 0f : value;

        private static string[] SplitWhitespace(string line) =>
            line.Split(new[] { ' ', '\t' }, StringSplitOptions.RemoveEmptyEntries);
    }
}
#endif
