using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using UnityEngine;
using UnityEngine.Experimental.Rendering;
using UnityEngine.Rendering;
using Object = UnityEngine.Object;

namespace Doris.BlenderRender
{
    internal sealed class NiProceduralMaterials
    {
        public const string Prefix = "__DORIS_NIPROC__";
        const int MaxHoles = 128;
        static readonly int HolesId = Shader.PropertyToID("_NIHullHoles");
        static readonly int HoleCountId = Shader.PropertyToID("_NIHullHoleCount");
        static readonly string[] TextureNames = { "_NoiseTex", "_MarkingTex", "_DetailNormalMap" };
        static readonly MaterialPropertyBlock s_block = new MaterialPropertyBlock();
        static readonly List<Vector4> s_holes = new List<Vector4>();

        sealed class Entry
        {
            public Material Source;
            public Material Placeholder;
            public List<Vector4> Holes;
            public Vector3 Scale;
        }

        readonly Dictionary<string, Entry> _entries = new Dictionary<string, Entry>();
        readonly List<Entry> _ordered = new List<Entry>();

        public static bool IsProcedural(Material m) =>
            m != null && m.shader != null && m.HasProperty("_NoiseTex") && m.HasProperty("_WearAmount") &&
            m.HasProperty("_StreakCoverage") && m.HasProperty("_HullColor") && m.HasProperty("_UpAxis");

        public static bool UsesProcedural(Renderer r)
        {
            foreach (var m in r.sharedMaterials)
                if (IsProcedural(m))
                    return true;
            return false;
        }

        public Material Placeholder(Material source, Renderer renderer, List<Object> temporaries)
        {
            var holes = ReadHoles(renderer);
            var scale = renderer.transform.lossyScale;
            var key = new StringBuilder().Append(source.GetInstanceID());
            if (holes.Count > 0)
            {
                key.Append('|').Append(scale.ToString("F4"));
                foreach (var h in holes)
                    key.Append('|').Append(h.ToString("F4"));
            }
            var k = key.ToString();
            if (_entries.TryGetValue(k, out var entry))
                return entry.Placeholder;

            var placeholder = MaterialTranslator.CreateFlat(Prefix + _ordered.Count, source.GetColor("_HullColor"));
            temporaries.Add(placeholder);
            entry = new Entry { Source = source, Placeholder = placeholder, Holes = holes, Scale = scale };
            _entries.Add(k, entry);
            _ordered.Add(entry);
            return placeholder;
        }

        static List<Vector4> ReadHoles(Renderer renderer)
        {
            var result = new List<Vector4>();
            s_block.Clear();
            renderer.GetPropertyBlock(s_block);
            if (s_block.isEmpty || !s_block.HasFloat(HoleCountId))
                return result;
            int count = Mathf.Min(Mathf.RoundToInt(s_block.GetFloat(HoleCountId)), MaxHoles);
            if (count <= 0)
                return result;
            s_holes.Clear();
            s_block.GetVectorArray(HolesId, s_holes);
            for (int i = 0; i < count && i < s_holes.Count; i++)
                result.Add(s_holes[i]);
            return result;
        }

        public List<RenderJob.ProceduralDesc> Describe(string folder, List<string> warnings)
        {
            var result = new List<RenderJob.ProceduralDesc>();
            var written = new Dictionary<Texture, string>();
            foreach (var e in _ordered)
            {
                var m = e.Source;
                var d = new RenderJob.ProceduralDesc
                {
                    name = e.Placeholder.name,
                    source = m.name,
                    waterline = m.HasProperty("_WaterlineHeight"),
                    holes = e.Holes,
                    holeScale = e.Scale,
                };
                d.keywords.AddRange(m.shaderKeywords);
                var shader = m.shader;
                int count = shader.GetPropertyCount();
                for (int p = 0; p < count; p++)
                {
                    var name = shader.GetPropertyName(p);
                    switch (shader.GetPropertyType(p))
                    {
                        case ShaderPropertyType.Float:
                        case ShaderPropertyType.Range:
                            d.floats.Add(new RenderJob.NamedFloat { name = name, value = m.GetFloat(name) });
                            break;
                        case ShaderPropertyType.Color:
                            d.colors.Add(new RenderJob.NamedColor { name = name, value = m.GetColor(name).linear });
                            break;
                        case ShaderPropertyType.Vector:
                            d.vectors.Add(new RenderJob.NamedVector { name = name, value = m.GetVector(name) });
                            break;
                    }
                }
                foreach (var texName in TextureNames)
                {
                    if (!m.HasProperty(texName))
                        continue;
                    var tex = m.GetTexture(texName);
                    if (tex == null)
                        continue;
                    if (!written.TryGetValue(tex, out var path))
                    {
                        path = Path.Combine(folder, $"niproc_{written.Count}.png");
                        try
                        {
                            WritePng(tex, path, texName == "_DetailNormalMap");
                        }
                        catch (Exception ex)
                        {
                            warnings.Add($"{m.name} : texture {texName} non exportée ({ex.Message})");
                            path = null;
                        }
                        written[tex] = path;
                    }
                    if (path == null)
                        continue;
                    d.textures.Add(new RenderJob.NamedTexture
                    {
                        name = texName,
                        path = path,
                        srgb = GraphicsFormatUtility.IsSRGBFormat(tex.graphicsFormat),
                    });
                }
                result.Add(d);
            }
            return result;
        }

        static void WritePng(Texture tex, string path, bool normalMap)
        {
            bool srgb = GraphicsFormatUtility.IsSRGBFormat(tex.graphicsFormat);
            int w = Mathf.Max(1, tex.width);
            int h = Mathf.Max(1, tex.height);
            var rt = RenderTexture.GetTemporary(w, h, 0, RenderTextureFormat.ARGB32,
                srgb ? RenderTextureReadWrite.sRGB : RenderTextureReadWrite.Linear);
            var copy = new Texture2D(w, h, TextureFormat.RGBA32, false, !srgb);
            var previous = RenderTexture.active;
            try
            {
                Graphics.Blit(tex, rt);
                RenderTexture.active = rt;
                copy.ReadPixels(new Rect(0, 0, w, h), 0, 0, false);
                if (normalMap)
                {
                    var pixels = copy.GetPixels32();
                    for (int i = 0; i < pixels.Length; i++)
                    {
                        var c = pixels[i];
                        float x = (c.r / 255f) * (c.a / 255f) * 2f - 1f;
                        float y = c.g / 255f * 2f - 1f;
                        float z = Mathf.Sqrt(Mathf.Clamp01(1f - x * x - y * y));
                        pixels[i] = new Color32((byte)Mathf.RoundToInt((x * 0.5f + 0.5f) * 255f),
                            (byte)Mathf.RoundToInt((y * 0.5f + 0.5f) * 255f),
                            (byte)Mathf.RoundToInt((z * 0.5f + 0.5f) * 255f), 255);
                    }
                    copy.SetPixels32(pixels);
                }
                File.WriteAllBytes(path, copy.EncodeToPNG());
            }
            finally
            {
                RenderTexture.active = previous;
                RenderTexture.ReleaseTemporary(rt);
                RenderSceneCollector.DestroySafe(copy);
            }
        }
    }
}
