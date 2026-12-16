using System;
using System.Collections.Generic;
using UnityEngine;

namespace Doris.BlenderRender
{
    [Serializable]
    public class RenderJob
    {
        public int version = 1;
        public string gltfPath;
        public string outputPath;
        public string saveBlend;
        public bool renderImage = true;
        public CameraDesc camera = new CameraDesc();
        public OutputDesc output = new OutputDesc();
        public EngineDesc engine = new EngineDesc();
        public WorldDesc world = new WorldDesc();
        public SeaDesc sea = new SeaDesc();
        public List<LightDesc> lights = new List<LightDesc>();
        public List<ProceduralDesc> procedural = new List<ProceduralDesc>();

        [Serializable]
        public class ProceduralDesc
        {
            public string name;
            public string source;
            public bool waterline;
            public List<string> keywords = new List<string>();
            public List<NamedFloat> floats = new List<NamedFloat>();
            public List<NamedColor> colors = new List<NamedColor>();
            public List<NamedVector> vectors = new List<NamedVector>();
            public List<NamedTexture> textures = new List<NamedTexture>();
            public List<Vector4> holes = new List<Vector4>();
            public Vector3 holeScale;
        }

        [Serializable]
        public class NamedFloat
        {
            public string name;
            public float value;
        }

        [Serializable]
        public class NamedColor
        {
            public string name;
            public Color value;
        }

        [Serializable]
        public class NamedVector
        {
            public string name;
            public Vector4 value;
        }

        [Serializable]
        public class NamedTexture
        {
            public string name;
            public string path;
            public bool srgb;
        }

        [Serializable]
        public class CameraDesc
        {
            public Vector3 position, forward, up;
            public float fieldOfView;
            public bool orthographic;
            public float orthographicSize, near, far;
            public Vector2 lensShift;
        }

        [Serializable]
        public class OutputDesc
        {
            public int width, height;
            public string format;
            public string viewTransform;
            public float exposure;
        }

        [Serializable]
        public class EngineDesc
        {
            public string name;
            public int samples;
            public bool denoise;
            public bool raytracing;
        }

        [Serializable]
        public class WorldDesc
        {
            public string mode;
            public string hdriPath;
            public Color color;
            public Color ambient;
            public float strength;
            public float rotationDeg;
        }

        [Serializable]
        public class SeaDesc
        {
            public string mode;
            public float level;
            public float windSpeed;
            public float windDirectionDeg;
            public float patchSize;
            public int repeat;
            public Vector3 center;
            public bool underwater;
            public Vector3 absorption;
            public Color scattering;
            public float scatterDensity;
            public float depth;
        }

        [Serializable]
        public class LightDesc
        {
            public string type;
            public string name;
            public Vector3 position, forward;
            public Color color;
            public float energy;
            public float spotAngleDeg;
            public float spotBlend;
            public float range;
            public bool shadows;
        }
    }
}
