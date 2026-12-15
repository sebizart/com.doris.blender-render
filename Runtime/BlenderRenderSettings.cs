using System;
using System.IO;
using UnityEngine;

namespace Doris.BlenderRender
{
    public enum RenderEngine { Eevee, Cycles }
    public enum RenderQuality { Preview, Standard, Final }
    public enum ResolutionMode { ViewX1, ViewX2, Hd1080, Uhd2160, Hd720, Qhd1440 }
    public enum SeaMode { Ocean, Calm, None }
    public enum SkyMode { SceneSky, SolidColor }
    public enum ImageFormat { Png, Exr }
    public enum OutputMode { Image, Blend, Both }

    [Serializable]
    public class BlenderRenderSettings
    {
        const string PrefsKey = "Doris.BlenderRender.Settings";
        const int CurrentVersion = 3;

        public int version = CurrentVersion;
        public string blenderPath = "";
        public RenderEngine engine = RenderEngine.Cycles;
        public RenderQuality quality = RenderQuality.Standard;
        public ResolutionMode resolution = ResolutionMode.Hd1080;
        public SeaMode sea = SeaMode.Ocean;
        public SkyMode sky = SkyMode.SceneSky;
        public ImageFormat format = ImageFormat.Png;
        public OutputMode output = OutputMode.Image;
        public bool keepBlendFile;
        public string outputFolder = "";
        public bool openWhenDone = true;

        public bool frustumCulling = true;
        public bool onlyLod0 = true;
        public int terrainMaxResolution = 257;
        public int skyResolution = 1024;
        public float sunStrengthFactor = Mathf.PI;
        public float pointPowerFactor = 4f * Mathf.PI * Mathf.PI;
        public float skyStrength = 1f;
        public float skyRotationDeg = -90f;
        public string viewTransform = "Standard";
        public float exposure = 0f;
        public float oceanPatchSize = 200f;
        public int oceanRepeat = 10;
        public float defaultSeaLevel = 0f;
        public Vector3 defaultAbsorption = new Vector3(0.35f, 0.07f, 0.04f);
        public Color defaultScattering = new Color(0f, 0.06f, 0.09f, 1f);
        public float underwaterScatterDensity = 0.04f;
        public float underwaterDepth = 300f;
        public int timeoutSeconds = 3600;
        public bool keepTempFiles;

        public int Samples
        {
            get
            {
                if (engine == RenderEngine.Eevee)
                    return quality == RenderQuality.Preview ? 16 : quality == RenderQuality.Standard ? 64 : 256;
                return quality == RenderQuality.Preview ? 32 : quality == RenderQuality.Standard ? 128 : 512;
            }
        }

        public string ResolvedOutputFolder =>
            string.IsNullOrWhiteSpace(outputFolder)
                ? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "Renders", SafeFolderName(Application.productName))
                : outputFolder;

        static string SafeFolderName(string name)
        {
            if (string.IsNullOrWhiteSpace(name))
                return "Unity";
            foreach (var c in Path.GetInvalidFileNameChars())
                name = name.Replace(c, '_');
            return name.Trim();
        }

        public static readonly ResolutionMode[] ResolutionOrder =
        {
            ResolutionMode.ViewX1, ResolutionMode.ViewX2,
            ResolutionMode.Hd720, ResolutionMode.Hd1080, ResolutionMode.Qhd1440, ResolutionMode.Uhd2160,
        };

        public static bool FollowsView(ResolutionMode mode) => mode == ResolutionMode.ViewX1 || mode == ResolutionMode.ViewX2;

        public Vector2Int ResolveResolution(Camera cam)
        {
            switch (resolution)
            {
                case ResolutionMode.Hd720: return new Vector2Int(1280, 720);
                case ResolutionMode.Qhd1440: return new Vector2Int(2560, 1440);
                case ResolutionMode.Uhd2160: return new Vector2Int(3840, 2160);
                case ResolutionMode.Hd1080: return new Vector2Int(1920, 1080);
            }
            float aspect = cam.pixelHeight > 0 ? (float)cam.pixelWidth / cam.pixelHeight : 16f / 9f;
            int w = Mathf.Max(16, resolution == ResolutionMode.ViewX2 ? cam.pixelWidth * 2 : cam.pixelWidth);
            int h = Mathf.Max(16, Mathf.RoundToInt(w / aspect));
            return new Vector2Int(w, h);
        }

        public Plane[] FrustumPlanes(Camera cam)
        {
            var size = ResolveResolution(cam);
            var projection = cam.projectionMatrix;
            projection.m00 = projection.m11 * size.y / Mathf.Max(1, size.x);
            return GeometryUtility.CalculateFrustumPlanes(projection * cam.worldToCameraMatrix);
        }

        public static BlenderRenderSettings Load()
        {
            var s = new BlenderRenderSettings();
            var json = PlayerPrefs.GetString(PrefsKey, "");
            if (!string.IsNullOrEmpty(json))
            {
                s.version = 1;
                try { JsonUtility.FromJsonOverwrite(json, s); }
                catch (Exception e) { Debug.LogWarning("[BlenderRender] " + e.Message); }
            }
            if (s.version < 2)
            {
                s.viewTransform = "Standard";
                s.underwaterScatterDensity = 0.04f;
            }
            if (s.version < 3)
                s.output = s.keepBlendFile ? OutputMode.Both : OutputMode.Image;
            s.version = CurrentVersion;
            return s;
        }

        public bool RendersImage => output != OutputMode.Blend;
        public bool SavesBlend => output != OutputMode.Image;

        public void Save()
        {
            keepBlendFile = SavesBlend;
            PlayerPrefs.SetString(PrefsKey, JsonUtility.ToJson(this));
            PlayerPrefs.Save();
        }
    }
}
