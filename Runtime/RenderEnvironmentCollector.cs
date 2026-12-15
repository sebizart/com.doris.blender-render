using System.Collections.Generic;
using System.IO;
using UnityEngine;
using UnityEngine.Rendering;

namespace Doris.BlenderRender
{
    public static class RenderEnvironmentCollector
    {
        public static RenderJob.CameraDesc DescribeCamera(Camera cam)
        {
            var t = cam.transform;
            return new RenderJob.CameraDesc
            {
                position = t.position,
                forward = t.forward,
                up = t.up,
                fieldOfView = cam.fieldOfView,
                orthographic = cam.orthographic,
                orthographicSize = cam.orthographicSize,
                near = cam.nearClipPlane,
                far = cam.farClipPlane,
                lensShift = cam.usePhysicalProperties ? cam.lensShift : Vector2.zero,
            };
        }

        public static List<RenderJob.LightDesc> DescribeLights(Camera cam, BlenderRenderSettings s)
        {
            var result = new List<RenderJob.LightDesc>();
            foreach (var light in Object.FindObjectsByType<Light>(FindObjectsInactive.Exclude, FindObjectsSortMode.None))
            {
                if (!light.isActiveAndEnabled || light.intensity <= 0f)
                    continue;
                if ((light.gameObject.hideFlags & HideFlags.HideInHierarchy) != 0)
                    continue;
                var baking = light.bakingOutput;
                if (baking.isBaked && baking.lightmapBakeType == LightmapBakeType.Baked)
                    continue;

                var color = light.color.linear;
                if (light.useColorTemperature)
                    color *= Mathf.CorrelatedColorTemperatureToRGB(light.colorTemperature);

                var d = new RenderJob.LightDesc
                {
                    name = light.name,
                    position = light.transform.position,
                    forward = light.transform.forward,
                    color = color,
                    range = light.range,
                    shadows = light.shadows != LightShadows.None,
                };

                bool physical = Pipeline.Current == PipelineKind.HighDefinition;
                switch (light.type)
                {
                    case LightType.Directional:
                        d.type = "SUN";
                        d.energy = physical ? Lux(light) : light.intensity * s.sunStrengthFactor;
                        break;
                    case LightType.Point:
                        d.type = "POINT";
                        d.energy = physical ? Candela(light) * 4f * Mathf.PI : light.intensity * s.pointPowerFactor;
                        break;
                    case LightType.Spot:
                        d.type = "SPOT";
                        d.energy = physical ? Candela(light) * 4f * Mathf.PI : light.intensity * s.pointPowerFactor;
                        d.spotAngleDeg = light.spotAngle;
                        d.spotBlend = light.spotAngle > 0f ? Mathf.Clamp01(1f - light.innerSpotAngle / light.spotAngle) : 0.15f;
                        break;
                    default:
                        continue;
                }
                result.Add(d);
            }
            return result;
        }

        static float Lux(Light light)
        {
            switch (light.lightUnit)
            {
                case UnityEngine.Rendering.LightUnit.Ev100: return Mathf.Pow(2f, light.intensity - 3f) * Mathf.PI;
                default: return light.intensity;
            }
        }

        static float Candela(Light light)
        {
            switch (light.lightUnit)
            {
                case UnityEngine.Rendering.LightUnit.Lumen: return light.intensity / (4f * Mathf.PI);
                case UnityEngine.Rendering.LightUnit.Ev100: return Mathf.Pow(2f, light.intensity - 3f);
                default: return light.intensity;
            }
        }

        public static float PipelineExposure(List<RenderJob.LightDesc> lights)
        {
            if (Pipeline.Current != PipelineKind.HighDefinition)
                return 0f;
            var fixedEv = HdrpFixedExposure();
            if (fixedEv.HasValue)
                return -(fixedEv.Value + Mathf.Log(1.2f, 2f));
            float sun = 0f;
            foreach (var l in lights)
                if (l.type == "SUN")
                    sun = Mathf.Max(sun, l.energy);
            if (sun > 0f)
                return Mathf.Log(Mathf.PI / sun, 2f);
            return -(10f + Mathf.Log(1.2f, 2f));
        }

        static float? HdrpFixedExposure()
        {
            try
            {
                var vmType = System.Type.GetType("UnityEngine.Rendering.VolumeManager, Unity.RenderPipelines.Core.Runtime");
                var expType = System.Type.GetType("UnityEngine.Rendering.HighDefinition.Exposure, Unity.RenderPipelines.HighDefinition.Runtime");
                if (vmType == null || expType == null)
                    return null;
                var manager = vmType.GetProperty("instance")?.GetValue(null);
                var stack = manager?.GetType().GetProperty("stack")?.GetValue(manager);
                var get = stack?.GetType().GetMethod("GetComponent", new[] { typeof(System.Type) });
                var exposure = get?.Invoke(stack, new object[] { expType });
                if (exposure == null)
                    return null;
                object Value(string field)
                {
                    var param = expType.GetField(field)?.GetValue(exposure);
                    return param?.GetType().GetProperty("value")?.GetValue(param);
                }
                var mode = Value("mode");
                if (mode == null || System.Convert.ToInt32(mode) != 0)
                    return null;
                var ev = Value("fixedExposure");
                return ev != null ? System.Convert.ToSingle(ev) : (float?)null;
            }
            catch (System.Exception)
            {
                return null;
            }
        }

        public static RenderJob.WorldDesc DescribeWorld(Camera cam, BlenderRenderSettings s, string tempDir, List<string> warnings)
        {
            var world = new RenderJob.WorldDesc
            {
                mode = "COLOR",
                color = BackgroundColor(cam),
                ambient = AmbientColor(),
                strength = s.skyStrength,
                rotationDeg = s.skyRotationDeg,
            };
            if (s.sky != SkyMode.SceneSky)
                return world;
            if (RenderSettings.skybox == null || cam.clearFlags == CameraClearFlags.SolidColor)
            {
                warnings.Add("Pas de ciel (skybox) dans la scène : fond en couleur unie.");
                return world;
            }
            var path = Path.Combine(tempDir, "sky.exr");
            if (CaptureSky(cam, Mathf.Clamp(s.skyResolution, 128, 4096), path))
            {
                world.mode = "HDRI";
                world.hdriPath = path;
            }
            else
            {
                warnings.Add("Capture du ciel impossible : fond en couleur unie.");
            }
            return world;
        }

        static Color AmbientColor()
        {
            var dirs = new[] { Vector3.up, Vector3.down, Vector3.left, Vector3.right, Vector3.forward, Vector3.back };
            var results = new Color[dirs.Length];
            RenderSettings.ambientProbe.Evaluate(dirs, results);
            var sum = Color.black;
            foreach (var c in results)
                sum += c;
            sum /= results.Length;
            sum.a = 1f;
            return sum;
        }

        static Color BackgroundColor(Camera cam)
        {
            if (cam.clearFlags == CameraClearFlags.SolidColor)
                return cam.backgroundColor.linear;
            return RenderSettings.ambientSkyColor.linear;
        }

        static bool CaptureSky(Camera source, int size, string path)
        {
            var go = new GameObject("__BlenderRenderSkyCamera") { hideFlags = HideFlags.HideAndDontSave };
            var cube = new RenderTexture(size, size, 16, RenderTextureFormat.ARGBHalf) { dimension = TextureDimension.Cube };
            var equirect = new RenderTexture(size * 2, size, 0, RenderTextureFormat.ARGBHalf);
            Texture2D tex = null;
            var previous = RenderTexture.active;
            try
            {
                go.transform.position = source.transform.position;
                var cam = go.AddComponent<Camera>();
                cam.enabled = false;
                cam.cullingMask = 0;
                cam.clearFlags = CameraClearFlags.Skybox;
                cam.allowHDR = true;
                cam.nearClipPlane = 0.1f;
                cam.farClipPlane = 10f;
                if (!cam.RenderToCubemap(cube, 63))
                    return false;
                cube.ConvertToEquirect(equirect, Camera.MonoOrStereoscopicEye.Mono);
                RenderTexture.active = equirect;
                tex = new Texture2D(size * 2, size, TextureFormat.RGBAHalf, false, true);
                tex.ReadPixels(new Rect(0, 0, size * 2, size), 0, 0);
                tex.Apply();
                File.WriteAllBytes(path, tex.EncodeToEXR(Texture2D.EXRFlags.CompressZIP));
                return true;
            }
            catch (System.Exception e)
            {
                Debug.LogWarning("[BlenderRender] Capture du ciel : " + e.Message);
                return false;
            }
            finally
            {
                RenderTexture.active = previous;
                RenderSceneCollector.DestroySafe(tex);
                cube.Release();
                equirect.Release();
                RenderSceneCollector.DestroySafe(cube);
                RenderSceneCollector.DestroySafe(equirect);
                RenderSceneCollector.DestroySafe(go);
            }
        }

        public static RenderJob.SeaDesc DescribeSea(Camera cam, BlenderRenderSettings s)
        {
            var sea = new RenderJob.SeaDesc
            {
                mode = "NONE",
                level = s.defaultSeaLevel,
                windSpeed = 8f,
                windDirectionDeg = 0f,
                patchSize = s.oceanPatchSize,
                repeat = Mathf.Max(1, s.oceanRepeat),
                center = cam.transform.position,
                absorption = s.defaultAbsorption,
                scattering = s.defaultScattering,
                scatterDensity = s.underwaterScatterDensity,
                depth = s.underwaterDepth,
            };
            if (s.sea == SeaMode.None)
                return sea;
            bool found = SeaStateProviders.TryGet(out var state);
            if (found)
            {
                sea.level = state.seaLevel;
                sea.windSpeed = state.windSpeedMps;
                sea.windDirectionDeg = state.windDirectionDeg;
                if (state.hasWaterOptics)
                {
                    sea.absorption = state.absorption;
                    sea.scattering = state.scattering;
                }
            }
            sea.underwater = cam.transform.position.y < sea.level;
            sea.mode = s.sea == SeaMode.Ocean && found ? "OCEAN" : "CALM";
            return sea;
        }

        public static string DescribeSeaSummary()
        {
            if (!SeaStateProviders.TryGet(out var state))
                return "Aucune mer détectée dans la scène";
            float knots = state.windSpeedMps * 1.943844f;
            return $"Vent {knots:0} noeuds, {Mathf.Repeat(state.windDirectionDeg, 360f):0}° · niveau {state.seaLevel:0.##} m";
        }
    }
}
