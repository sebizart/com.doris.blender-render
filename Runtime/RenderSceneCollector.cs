using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;
using Object = UnityEngine.Object;

namespace Doris.BlenderRender
{
    public sealed class ProxyScene : IDisposable
    {
        public GameObject Root;
        public int ObjectCount;
        public long TriangleCount;
        public readonly List<string> Warnings = new List<string>();
        internal readonly List<Object> Temporaries = new List<Object>();
        internal readonly NiProceduralMaterials Procedural = new NiProceduralMaterials();

        public void Dispose()
        {
            foreach (var o in Temporaries)
                RenderSceneCollector.DestroySafe(o);
            Temporaries.Clear();
            RenderSceneCollector.DestroySafe(Root);
            Root = null;
        }
    }

    public static class RenderSceneCollector
    {
        const HideFlags ProxyFlags = HideFlags.HideAndDontSave;
        const string HullShaderName = "Shader Graphs/NI_Hull";

        static bool IsHullMaterial(Material material) =>
            material != null && material.shader != null && material.shader.name == HullShaderName;

        public static ProxyScene Collect(Camera cam, BlenderRenderSettings settings)
        {
            var scene = new ProxyScene { Root = new GameObject("__BlenderRenderProxies") { hideFlags = ProxyFlags } };
            var planes = settings.FrustumPlanes(cam);
            var excluded = settings.onlyLod0 ? CollectHigherLods() : new HashSet<Renderer>();
            var meshes = new Dictionary<(Mesh, VertexColorMode), SanitizedMesh>();
            var overridden = new Dictionary<string, Material>();
            var translated = new Dictionary<Material, Material>();
            int staticBatched = 0;
            int texts = 0;
#if UNITY_EDITOR
            using var hullBaker = new HullBaseColorBaker();
#else
            bool hullWithoutBake = false;
#endif

            foreach (var r in Object.FindObjectsByType<MeshRenderer>(FindObjectsInactive.Exclude, FindObjectsSortMode.None))
            {
                if (!Accept(r, cam, planes, settings, excluded))
                    continue;
                if (r.isPartOfStaticBatch)
                {
                    staticBatched++;
                    continue;
                }
                if (IsText(r))
                {
                    texts++;
                    continue;
                }
                var mf = r.GetComponent<MeshFilter>();
                if (mf == null || mf.sharedMesh == null)
                    continue;
                if (Array.Exists(r.sharedMaterials, IsHullMaterial))
                {
#if UNITY_EDITOR
                    try
                    {
                        AddHullRenderer(scene, r, mf.sharedMesh, meshes, overridden, translated, hullBaker);
                    }
                    catch
                    {
                        scene.Dispose();
                        throw;
                    }
                    continue;
#else
                    hullWithoutBake = true;
#endif
                }
                var mesh = Prepare(mf.sharedMesh, ColorMode(r), meshes, scene);
                if (mesh == null)
                    continue;
                var t = r.transform;
                AddProxy(scene, r.name, t.position, t.rotation, t.lossyScale, mesh, ResolveMaterials(r, scene, overridden, translated));
            }

            foreach (var r in Object.FindObjectsByType<SkinnedMeshRenderer>(FindObjectsInactive.Exclude, FindObjectsSortMode.None))
            {
                if (!Accept(r, cam, planes, settings, excluded) || r.sharedMesh == null)
                    continue;
                if (IsText(r))
                {
                    texts++;
                    continue;
                }
                var baked = new Mesh { name = r.sharedMesh.name + "_baked", hideFlags = ProxyFlags };
                try
                {
                    r.BakeMesh(baked, true);
                }
                catch (Exception e)
                {
                    scene.Warnings.Add($"{r.name} : maillage animé ignoré ({e.Message})");
                    DestroySafe(baked);
                    continue;
                }
                var clean = MeshSanitizer.Build(baked, ColorMode(r), out var bakedWarning);
                DestroySafe(baked);
                if (bakedWarning != null)
                    scene.Warnings.Add(bakedWarning);
                if (clean == null)
                    continue;
                scene.Temporaries.Add(clean.Mesh);
                var t = r.transform;
                AddProxy(scene, r.name, t.position, t.rotation, Vector3.one, clean, ResolveMaterials(r, scene, overridden, translated));
            }

            foreach (var r in Object.FindObjectsByType<LineRenderer>(FindObjectsInactive.Exclude, FindObjectsSortMode.None))
                if (Accept(r, cam, planes, settings, excluded))
                    AddBaked(scene, r, mesh => r.BakeMesh(mesh, cam, false), r.useWorldSpace ? null : r.transform, overridden, translated);

            foreach (var r in Object.FindObjectsByType<TrailRenderer>(FindObjectsInactive.Exclude, FindObjectsSortMode.None))
                if (Accept(r, cam, planes, settings, excluded))
                    AddBaked(scene, r, mesh => r.BakeMesh(mesh, cam, false), null, overridden, translated);

            CollectProviders(scene, cam, planes, settings, meshes, translated);

            foreach (var terrain in Terrain.activeTerrains)
            {
                if (terrain == null || !terrain.isActiveAndEnabled || terrain.terrainData == null)
                    continue;
                if ((cam.cullingMask & (1 << terrain.gameObject.layer)) == 0)
                    continue;
                var data = terrain.terrainData;
                var bounds = new Bounds(terrain.transform.position + data.bounds.center, data.bounds.size);
                if (settings.frustumCulling && !GeometryUtility.TestPlanesAABB(planes, bounds))
                    continue;
                var mesh = BuildTerrainMesh(data, Mathf.Max(17, settings.terrainMaxResolution));
                mesh.hideFlags = ProxyFlags;
                scene.Temporaries.Add(mesh);
                var mat = BuildTerrainMaterial(terrain);
                if (mat != null && mat != terrain.materialTemplate)
                    scene.Temporaries.Add(mat);
                var terrainMesh = new SanitizedMesh { Mesh = mesh, SourceSubMeshes = new[] { 0 }, Triangles = mesh.GetIndexCount(0) / 3 };
                AddProxy(scene, terrain.name, terrain.transform.position, Quaternion.identity, Vector3.one, terrainMesh, new[] { mat });
            }

#if !UNITY_EDITOR
            if (hullWithoutBake)
                scene.Warnings.Add("NI_Hull : le bake de couleur nécessite l’éditeur Unity.");
#endif
            if (texts > 0)
                scene.Warnings.Add($"{texts} texte(s) TextMeshPro ignoré(s).");
            if (staticBatched > 0)
                scene.Warnings.Add($"{staticBatched} objet(s) en static batching ignoré(s) : désactivez le static batching pour les inclure.");
            return scene;
        }

#if UNITY_EDITOR
        static void AddHullRenderer(ProxyScene scene, MeshRenderer renderer, Mesh source,
            Dictionary<(Mesh, VertexColorMode), SanitizedMesh> meshes, Dictionary<string, Material> overridden,
            Dictionary<Material, Material> translated, HullBaseColorBaker baker)
        {
            var raw = Prepare(source, VertexColorMode.Raw, meshes, scene);
            if (raw == null)
                return;

            var materials = ResolveBlocks(renderer, scene, overridden);
            var hull = new List<int>();
            var other = new List<int>();
            for (int i = 0; i < raw.SourceSubMeshes.Length; i++)
            {
                var material = MaterialAt(materials, raw.SourceSubMeshes[i]);
                (IsHullMaterial(material) ? hull : other).Add(i);
            }

            var transform = renderer.transform;
            if (other.Count > 0)
            {
                var regular = Prepare(source, ColorMode(renderer), meshes, scene);
                if (regular != null)
                {
                    if (hull.Count > 0)
                        regular = CopySubMeshes(scene, regular, other);
                    var regularMaterials = new Material[materials.Length];
                    for (int i = 0; i < materials.Length; i++)
                        regularMaterials[i] = MaterialTranslator.Translate(materials[i], scene.Temporaries, translated);
                    AddProxy(scene, renderer.name, transform.position, transform.rotation, transform.lossyScale, regular, regularMaterials);
                }
            }

            if (hull.Count == 0)
                return;

            var baked = CopySubMeshes(scene, raw, hull);
            var bakedMaterials = new Material[hull.Count];
            for (int i = 0; i < hull.Count; i++)
            {
                bakedMaterials[i] = MaterialAt(materials, baked.SourceSubMeshes[i]);
                baked.SourceSubMeshes[i] = i;
            }
            baker.Bake(baked.Mesh, transform.localToWorldMatrix, bakedMaterials, scene.Temporaries);
            var name = other.Count == 0 ? renderer.name : renderer.name + "_Hull";
            AddProxy(scene, name, transform.position, transform.rotation, transform.lossyScale, baked, bakedMaterials);
        }

        static SanitizedMesh CopySubMeshes(ProxyScene scene, SanitizedMesh source, List<int> selection)
        {
            var mesh = Object.Instantiate(source.Mesh);
            mesh.name = source.Mesh.name;
            scene.Temporaries.Add(mesh);
            mesh.subMeshCount = selection.Count;
            var mapping = new int[selection.Count];
            long triangles = 0;
            for (int i = 0; i < selection.Count; i++)
            {
                int subMesh = selection[i];
                var indices = source.Mesh.GetIndices(subMesh);
                mesh.SetTriangles(indices, i, false);
                mapping[i] = source.SourceSubMeshes[subMesh];
                triangles += indices.Length / 3;
            }
            return new SanitizedMesh { Mesh = mesh, SourceSubMeshes = mapping, Triangles = triangles };
        }
#endif

        static void CollectProviders(ProxyScene scene, Camera cam, Plane[] planes, BlenderRenderSettings settings, Dictionary<(Mesh, VertexColorMode), SanitizedMesh> meshes, Dictionary<Material, Material> translated)
        {
            var list = new RenderGeometryList();
            foreach (var b in Object.FindObjectsByType<MonoBehaviour>(FindObjectsInactive.Exclude, FindObjectsSortMode.None))
            {
                if (!(b is IRenderGeometryProvider provider) || !b.isActiveAndEnabled)
                    continue;
                if ((cam.cullingMask & (1 << b.gameObject.layer)) == 0)
                    continue;
                try
                {
                    provider.CollectGeometry(cam, list);
                }
                catch (Exception e)
                {
                    scene.Warnings.Add($"{b.name} : géométrie non fournie ({e.Message})");
                }
            }
            foreach (var entry in list.Entries)
            {
                var clean = Prepare(entry.Mesh, ShaderTraits.VertexColors(entry.Material), meshes, scene);
                if (clean == null)
                    continue;
                var matrices = entry.Matrices;
                if (settings.frustumCulling)
                {
                    var local = clean.Mesh.bounds;
                    matrices = matrices.FindAll(m => GeometryUtility.TestPlanesAABB(planes, TransformBounds(local, m)));
                }
                if (matrices.Count == 0)
                    continue;
                var material = MaterialTranslator.Translate(entry.Material, scene.Temporaries, translated);
                foreach (var merged in InstanceMerger.Merge(clean, entry.SubMesh, matrices, entry.Name))
                {
                    scene.Temporaries.Add(merged);
                    var sm = new SanitizedMesh { Mesh = merged, SourceSubMeshes = new[] { 0 }, Triangles = merged.GetIndexCount(0) / 3 };
                    AddProxy(scene, merged.name, Vector3.zero, Quaternion.identity, Vector3.one, sm, new[] { material });
                }
            }
        }

        static Bounds TransformBounds(Bounds b, Matrix4x4 m)
        {
            var center = m.MultiplyPoint3x4(b.center);
            var e = b.extents;
            var x = m.MultiplyVector(new Vector3(e.x, 0f, 0f));
            var y = m.MultiplyVector(new Vector3(0f, e.y, 0f));
            var z = m.MultiplyVector(new Vector3(0f, 0f, e.z));
            var size = new Vector3(
                Mathf.Abs(x.x) + Mathf.Abs(y.x) + Mathf.Abs(z.x),
                Mathf.Abs(x.y) + Mathf.Abs(y.y) + Mathf.Abs(z.y),
                Mathf.Abs(x.z) + Mathf.Abs(y.z) + Mathf.Abs(z.z));
            return new Bounds(center, size * 2f);
        }

        static void AddBaked(ProxyScene scene, Renderer r, Action<Mesh> bake, Transform local, Dictionary<string, Material> overridden, Dictionary<Material, Material> translated)
        {
            var baked = new Mesh { name = r.name + "_baked", hideFlags = ProxyFlags };
            try
            {
                bake(baked);
            }
            catch (Exception e)
            {
                scene.Warnings.Add($"{r.name} : ligne ignorée ({e.Message})");
                DestroySafe(baked);
                return;
            }
            if (baked.vertexCount == 0)
            {
                DestroySafe(baked);
                return;
            }
            var clean = MeshSanitizer.Build(baked, ColorMode(r), out var warning);
            DestroySafe(baked);
            if (warning != null)
                scene.Warnings.Add(warning);
            if (clean == null)
                return;
            scene.Temporaries.Add(clean.Mesh);
            if (local != null)
                AddProxy(scene, r.name, local.position, local.rotation, local.lossyScale, clean, ResolveMaterials(r, scene, overridden, translated));
            else
                AddProxy(scene, r.name, Vector3.zero, Quaternion.identity, Vector3.one, clean, ResolveMaterials(r, scene, overridden, translated));
        }

        static bool IsText(Renderer r)
        {
            var mats = r.sharedMaterials;
            if (mats.Length == 0)
                return false;
            foreach (var m in mats)
                if (!ShaderTraits.IsText(m))
                    return false;
            return true;
        }

        static VertexColorMode ColorMode(Renderer r)
        {
            var mode = VertexColorMode.None;
            foreach (var m in r.sharedMaterials)
            {
                var v = NiProceduralMaterials.IsProcedural(m) ? VertexColorMode.Linearize : ShaderTraits.VertexColors(m);
                if (v > mode)
                    mode = v;
            }
            return mode;
        }

        static bool Accept(Renderer r, Camera cam, Plane[] planes, BlenderRenderSettings s, HashSet<Renderer> excluded)
        {
            if (!r.enabled || r.forceRenderingOff || !r.gameObject.activeInHierarchy)
                return false;
            if ((r.gameObject.hideFlags & HideFlags.HideInHierarchy) != 0)
                return false;
            if ((cam.cullingMask & (1 << r.gameObject.layer)) == 0)
                return false;
            if (excluded.Contains(r) || SeaStateProviders.IsSeaRenderer(r))
                return false;
            if (s.frustumCulling && !GeometryUtility.TestPlanesAABB(planes, r.bounds))
                return false;
            return true;
        }

        static HashSet<Renderer> CollectHigherLods()
        {
            var result = new HashSet<Renderer>();
            foreach (var group in Object.FindObjectsByType<LODGroup>(FindObjectsInactive.Exclude, FindObjectsSortMode.None))
            {
                var lods = group.GetLODs();
                if (lods.Length < 2)
                    continue;
                var lod0 = new HashSet<Renderer>(lods[0].renderers);
                for (int i = 1; i < lods.Length; i++)
                    foreach (var r in lods[i].renderers)
                        if (r != null && !lod0.Contains(r))
                            result.Add(r);
            }
            return result;
        }

        static void AddProxy(ProxyScene scene, string name, Vector3 position, Quaternion rotation, Vector3 scale, SanitizedMesh mesh, Material[] materials)
        {
            if (!IsUsable(scale))
                return;
            var go = new GameObject(name) { hideFlags = ProxyFlags };
            go.transform.SetParent(scene.Root.transform, false);
            go.transform.SetPositionAndRotation(position, rotation);
            go.transform.localScale = scale;
            go.AddComponent<MeshFilter>().sharedMesh = mesh.Mesh;
            var mr = go.AddComponent<MeshRenderer>();
            var mats = new Material[mesh.SourceSubMeshes.Length];
            for (int i = 0; i < mats.Length; i++)
                mats[i] = MaterialAt(materials, mesh.SourceSubMeshes[i]);
            mr.sharedMaterials = mats;
            mr.enabled = false;
            scene.ObjectCount++;
            scene.TriangleCount += mesh.Triangles;
        }

        static Material MaterialAt(Material[] materials, int index) =>
            materials == null || materials.Length == 0 ? null : materials[Mathf.Min(index, materials.Length - 1)];

        static bool IsUsable(Vector3 v) =>
            !float.IsNaN(v.x) && !float.IsNaN(v.y) && !float.IsNaN(v.z) && Mathf.Abs(v.x) > 1e-8f && Mathf.Abs(v.y) > 1e-8f && Mathf.Abs(v.z) > 1e-8f;

        static readonly MaterialPropertyBlock s_globalBlock = new MaterialPropertyBlock();
        static readonly MaterialPropertyBlock s_indexBlock = new MaterialPropertyBlock();

        static Material[] ResolveMaterials(Renderer r, ProxyScene scene, Dictionary<string, Material> cache, Dictionary<Material, Material> translated)
        {
            var resolved = ResolveBlocks(r, scene, cache);
            var result = new Material[resolved.Length];
            for (int i = 0; i < resolved.Length; i++)
                result[i] = NiProceduralMaterials.IsProcedural(resolved[i])
                    ? scene.Procedural.Placeholder(resolved[i], r, scene.Temporaries)
                    : MaterialTranslator.Translate(resolved[i], scene.Temporaries, translated);
            return result;
        }

        static Material[] ResolveBlocks(Renderer r, ProxyScene scene, Dictionary<string, Material> cache)
        {
            var shared = r.sharedMaterials;
            s_globalBlock.Clear();
            r.GetPropertyBlock(s_globalBlock);
            Material[] result = null;
            for (int i = 0; i < shared.Length; i++)
            {
                var src = shared[i];
                if (src == null)
                    continue;
                s_indexBlock.Clear();
                r.GetPropertyBlock(s_indexBlock, i);
                if (s_globalBlock.isEmpty && s_indexBlock.isEmpty)
                    continue;
                var resolved = ApplyBlocks(src, scene, cache);
                if (resolved == src)
                    continue;
                result ??= (Material[])shared.Clone();
                result[i] = resolved;
            }
            return result ?? shared;
        }

        static Material ApplyBlocks(Material src, ProxyScene scene, Dictionary<string, Material> cache)
        {
            var shader = src.shader;
            var key = new System.Text.StringBuilder();
            key.Append(src.GetInstanceID());
            var overrides = new List<(int type, string name, Vector4 value, Texture tex)>();
            int count = shader.GetPropertyCount();
            for (int p = 0; p < count; p++)
            {
                var name = shader.GetPropertyName(p);
                var type = shader.GetPropertyType(p);
                for (int b = 0; b < 2; b++)
                {
                    var block = b == 0 ? s_globalBlock : s_indexBlock;
                    switch (type)
                    {
                        case ShaderPropertyType.Color:
                            if (block.HasColor(name))
                                overrides.Add((0, name, block.GetColor(name), null));
                            break;
                        case ShaderPropertyType.Vector:
                            if (block.HasVector(name))
                                overrides.Add((1, name, block.GetVector(name), null));
                            break;
                        case ShaderPropertyType.Float:
                        case ShaderPropertyType.Range:
                            if (block.HasFloat(name))
                                overrides.Add((2, name, new Vector4(block.GetFloat(name), 0f, 0f, 0f), null));
                            break;
                        case ShaderPropertyType.Texture:
                            if (block.HasTexture(name))
                                overrides.Add((3, name, Vector4.zero, block.GetTexture(name)));
                            break;
                    }
                }
            }
            if (overrides.Count == 0)
                return src;
            foreach (var o in overrides)
                key.Append('|').Append(o.name).Append(o.value.ToString("F4")).Append(o.tex != null ? o.tex.GetInstanceID() : 0);
            var k = key.ToString();
            if (cache.TryGetValue(k, out var cached))
                return cached;

            var mat = new Material(src) { name = src.name, hideFlags = ProxyFlags };
            foreach (var o in overrides)
            {
                switch (o.type)
                {
                    case 0: mat.SetColor(o.name, o.value); break;
                    case 1: mat.SetVector(o.name, o.value); break;
                    case 2: mat.SetFloat(o.name, o.value.x); break;
                    case 3: mat.SetTexture(o.name, o.tex); break;
                }
            }
            scene.Temporaries.Add(mat);
            cache[k] = mat;
            return mat;
        }

        static SanitizedMesh Prepare(Mesh source, VertexColorMode colorMode, Dictionary<(Mesh, VertexColorMode), SanitizedMesh> cache, ProxyScene scene)
        {
            if (source == null)
                return null;
            if (cache.TryGetValue((source, colorMode), out var cached))
                return cached;
            var clean = MeshSanitizer.Build(source, colorMode, out var warning);
            if (warning != null)
                scene.Warnings.Add(warning);
            if (clean != null)
                scene.Temporaries.Add(clean.Mesh);
            cache[(source, colorMode)] = clean;
            return clean;
        }

        static Mesh BuildTerrainMesh(TerrainData data, int maxResolution)
        {
            int res = data.heightmapResolution;
            int step = Mathf.Max(1, Mathf.CeilToInt((res - 1) / (float)(maxResolution - 1)));
            int n = (res - 1) / step + 1;
            var heights = data.GetHeights(0, 0, res, res);
            var size = data.size;

            var vertices = new Vector3[n * n];
            var uvs = new Vector2[n * n];
            for (int z = 0; z < n; z++)
            {
                int iz = Mathf.Min(z * step, res - 1);
                for (int x = 0; x < n; x++)
                {
                    int ix = Mathf.Min(x * step, res - 1);
                    float u = ix / (float)(res - 1);
                    float v = iz / (float)(res - 1);
                    vertices[z * n + x] = new Vector3(u * size.x, heights[iz, ix] * size.y, v * size.z);
                    uvs[z * n + x] = new Vector2(u, v);
                }
            }

            var triangles = new int[(n - 1) * (n - 1) * 6];
            int k = 0;
            for (int z = 0; z < n - 1; z++)
            {
                for (int x = 0; x < n - 1; x++)
                {
                    int a = z * n + x;
                    int b = a + 1;
                    int c = a + n;
                    int d = c + 1;
                    triangles[k++] = a; triangles[k++] = c; triangles[k++] = b;
                    triangles[k++] = b; triangles[k++] = c; triangles[k++] = d;
                }
            }

            var mesh = new Mesh { name = data.name + "_terrain" };
            mesh.indexFormat = vertices.Length > 65000 ? IndexFormat.UInt32 : IndexFormat.UInt16;
            mesh.vertices = vertices;
            mesh.uv = uvs;
            mesh.triangles = triangles;
            mesh.RecalculateNormals();
            mesh.RecalculateTangents();
            mesh.RecalculateBounds();
            return mesh;
        }

        static Material BuildTerrainMaterial(Terrain terrain)
        {
            var hd = Pipeline.Current == PipelineKind.HighDefinition;
            var urp = Pipeline.Current == PipelineKind.Universal;
            var shader = Shader.Find(hd ? "HDRP/Lit" : urp ? "Universal Render Pipeline/Lit" : "Standard");
            if (shader == null)
                return terrain.materialTemplate;
            string colorName = urp || hd ? "_BaseColor" : "_Color";
            string mapName = hd ? "_BaseColorMap" : urp ? "_BaseMap" : "_MainTex";
            string smoothName = urp || hd ? "_Smoothness" : "_Glossiness";
            var mat = new Material(shader) { name = terrain.name + "_material", hideFlags = ProxyFlags };
            var layers = terrain.terrainData.terrainLayers;
            var layer = layers != null && layers.Length > 0 ? layers[0] : null;
            if (layer != null && layer.diffuseTexture != null)
            {
                var size = terrain.terrainData.size;
                mat.SetTexture(mapName, layer.diffuseTexture);
                mat.SetTextureScale(mapName, new Vector2(size.x / Mathf.Max(0.01f, layer.tileSize.x), size.z / Mathf.Max(0.01f, layer.tileSize.y)));
                mat.SetColor(colorName, Color.white);
                mat.SetFloat("_Metallic", layer.metallic);
                mat.SetFloat(smoothName, layer.smoothness);
            }
            else
            {
                mat.SetColor(colorName, new Color(0.45f, 0.42f, 0.38f));
                mat.SetFloat(smoothName, 0.1f);
            }
            return mat;
        }

        internal static void DestroySafe(Object o)
        {
            if (o == null)
                return;
            if (Application.isPlaying)
                Object.Destroy(o);
            else
                Object.DestroyImmediate(o);
        }
    }
}
