#if UNITY_EDITOR
using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Text.RegularExpressions;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;
using Object = UnityEngine.Object;

namespace Doris.BlenderRender
{
    internal sealed class HullBaseColorBaker : IDisposable
    {
        const string HullShaderName = "Shader Graphs/NI_Hull";
        const int AtlasSize = 4096;
        const int Padding = 8;
        const int BackColorSampleSize = 256;
        const string BackColorPrefix = "__DORIS_HULL_BACK__";
        static readonly int AtlasMode = Shader.PropertyToID("_DorisHullAtlas");
        readonly Dictionary<Shader, Shader> _shaders = new Dictionary<Shader, Shader>();

        public static bool Supports(Material material) =>
            material != null && material.shader != null && material.shader.name == HullShaderName;

        public void Bake(Mesh mesh, Matrix4x4 localToWorld, Material[] materials, List<Object> temporaries)
        {
            if (!mesh.HasVertexAttribute(VertexAttribute.Color) || !mesh.HasVertexAttribute(VertexAttribute.TexCoord1))
                throw new InvalidOperationException($"{mesh.name} : le bake NI_Hull requiert les UV et les couleurs de sommets du maillage.");
            mesh.uv3 = mesh.uv2;
            if (!Unwrapping.GenerateSecondaryUVSet(mesh))
                throw new InvalidOperationException($"{mesh.name} : impossible de déplier les UV du bake NI_Hull.");
            var atlasUvs = mesh.uv2;
            mesh.uv2 = mesh.uv3;
            mesh.uv3 = atlasUvs;

            var target = RenderTexture.GetTemporary(AtlasSize, AtlasSize, 0, RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB);
            try
            {
                using var commands = new CommandBuffer { name = "Bake NI_Hull" };
                commands.SetRenderTarget(target);
                commands.ClearRenderTarget(false, true, Color.clear);
                commands.SetViewport(new Rect(0, 0, AtlasSize, AtlasSize));
                commands.SetGlobalFloat(AtlasMode, 1f);
                var evaluationMaterials = new Dictionary<Material, Material>();
                var backColors = new Dictionary<Material, Color32>();
                try
                {
                    for (int subMesh = 0; subMesh < materials.Length; subMesh++)
                    {
                        var source = materials[subMesh];
                        if (!evaluationMaterials.TryGetValue(source, out var evaluation))
                        {
                            evaluation = CreateEvaluationMaterial(source);
                            evaluationMaterials.Add(source, evaluation);
                        }
                        commands.DrawMesh(mesh, localToWorld, evaluation, subMesh, 0);
                    }
                    commands.SetGlobalFloat(AtlasMode, 0f);
                    Graphics.ExecuteCommandBuffer(commands);
                    for (int subMesh = 0; subMesh < materials.Length; subMesh++)
                    {
                        var source = materials[subMesh];
                        if (!backColors.ContainsKey(source))
                            backColors.Add(source, ReadBackColor(mesh, localToWorld, evaluationMaterials[source], subMesh));
                    }
                }
                finally
                {
                    foreach (var material in evaluationMaterials.Values)
                        Object.DestroyImmediate(material);
                }

                var atlas = ReadAtlas(target);
                temporaries.Add(atlas);
                var exportShader = Shader.Find("Universal Render Pipeline/Lit");
                if (exportShader == null)
                    throw new InvalidOperationException("Shader URP Lit indisponible pour le bake NI_Hull.");
                var exported = new Dictionary<Material, Material>();
                for (int i = 0; i < materials.Length; i++)
                {
                    var source = materials[i];
                    if (!exported.TryGetValue(source, out var material))
                    {
                        var back = backColors[source];
                        material = new Material(exportShader)
                        {
                            name = $"{BackColorPrefix}{back.r:X2}{back.g:X2}{back.b:X2}_{source.name}",
                            hideFlags = HideFlags.HideAndDontSave,
                        };
                        temporaries.Add(material);
                        material.SetColor("_BaseColor", Color.white);
                        material.SetTexture("_BaseMap", atlas);
                        material.SetFloat("_Metallic", 0f);
                        material.SetFloat("_Smoothness", 0.3f);
                        exported.Add(source, material);
                    }
                    materials[i] = material;
                }
                mesh.uv = atlasUvs;
                mesh.uv2 = null;
                mesh.uv3 = null;
                mesh.colors = null;
            }
            finally
            {
                RenderTexture.ReleaseTemporary(target);
            }
        }

        static Color32 ReadBackColor(Mesh mesh, Matrix4x4 localToWorld, Material material, int subMesh)
        {
            var target = RenderTexture.GetTemporary(BackColorSampleSize, BackColorSampleSize, 0,
                RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB);
            var pixels = new Texture2D(BackColorSampleSize, BackColorSampleSize, TextureFormat.RGBA32, false);
            var previous = RenderTexture.active;
            try
            {
                using var commands = new CommandBuffer { name = "Bake NI_Hull back face" };
                commands.SetRenderTarget(target);
                commands.ClearRenderTarget(false, true, Color.clear);
                commands.SetViewport(new Rect(0, 0, BackColorSampleSize, BackColorSampleSize));
                commands.SetGlobalFloat(AtlasMode, 2f);
                commands.DrawMesh(mesh, localToWorld, material, subMesh, 0);
                commands.SetGlobalFloat(AtlasMode, 0f);
                Graphics.ExecuteCommandBuffer(commands);

                RenderTexture.active = target;
                pixels.ReadPixels(new Rect(0, 0, BackColorSampleSize, BackColorSampleSize), 0, 0, false);
                var samples = pixels.GetPixels32();
                int first = Array.FindIndex(samples, sample => sample.a == 255);
                if (first < 0)
                    throw new InvalidOperationException($"{mesh.name} : couleur des faces arrière de NI_Hull indisponible.");
                var color = samples[first];
                foreach (var sample in samples)
                    if (sample.a == 255 && !sample.Equals(color))
                        throw new InvalidOperationException($"{mesh.name} : les faces arrière de NI_Hull ne sont plus de couleur uniforme.");
                return color;
            }
            finally
            {
                RenderTexture.active = previous;
                Object.DestroyImmediate(pixels);
                RenderTexture.ReleaseTemporary(target);
            }
        }

        internal Material CreateEvaluationMaterial(Material source)
        {
            if (!_shaders.TryGetValue(source.shader, out var shader))
            {
                shader = CreateEvaluationShader(source.shader);
                _shaders.Add(source.shader, shader);
            }
            var material = new Material(shader) { hideFlags = HideFlags.HideAndDontSave };
            material.CopyPropertiesFromMaterial(source);
            return material;
        }

        static Shader CreateEvaluationShader(Shader source)
        {
            var path = AssetDatabase.GetAssetPath(source);
            var importer = AssetImporter.GetAtPath(path);
            var getShaderText = importer?.GetType().GetMethods(BindingFlags.Static | BindingFlags.NonPublic)
                .SingleOrDefault(method =>
                {
                    var parameters = method.GetParameters();
                    return method.Name == "GetShaderText" && parameters.Length == 4 &&
                           parameters[0].ParameterType == typeof(string) && parameters[1].IsOut && parameters[3].IsOut;
                });
            if (getShaderText == null)
                throw new InvalidOperationException("Générateur Shader Graph indisponible pour le bake NI_Hull.");
            var arguments = new object[] { path, null, null, null };
            var text = (string)getShaderText.Invoke(null, arguments);
            int properties = text.IndexOf("Properties", StringComparison.Ordinal);
            int subShader = text.IndexOf("SubShader", properties, StringComparison.Ordinal);
            int meta = text.IndexOf("Name \"Meta\"", subShader, StringComparison.Ordinal);
            if (meta < 0)
                throw new InvalidOperationException("Pass Meta introuvable dans le Shader Graph NI_Hull.");
            int start = text.IndexOf("HLSLPROGRAM", meta, StringComparison.Ordinal);
            int end = text.IndexOf("ENDHLSL", start, StringComparison.Ordinal);
            var program = text.Substring(start, end - start).Replace("\r\n", "\n");
            var include = new Regex(@"(?m)^\s*#include\s+""[^""]*/LightingMetaPass\.hlsl""[^\S\r\n]*$");
            if (!include.IsMatch(program))
                throw new InvalidOperationException("Pass Meta URP incompatible avec le bake NI_Hull.");
            program = include.Replace(program, _ => EvaluationPass, 1);
            var code = "Shader \"Hidden/Doris/NI_HullBaseColor\" { " +
                       text.Substring(properties, subShader - properties) +
                       "SubShader { Pass { Cull Off ZTest LEqual ZWrite On " + program + "\nENDHLSL\n} } }";
            var shader = ShaderUtil.CreateShaderAsset(code);
            if (shader == null || ShaderUtil.ShaderHasError(shader))
            {
                string errors = shader == null ? "" : string.Join("\n", ShaderUtil.GetShaderMessages(shader).Select(message => message.message));
                Object.DestroyImmediate(shader);
                throw new InvalidOperationException("Compilation du shader de bake NI_Hull impossible. " + errors);
            }
            if (arguments[1] is IEnumerable defaults)
                SetTextureDefaults(shader, defaults);
            return shader;
        }

        static void SetTextureDefaults(Shader shader, IEnumerable defaults)
        {
            var names = new List<string>();
            var textures = new List<Texture>();
            var editorUtilities = typeof(EditorUtility);
            var resolveTexture = editorUtilities.GetMethods(BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic)
                .First(method => method.Name == "EntityIdToObject" && method.GetParameters().Length == 1);
            foreach (var entry in defaults)
            {
                var type = entry.GetType();
                var id = type.GetField("textureId").GetValue(entry);
                if (resolveTexture.Invoke(null, new[] { id }) is Texture texture)
                {
                    names.Add((string)type.GetField("name").GetValue(entry));
                    textures.Add(texture);
                }
            }

            var materialUtility = editorUtilities.Assembly.GetType("UnityEditor.EditorMaterialUtility");
            var assign = materialUtility?.GetMethod("SetShaderNonModifiableDefaults",
                BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic);
            if (assign == null)
                throw new InvalidOperationException("Impossible de conserver les textures internes du Shader Graph NI_Hull.");
            assign.Invoke(null, new object[] { shader, names.ToArray(), textures.ToArray() });
        }

        const string EvaluationPass = @"
float _DorisHullAtlas;

PackedVaryings vert(Attributes input)
{
    Varyings output = BuildVaryings(input);
    if (_DorisHullAtlas > 0.5)
    {
        float2 position = input.uv2.xy * 2.0 - 1.0;
        #if UNITY_UV_STARTS_AT_TOP
            position.y = -position.y;
        #endif
        output.positionCS = float4(position, 0.5, 1.0);
    }
    else
    {
        output.positionCS = TransformObjectToHClip(input.positionOS);
    }
    return PackVaryings(output);
}

float4 frag(PackedVaryings packedInput) : SV_TARGET
{
    Varyings unpacked = UnpackVaryings(packedInput);
    UNITY_SETUP_INSTANCE_ID(unpacked);
    SurfaceDescriptionInputs inputs = BuildSurfaceDescriptionInputs(unpacked);
    if (_DorisHullAtlas > 0.5)
        inputs.FaceSign = _DorisHullAtlas < 1.5;
    return float4(SurfaceDescriptionFunction(inputs).BaseColor, 1.0);
}
";

        static Texture2D ReadAtlas(RenderTexture target)
        {
            var atlas = new Texture2D(target.width, target.height, TextureFormat.RGBA32, false)
            {
                name = "NI_Hull Base Color",
                hideFlags = HideFlags.HideAndDontSave,
                wrapMode = TextureWrapMode.Clamp,
            };
            var previous = RenderTexture.active;
            try
            {
                RenderTexture.active = target;
                atlas.ReadPixels(new Rect(0, 0, target.width, target.height), 0, 0, false);
                var pixels = atlas.GetPixels32();
                if (!Array.Exists(pixels, pixel => pixel.a != 0))
                    throw new InvalidOperationException("Le bake NI_Hull n'a couvert aucun pixel de l'atlas.");
                Dilate(pixels, atlas.width, atlas.height);
                atlas.SetPixels32(pixels);
                atlas.Apply(false);
                return atlas;
            }
            catch
            {
                Object.DestroyImmediate(atlas);
                throw;
            }
            finally
            {
                RenderTexture.active = previous;
            }
        }

        static void Dilate(Color32[] pixels, int width, int height)
        {
            for (int distance = 1; distance <= Padding; distance++)
            {
                byte thisPass = (byte)distance;
                for (int y = 0; y < height; y++)
                {
                    for (int x = 0; x < width; x++)
                    {
                        int index = y * width + x;
                        if (pixels[index].a != 0)
                            continue;
                        if (x > 0 && CopyNeighbor(index, index - 1))
                            continue;
                        if (x + 1 < width && CopyNeighbor(index, index + 1))
                            continue;
                        if (y > 0 && CopyNeighbor(index, index - width))
                            continue;
                        if (y + 1 < height)
                            CopyNeighbor(index, index + width);
                    }
                }

                bool CopyNeighbor(int destination, int source)
                {
                    var pixel = pixels[source];
                    if (pixel.a != 255 && pixel.a != thisPass - 1)
                        return false;
                    if (pixel.a == 0)
                        return false;
                    pixel.a = thisPass;
                    pixels[destination] = pixel;
                    return true;
                }
            }

            for (int i = 0; i < pixels.Length; i++)
                pixels[i].a = 255;
        }

        public void Dispose()
        {
            foreach (var shader in _shaders.Values)
                Object.DestroyImmediate(shader);
            _shaders.Clear();
        }
    }
}
#endif

