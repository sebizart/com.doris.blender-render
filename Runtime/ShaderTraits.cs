using System.Collections.Generic;
using System.IO;
using System.Text.RegularExpressions;
using UnityEngine;

namespace Doris.BlenderRender
{
    public enum VertexColorMode
    {
        None,
        Raw,
        Linearize,
    }

    public static class ShaderTraits
    {
        static readonly Dictionary<Shader, VertexColorMode> s_cache = new Dictionary<Shader, VertexColorMode>();

        static readonly Regex HlslColorInput = new Regex(@":\s*COLOR0?\b", RegexOptions.Compiled);
        static readonly Regex HlslGamma = new Regex(@"(GammaToLinearSpace|SRGBToLinear|FastSRGBToLinear)\s*\(\s*[\w\.]*colou?r", RegexOptions.Compiled | RegexOptions.IgnoreCase);
        static readonly Regex GraphRgbToLinear = new Regex("\"m_Conversion\"\\s*:\\s*\\{\\s*\"from\"\\s*:\\s*0\\s*,\\s*\"to\"\\s*:\\s*1", RegexOptions.Compiled);

        public static VertexColorMode VertexColors(Material m)
        {
            if (m == null || m.shader == null)
                return VertexColorMode.None;
            var shader = m.shader;
            if (!s_cache.TryGetValue(shader, out var mode))
            {
                mode = Analyze(shader);
                s_cache[shader] = mode;
            }
            return mode;
        }

        public static bool IsText(Material m) =>
            m != null && m.shader != null && (m.shader.name.StartsWith("TextMeshPro") || m.shader.name.StartsWith("GUI/Text"));

        static VertexColorMode Analyze(Shader shader)
        {
            var name = shader.name;
            if (name.StartsWith("Particles/") || name.StartsWith("Sprites/") || name.Contains("/Particles/"))
                return VertexColorMode.Raw;
#if UNITY_EDITOR
            var path = UnityEditor.AssetDatabase.GetAssetPath(shader);
            if (!string.IsNullOrEmpty(path) && File.Exists(path))
            {
                string text;
                try
                {
                    text = File.ReadAllText(path);
                }
                catch (IOException)
                {
                    text = null;
                }
                if (text != null)
                {
                    if (path.EndsWith(".shadergraph"))
                    {
                        if (!text.Contains("UnityEditor.ShaderGraph.VertexColorNode"))
                            return VertexColorMode.None;
                        return GraphRgbToLinear.IsMatch(text) ? VertexColorMode.Linearize : VertexColorMode.Raw;
                    }
                    if (path.EndsWith(".shader"))
                    {
                        if (!HlslColorInput.IsMatch(text))
                            return VertexColorMode.None;
                        return HlslGamma.IsMatch(text) ? VertexColorMode.Linearize : VertexColorMode.Raw;
                    }
                }
            }
#endif
            return NameSuggestsVertexColor(name) ? VertexColorMode.Raw : VertexColorMode.None;
        }

        static bool NameSuggestsVertexColor(string name)
        {
            if (string.IsNullOrEmpty(name))
                return false;
            var n = name.ToLowerInvariant().Replace("_", "").Replace(" ", "").Replace("-", "");
            return n.Contains("vertexcolo") || n.Contains("vcol") || n.Contains("vertcol");
        }
    }
}
