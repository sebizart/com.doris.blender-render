using System.Collections.Generic;
using UnityEngine;

namespace Doris.BlenderRender
{
    public interface IRenderGeometryProvider
    {
        void CollectGeometry(Camera camera, RenderGeometryList output);
    }

    public sealed class RenderGeometryList
    {
        internal sealed class Entry
        {
            public Mesh Mesh;
            public int SubMesh;
            public Material Material;
            public string Name;
            public readonly List<Matrix4x4> Matrices = new List<Matrix4x4>();
        }

        internal readonly List<Entry> Entries = new List<Entry>();

        public void Add(Mesh mesh, Material material, Matrix4x4 matrix, int subMesh = 0, string name = null)
        {
            if (mesh == null)
                return;
            var e = new Entry { Mesh = mesh, SubMesh = subMesh, Material = material, Name = name ?? mesh.name };
            e.Matrices.Add(matrix);
            Entries.Add(e);
        }

        public void AddInstances(Mesh mesh, Material material, IReadOnlyList<Matrix4x4> matrices, int subMesh = 0, string name = null, int start = 0, int count = -1)
        {
            if (mesh == null || matrices == null)
                return;
            int end = count < 0 ? matrices.Count : Mathf.Min(matrices.Count, start + count);
            if (end <= start)
                return;
            var e = new Entry { Mesh = mesh, SubMesh = subMesh, Material = material, Name = name ?? mesh.name };
            for (int i = Mathf.Max(0, start); i < end; i++)
                e.Matrices.Add(matrices[i]);
            Entries.Add(e);
        }
    }

    static class InstanceMerger
    {
        const int MaxVerticesPerMesh = 1 << 21;

        public static List<Mesh> Merge(SanitizedMesh source, int subMesh, List<Matrix4x4> matrices, string name)
        {
            var result = new List<Mesh>();
            int target = System.Array.IndexOf(source.SourceSubMeshes, subMesh);
            if (target < 0 || matrices.Count == 0)
                return result;

            var mesh = source.Mesh;
            var srcPos = mesh.vertices;
            var srcNrm = mesh.normals;
            var srcTan = mesh.tangents;
            var srcUv0 = new List<Vector2>();
            var srcUv1 = new List<Vector2>();
            mesh.GetUVs(0, srcUv0);
            mesh.GetUVs(1, srcUv1);
            var srcCol = mesh.colors;
            var tris = mesh.GetTriangles(target);

            var used = new Dictionary<int, int>();
            var order = new List<int>();
            foreach (var t in tris)
            {
                if (used.ContainsKey(t))
                    continue;
                used[t] = order.Count;
                order.Add(t);
            }
            int perInstance = order.Count;
            if (perInstance == 0)
                return result;
            int instancesPerChunk = Mathf.Max(1, MaxVerticesPerMesh / perInstance);

            bool hasNrm = srcNrm != null && srcNrm.Length == srcPos.Length;
            bool hasTan = srcTan != null && srcTan.Length == srcPos.Length;
            bool hasUv0 = srcUv0.Count == srcPos.Length;
            bool hasUv1 = srcUv1.Count == srcPos.Length;
            bool hasCol = srcCol != null && srcCol.Length == srcPos.Length;

            for (int first = 0; first < matrices.Count; first += instancesPerChunk)
            {
                int n = Mathf.Min(instancesPerChunk, matrices.Count - first);
                int vCount = n * perInstance;
                var pos = new Vector3[vCount];
                var nrm = hasNrm ? new Vector3[vCount] : null;
                var tan = hasTan ? new Vector4[vCount] : null;
                var uv0 = hasUv0 ? new Vector2[vCount] : null;
                var uv1 = hasUv1 ? new Vector2[vCount] : null;
                var col = hasCol ? new Color[vCount] : null;
                var idx = new int[n * tris.Length];

                for (int k = 0; k < n; k++)
                {
                    var m = matrices[first + k];
                    var normalMatrix = m.inverse.transpose;
                    bool flip = m.determinant < 0f;
                    int vBase = k * perInstance;
                    for (int j = 0; j < perInstance; j++)
                    {
                        int s = order[j];
                        int d = vBase + j;
                        pos[d] = m.MultiplyPoint3x4(srcPos[s]);
                        if (hasNrm)
                            nrm[d] = normalMatrix.MultiplyVector(srcNrm[s]).normalized;
                        if (hasTan)
                        {
                            var t = srcTan[s];
                            var tv = m.MultiplyVector(new Vector3(t.x, t.y, t.z)).normalized;
                            tan[d] = new Vector4(tv.x, tv.y, tv.z, flip ? -t.w : t.w);
                        }
                        if (hasUv0)
                            uv0[d] = srcUv0[s];
                        if (hasUv1)
                            uv1[d] = srcUv1[s];
                        if (hasCol)
                            col[d] = srcCol[s];
                    }
                    int iBase = k * tris.Length;
                    for (int t = 0; t < tris.Length; t += 3)
                    {
                        int a = vBase + used[tris[t]];
                        int b = vBase + used[tris[t + 1]];
                        int c = vBase + used[tris[t + 2]];
                        idx[iBase + t] = a;
                        idx[iBase + t + 1] = flip ? c : b;
                        idx[iBase + t + 2] = flip ? b : c;
                    }
                }

                var merged = new Mesh { name = matrices.Count > instancesPerChunk ? $"{name}_{first / instancesPerChunk}" : name, hideFlags = HideFlags.HideAndDontSave };
                merged.indexFormat = vCount > 65535 ? UnityEngine.Rendering.IndexFormat.UInt32 : UnityEngine.Rendering.IndexFormat.UInt16;
                merged.vertices = pos;
                if (hasNrm)
                    merged.normals = nrm;
                if (hasTan)
                    merged.tangents = tan;
                if (hasUv0)
                    merged.SetUVs(0, uv0);
                if (hasUv1)
                    merged.SetUVs(1, uv1);
                if (hasCol)
                    merged.colors = col;
                merged.SetTriangles(idx, 0, false);
                if (!hasNrm)
                    merged.RecalculateNormals();
                merged.RecalculateBounds();
                result.Add(merged);
            }
            return result;
        }
    }
}
