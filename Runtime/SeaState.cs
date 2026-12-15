using System.Collections.Generic;
using UnityEngine;

namespace Doris.BlenderRender
{
    public struct SeaState
    {
        public float seaLevel;
        public float windSpeedMps;
        public float windDirectionDeg;
        public bool hasWaterOptics;
        public Vector3 absorption;
        public Color scattering;
    }

    public interface ISeaStateProvider
    {
        bool TryGetSeaState(out SeaState state);
        bool IsSeaRenderer(Renderer renderer);
    }

    public static class SeaStateProviders
    {
        static readonly List<ISeaStateProvider> s_providers = new List<ISeaStateProvider>();

        public static void Register(ISeaStateProvider provider)
        {
            if (provider != null && !s_providers.Contains(provider))
                s_providers.Insert(0, provider);
        }

        public static void Unregister(ISeaStateProvider provider) => s_providers.Remove(provider);

        public static bool TryGet(out SeaState state)
        {
            foreach (var p in s_providers)
                if (p.TryGetSeaState(out state))
                    return true;
            state = default;
            return false;
        }

        public static bool IsSeaRenderer(Renderer renderer)
        {
            foreach (var p in s_providers)
                if (p.IsSeaRenderer(renderer))
                    return true;
            return false;
        }
    }

#if DORIS_CREST
    sealed class CrestSeaStateProvider : ISeaStateProvider
    {
        static readonly int AbsorptionId = Shader.PropertyToID("_Crest_Absorption");
        static readonly int ScatteringId = Shader.PropertyToID("_Crest_Scattering");

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        static void AutoRegister() => SeaStateProviders.Register(new CrestSeaStateProvider());

        public bool TryGetSeaState(out SeaState state)
        {
            var water = WaveHarmonic.Crest.WaterRenderer.Instance;
            if (water == null || !water.isActiveAndEnabled)
            {
                state = default;
                return false;
            }
            state = new SeaState
            {
                seaLevel = water.SeaLevel,
                windSpeedMps = water.WindSpeed / 3.6f,
                windDirectionDeg = water.WindDirection,
            };
            var mat = water.Surface != null ? water.Surface.Material : null;
            if (mat != null && mat.HasProperty(AbsorptionId) && mat.HasProperty(ScatteringId))
            {
                state.hasWaterOptics = true;
                state.absorption = mat.GetVector(AbsorptionId);
                state.scattering = mat.GetColor(ScatteringId).linear;
            }
            return true;
        }

        public bool IsSeaRenderer(Renderer renderer) =>
            renderer.GetComponentInParent<WaveHarmonic.Crest.WaterRenderer>(true) != null;
    }
#endif
}
