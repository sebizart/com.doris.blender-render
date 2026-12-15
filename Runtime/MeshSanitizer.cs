using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

namespace Doris.BlenderRender
{
    public sealed class SanitizedMesh
    {
        public Mesh Mesh;
        public int[] SourceSubMeshes;
        public long Triangles;
    }

    public static class MeshSanitizer
    {
        public static SanitizedMesh Build(Mesh src, VertexColorMode colorMode, out string warning)
        {
            warning = null;
            if (src == null || src.vertexCount <= 0 || src.subMeshCount <= 0 || !src.HasVertexAttribute(VertexAttribute.Position))
                return null;

            byte[][] streams;
            byte[] indexBytes;
            try
            {
                if (!ReadRaw(src, out streams, out indexBytes))
                {
                    warning = $"{src.name} : données du maillage illisibles, ignoré.";
                    return null;
                }
            }
            catch (Exception e)
            {
                warning = $"{src.name} : lecture impossible ({e.Message}), ignoré.";
                return null;
            }

            int vertexCount = src.vertexCount;
            var positions = ReadVector3(src, streams, VertexAttribute.Position, vertexCount);
            if (positions == null)
            {
                warning = $"{src.name} : positions illisibles, ignoré.";
                return null;
            }
            for (int i = 0; i < positions.Length; i++)
            {
                var p = positions[i];
                if (!IsFinite(p.x) || !IsFinite(p.y) || !IsFinite(p.z))
                    positions[i] = Vector3.zero;
            }
            var normals = ReadVector3(src, streams, VertexAttribute.Normal, vertexCount);
            var tangents = ReadVector4(src, streams, VertexAttribute.Tangent, vertexCount, 1f);
            var colors = colorMode == VertexColorMode.None ? null : ReadVector4(src, streams, VertexAttribute.Color, vertexCount, 1f);
            var uv0 = ReadVector2(src, streams, VertexAttribute.TexCoord0, vertexCount);
            var uv1 = ReadVector2(src, streams, VertexAttribute.TexCoord1, vertexCount);

            bool wide = src.indexFormat == IndexFormat.UInt32;
            int indexSize = wide ? 4 : 2;
            int totalIndices = indexBytes.Length / indexSize;

            var subMeshes = new List<int[]>();
            var sources = new List<int>();
            long triangles = 0;
            int dropped = 0;
            var tri = new List<int>();
            for (int s = 0; s < src.subMeshCount; s++)
            {
                var desc = src.GetSubMesh(s);
                tri.Clear();
                int start = desc.indexStart;
                int count = desc.indexCount;
                if (start < 0 || start + count > totalIndices)
                    count = Mathf.Max(0, totalIndices - start);
                int Index(int k)
                {
                    int pos = (start + k) * indexSize;
                    long raw = wide ? BitConverter.ToUInt32(indexBytes, pos) : BitConverter.ToUInt16(indexBytes, pos);
                    return (int)(raw + desc.baseVertex);
                }
                void Add(int a, int b, int c)
                {
                    if (a < 0 || b < 0 || c < 0 || a >= vertexCount || b >= vertexCount || c >= vertexCount)
                        return;
                    if (a == b || b == c || a == c)
                        return;
                    tri.Add(a);
                    tri.Add(b);
                    tri.Add(c);
                }
                switch (desc.topology)
                {
                    case MeshTopology.Triangles:
                        for (int k = 0; k + 2 < count; k += 3)
                            Add(Index(k), Index(k + 1), Index(k + 2));
                        break;
                    case MeshTopology.Quads:
                        for (int k = 0; k + 3 < count; k += 4)
                        {
                            int a = Index(k), b = Index(k + 1), c = Index(k + 2), d = Index(k + 3);
                            Add(a, b, c);
                            Add(a, c, d);
                        }
                        break;
                    default:
                        dropped++;
                        break;
                }
                if (tri.Count == 0)
                    continue;
                subMeshes.Add(tri.ToArray());
                sources.Add(s);
                triangles += tri.Count / 3;
            }
            if (subMeshes.Count == 0)
            {
                warning = dropped > 0 ? $"{src.name} : lignes ou points uniquement, ignoré." : null;
                return null;
            }

            var mesh = new Mesh { name = src.name, hideFlags = HideFlags.HideAndDontSave };
            mesh.indexFormat = vertexCount > 65535 ? IndexFormat.UInt32 : IndexFormat.UInt16;
            mesh.SetVertices(positions);
            if (normals != null)
                mesh.SetNormals(normals);
            if (tangents != null)
                mesh.SetTangents(tangents);
            if (colors != null)
            {
                var c = new Color[vertexCount];
                bool linearize = colorMode == VertexColorMode.Linearize;
                for (int i = 0; i < vertexCount; i++)
                {
                    var v = colors[i];
                    c[i] = linearize
                        ? new Color(Mathf.GammaToLinearSpace(v.x), Mathf.GammaToLinearSpace(v.y), Mathf.GammaToLinearSpace(v.z), v.w)
                        : new Color(v.x, v.y, v.z, v.w);
                }
                mesh.SetColors(c);
            }
            if (uv0 != null)
                mesh.SetUVs(0, uv0);
            if (uv1 != null)
                mesh.SetUVs(1, uv1);
            mesh.subMeshCount = subMeshes.Count;
            for (int i = 0; i < subMeshes.Count; i++)
                mesh.SetTriangles(subMeshes[i], i, false);
            if (normals == null)
                mesh.RecalculateNormals();
            mesh.RecalculateBounds();

            if (dropped > 0)
                warning = $"{src.name} : {dropped} partie(s) en lignes ou points ignorée(s).";
            return new SanitizedMesh { Mesh = mesh, SourceSubMeshes = sources.ToArray(), Triangles = triangles };
        }

        static bool IsFinite(float v) => !float.IsNaN(v) && !float.IsInfinity(v);

        static bool ReadRaw(Mesh src, out byte[][] streams, out byte[] indices)
        {
            int count = src.vertexBufferCount;
            streams = new byte[count][];
            indices = null;
            if (src.isReadable)
            {
                using (var data = Mesh.AcquireReadOnlyMeshData(src))
                {
                    var md = data[0];
                    for (int s = 0; s < count; s++)
                        streams[s] = md.GetVertexData<byte>(s).ToArray();
                    indices = md.GetIndexData<byte>().ToArray();
                }
                return true;
            }
            if (!SystemInfo.supportsAsyncGPUReadback)
                return false;
            for (int s = 0; s < count; s++)
            {
                using (var buffer = src.GetVertexBuffer(s))
                {
                    if (buffer == null)
                        return false;
                    streams[s] = ReadBack(buffer);
                    if (streams[s] == null)
                        return false;
                }
            }
            using (var buffer = src.GetIndexBuffer())
            {
                if (buffer == null)
                    return false;
                indices = ReadBack(buffer);
            }
            return indices != null;
        }

        static byte[] ReadBack(GraphicsBuffer buffer)
        {
            var request = AsyncGPUReadback.Request(buffer);
            request.WaitForCompletion();
            if (request.hasError)
                return null;
            return request.GetData<byte>().ToArray();
        }

        static bool Locate(Mesh src, byte[][] streams, VertexAttribute attr, out byte[] data, out int stride, out int offset, out VertexAttributeFormat format, out int dimension)
        {
            data = null;
            stride = offset = dimension = 0;
            format = VertexAttributeFormat.Float32;
            if (!src.HasVertexAttribute(attr))
                return false;
            int stream = src.GetVertexAttributeStream(attr);
            if (stream < 0 || stream >= streams.Length || streams[stream] == null)
                return false;
            data = streams[stream];
            stride = src.GetVertexBufferStride(stream);
            offset = src.GetVertexAttributeOffset(attr);
            format = src.GetVertexAttributeFormat(attr);
            dimension = src.GetVertexAttributeDimension(attr);
            return stride > 0 && data.Length >= stride * src.vertexCount;
        }

        static float[] ReadComponents(Mesh src, byte[][] streams, VertexAttribute attr, int vertexCount, int wanted, float fill)
        {
            if (!Locate(src, streams, attr, out var data, out var stride, out var offset, out var format, out var dimension))
                return null;
            int size = FormatSize(format);
            var result = new float[vertexCount * wanted];
            for (int v = 0; v < vertexCount; v++)
            {
                int basePos = v * stride + offset;
                for (int c = 0; c < wanted; c++)
                {
                    float value = c < dimension ? Decode(data, basePos + c * size, format) : (c == 3 ? fill : 0f);
                    result[v * wanted + c] = IsFinite(value) ? value : 0f;
                }
            }
            return result;
        }

        static Vector2[] ReadVector2(Mesh src, byte[][] streams, VertexAttribute attr, int n)
        {
            var f = ReadComponents(src, streams, attr, n, 2, 0f);
            if (f == null)
                return null;
            var r = new Vector2[n];
            for (int i = 0; i < n; i++)
                r[i] = new Vector2(f[i * 2], f[i * 2 + 1]);
            return r;
        }

        static Vector3[] ReadVector3(Mesh src, byte[][] streams, VertexAttribute attr, int n)
        {
            var f = ReadComponents(src, streams, attr, n, 3, 0f);
            if (f == null)
                return null;
            var r = new Vector3[n];
            for (int i = 0; i < n; i++)
                r[i] = new Vector3(f[i * 3], f[i * 3 + 1], f[i * 3 + 2]);
            return r;
        }

        static Vector4[] ReadVector4(Mesh src, byte[][] streams, VertexAttribute attr, int n, float fillW)
        {
            var f = ReadComponents(src, streams, attr, n, 4, fillW);
            if (f == null)
                return null;
            var r = new Vector4[n];
            for (int i = 0; i < n; i++)
                r[i] = new Vector4(f[i * 4], f[i * 4 + 1], f[i * 4 + 2], f[i * 4 + 3]);
            return r;
        }

        static int FormatSize(VertexAttributeFormat f)
        {
            switch (f)
            {
                case VertexAttributeFormat.Float32:
                case VertexAttributeFormat.UInt32:
                case VertexAttributeFormat.SInt32:
                    return 4;
                case VertexAttributeFormat.Float16:
                case VertexAttributeFormat.UNorm16:
                case VertexAttributeFormat.SNorm16:
                case VertexAttributeFormat.UInt16:
                case VertexAttributeFormat.SInt16:
                    return 2;
                default:
                    return 1;
            }
        }

        static float Decode(byte[] b, int pos, VertexAttributeFormat f)
        {
            if (pos < 0 || pos + FormatSize(f) > b.Length)
                return 0f;
            switch (f)
            {
                case VertexAttributeFormat.Float32: return BitConverter.ToSingle(b, pos);
                case VertexAttributeFormat.Float16: return Mathf.HalfToFloat(BitConverter.ToUInt16(b, pos));
                case VertexAttributeFormat.UNorm8: return b[pos] / 255f;
                case VertexAttributeFormat.SNorm8: return Mathf.Max((sbyte)b[pos] / 127f, -1f);
                case VertexAttributeFormat.UNorm16: return BitConverter.ToUInt16(b, pos) / 65535f;
                case VertexAttributeFormat.SNorm16: return Mathf.Max(BitConverter.ToInt16(b, pos) / 32767f, -1f);
                case VertexAttributeFormat.UInt8: return b[pos];
                case VertexAttributeFormat.SInt8: return (sbyte)b[pos];
                case VertexAttributeFormat.UInt16: return BitConverter.ToUInt16(b, pos);
                case VertexAttributeFormat.SInt16: return BitConverter.ToInt16(b, pos);
                case VertexAttributeFormat.UInt32: return BitConverter.ToUInt32(b, pos);
                case VertexAttributeFormat.SInt32: return BitConverter.ToInt32(b, pos);
                default: return 0f;
            }
        }
    }
}
