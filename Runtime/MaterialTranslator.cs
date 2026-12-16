using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

namespace Doris.BlenderRender
{
    public enum PipelineKind
    {
        BuiltIn,
        Universal,
        HighDefinition,
        Other,
    }

    public static class Pipeline
    {
        public static PipelineKind Current
        {
            get
            {
                var rp = GraphicsSettings.currentRenderPipeline;
                if (rp == null)
                    return PipelineKind.BuiltIn;
                var name = rp.GetType().Name;
                if (name.Contains("Universal"))
                    return PipelineKind.Universal;
                if (name.Contains("HDRender") || name.Contains("HighDefinition"))
                    return PipelineKind.HighDefinition;
                return PipelineKind.Other;
            }
        }
    }

    public static class MaterialTranslator
    {
        sealed class Target
        {
            public string Shader;
            public string Color;
            public string Map;
            public string Metallic;
            public string Smoothness;
            public string Normal;
            public string Emission;
            public string EmissionMap;
        }

        static readonly Target Urp = new Target
        {
            Shader = "Universal Render Pipeline/Lit", Color = "_BaseColor", Map = "_BaseMap", Metallic = "_Metallic",
            Smoothness = "_Smoothness", Normal = "_BumpMap", Emission = "_EmissionColor", EmissionMap = "_EmissionMap",
        };

        static readonly Target Standard = new Target
        {
            Shader = "Standard", Color = "_Color", Map = "_MainTex", Metallic = "_Metallic",
            Smoothness = "_Glossiness", Normal = "_BumpMap", Emission = "_EmissionColor", EmissionMap = "_EmissionMap",
        };

        static readonly Target Hdrp = new Target
        {
            Shader = "HDRP/Lit", Color = "_BaseColor", Map = "_BaseColorMap", Metallic = "_Metallic",
            Smoothness = "_Smoothness", Normal = "_NormalMap", Emission = "_EmissiveColor", EmissionMap = "_EmissiveColorMap",
        };

        static readonly HashSet<string> Native = new HashSet<string>
        {
            "Standard",
            "Standard (Specular setup)",
            "Universal Render Pipeline/Lit",
            "Universal Render Pipeline/Simple Lit",
            "Universal Render Pipeline/Unlit",
            "Universal Render Pipeline/Baked Lit",
            "HDRP/Lit",
            "HDRP/Unlit",
            "Unlit/Color",
            "Unlit/Texture",
            "Unlit/Transparent",
            "Unlit/Transparent Cutout",
        };

        static readonly string[] ColorNames = { "_BaseColor", "_Color", "_MainColor", "_Tint", "_TintColor", "_AlbedoColor", "_DiffuseColor", "_ObjectColor", "_Albedo", "_Diffuse" };
        static readonly string[] MapNames = { "_BaseMap", "_MainTex", "_BaseColorMap", "_AlbedoMap", "_Albedo", "_DiffuseMap", "_Diffuse", "_ColorMap", "_Texture", "_Tex", "_MainTexture" };
        static readonly string[] NormalNames = { "_BumpMap", "_NormalMap", "_Normal", "_NormalTex", "_NormalTexture" };
        static readonly string[] EmissionNames = { "_EmissionColor", "_EmissiveColor", "_Emission", "_EmissiveColorLDR" };
        static readonly string[] EmissionMapNames = { "_EmissionMap", "_EmissiveColorMap", "_EmissiveMap", "_EmissionTex" };
        static readonly string[] MetallicNames = { "_Metallic", "_Metalness", "_Metal" };
        static readonly string[] SmoothnessNames = { "_Smoothness", "_Glossiness", "_Gloss" };
        static readonly string[] RoughnessNames = { "_Roughness" };

        static Target Current()
        {
            switch (Pipeline.Current)
            {
                case PipelineKind.Universal: return Urp;
                case PipelineKind.HighDefinition: return Hdrp;
                default: return Standard;
            }
        }

        public static bool IsNative(Shader shader)
        {
            if (shader == null)
                return false;
            var name = shader.name;
            return Native.Contains(name) || name.StartsWith("glTF") || name.StartsWith("Shader Graphs/glTF");
        }

        public static Material Translate(Material src, List<Object> temporaries, Dictionary<Material, Material> cache)
        {
            if (src == null)
                return null;
            if (IsNative(src.shader))
                return src;
            if (cache.TryGetValue(src, out var cached))
                return cached;
            var t = Current();
            var shader = Shader.Find(t.Shader);
            if (shader == null)
            {
                cache[src] = src;
                return src;
            }

            var mat = new Material(shader) { name = src.name, hideFlags = HideFlags.HideAndDontSave };
            var color = FindColor(src, ColorNames, out var hasColor) ?? Color.white;
            var map = FindTexture(src, MapNames, out var mapName) ?? FirstTexture(src, out mapName);
            if (!hasColor)
                color = FirstColor(src) ?? Color.white;
            mat.SetColor(t.Color, color);
            if (map != null)
            {
                mat.SetTexture(t.Map, map);
                mat.SetTextureScale(t.Map, src.GetTextureScale(mapName));
                mat.SetTextureOffset(t.Map, src.GetTextureOffset(mapName));
            }

            var metallic = FindFloat(src, MetallicNames);
            mat.SetFloat(t.Metallic, Mathf.Clamp01(metallic ?? 0f));
            var smoothness = FindFloat(src, SmoothnessNames);
            var roughness = FindFloat(src, RoughnessNames);
            mat.SetFloat(t.Smoothness, Mathf.Clamp01(smoothness ?? (roughness.HasValue ? 1f - roughness.Value : 0.3f)));

            var normal = FindTexture(src, NormalNames, out _);
            if (normal != null)
            {
                mat.SetTexture(t.Normal, normal);
                mat.EnableKeyword(t == Hdrp ? "_NORMALMAP_TANGENT_SPACE" : "_NORMALMAP");
                if (t == Hdrp)
                    mat.EnableKeyword("_NORMALMAP");
            }

            bool unlit = src.shader.name.IndexOf("unlit", System.StringComparison.OrdinalIgnoreCase) >= 0;
            var emission = FindColor(src, EmissionNames, out var hasEmission);
            var emissionMap = FindTexture(src, EmissionMapNames, out _);
            if (unlit)
            {
                emission = color;
                emissionMap = map;
                hasEmission = true;
                mat.SetColor(t.Color, Color.black);
            }
            if (hasEmission && emission.HasValue && emission.Value.maxColorComponent > 0.001f)
            {
                mat.SetColor(t.Emission, emission.Value);
                if (emissionMap != null)
                    mat.SetTexture(t.EmissionMap, emissionMap);
                mat.EnableKeyword("_EMISSION");
                mat.globalIlluminationFlags = MaterialGlobalIlluminationFlags.None;
            }

            bool transparent = src.renderQueue >= (int)RenderQueue.Transparent;
            if (transparent)
                MakeTransparent(mat, t);
            else if (src.IsKeywordEnabled("_ALPHATEST_ON") || src.renderQueue == (int)RenderQueue.AlphaTest)
                MakeCutout(mat, t, src);

            temporaries.Add(mat);
            cache[src] = mat;
            return mat;
        }

        static void MakeTransparent(Material mat, Target t)
        {
            if (t == Standard)
            {
                mat.SetFloat("_Mode", 3f);
                mat.EnableKeyword("_ALPHAPREMULTIPLY_ON");
            }
            else
            {
                mat.SetFloat(t == Hdrp ? "_SurfaceType" : "_Surface", 1f);
                mat.EnableKeyword("_SURFACE_TYPE_TRANSPARENT");
            }
            mat.renderQueue = (int)RenderQueue.Transparent;
        }

        static void MakeCutout(Material mat, Target t, Material src)
        {
            float cutoff = src.HasProperty("_Cutoff") ? src.GetFloat("_Cutoff") : src.HasProperty("_AlphaCutoff") ? src.GetFloat("_AlphaCutoff") : 0.5f;
            if (t == Standard)
                mat.SetFloat("_Mode", 1f);
            else
                mat.SetFloat(t == Hdrp ? "_AlphaCutoffEnable" : "_AlphaClip", 1f);
            mat.SetFloat(t == Hdrp ? "_AlphaCutoff" : "_Cutoff", cutoff);
            mat.EnableKeyword("_ALPHATEST_ON");
            mat.renderQueue = (int)RenderQueue.AlphaTest;
        }

        static Color? FindColor(Material m, string[] names, out bool found)
        {
            foreach (var n in names)
            {
                int id = Shader.PropertyToID(n);
                if (m.HasColor(id))
                {
                    found = true;
                    return m.GetColor(id);
                }
                if (m.HasVector(id))
                {
                    found = true;
                    Vector4 v = m.GetVector(id);
                    return new Color(v.x, v.y, v.z, v.w);
                }
            }
            found = false;
            return null;
        }

        static Color? FirstColor(Material m)
        {
            var s = m.shader;
            for (int i = 0; i < s.GetPropertyCount(); i++)
                if (s.GetPropertyType(i) == ShaderPropertyType.Color && (s.GetPropertyFlags(i) & ShaderPropertyFlags.HideInInspector) == 0)
                    return m.GetColor(s.GetPropertyNameId(i));
            return null;
        }

        static Texture FindTexture(Material m, string[] names, out string found)
        {
            foreach (var n in names)
            {
                int id = Shader.PropertyToID(n);
                if (m.HasTexture(id))
                {
                    var tex = m.GetTexture(id);
                    if (tex != null && tex.dimension == TextureDimension.Tex2D)
                    {
                        found = n;
                        return tex;
                    }
                }
            }
            found = null;
            return null;
        }

        static readonly string[] UtilityTextureWords = { "normal", "bump", "noise", "mask", "detail", "height", "occlusion", "metallic", "rough", "flow", "parallax", "marking" };

        static bool IsUtilityTexture(string name)
        {
            foreach (var word in UtilityTextureWords)
                if (name.IndexOf(word, System.StringComparison.OrdinalIgnoreCase) >= 0)
                    return true;
            return false;
        }

        internal static Material CreateFlat(string name, Color color)
        {
            var t = Current();
            var shader = Shader.Find(t.Shader);
            var mat = new Material(shader) { name = name, hideFlags = HideFlags.HideAndDontSave };
            mat.SetColor(t.Color, color);
            return mat;
        }

        static Texture FirstTexture(Material m, out string found)
        {
            var s = m.shader;
            for (int i = 0; i < s.GetPropertyCount(); i++)
            {
                if (s.GetPropertyType(i) != ShaderPropertyType.Texture || s.GetPropertyTextureDimension(i) != TextureDimension.Tex2D)
                    continue;
                var name = s.GetPropertyName(i);
                if (IsUtilityTexture(name))
                    continue;
                var tex = m.GetTexture(s.GetPropertyNameId(i));
                if (tex != null)
                {
                    found = name;
                    return tex;
                }
            }
            found = null;
            return null;
        }

        static float? FindFloat(Material m, string[] names)
        {
            foreach (var n in names)
            {
                int id = Shader.PropertyToID(n);
                if (m.HasFloat(id))
                    return m.GetFloat(id);
            }
            return null;
        }
    }
}
