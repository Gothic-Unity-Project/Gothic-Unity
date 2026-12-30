using Gothic.Core.Domain.Meshes;
using Gothic.Core.Services.World;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.RenderGraphModule;
using UnityEngine.Rendering.Universal;

namespace Gothic.Core.Adapters.Rendering
{
    /// <summary>
    /// Gives the shaders this frame's shadow casting lamps, torches and spells (StationaryLightsService picks them)
    /// with our own position, range and color, and URP's additional light index for the shadow lookup (-1: URP doesn't
    /// have the light this frame). GothicShadowedLights (GothicShadows.hlsl) lights every object in their range with it -
    /// URP's per-object list holds 8 lights, a big world chunk near candles and oil lamps didn't get the lamp, its
    /// light ended at the chunk's edge.
    /// On the renderers with shadows (URP-HighFidelity-Renderer). Costs one loop over the visible lights per camera.
    /// </summary>
    public class GothicShadowLightsFeature : ScriptableRendererFeature
    {
        private static readonly int _positionsShaderId = Shader.PropertyToID("_GothicShadowLightPositions");
        private static readonly int _colorsShaderId = Shader.PropertyToID("_GothicShadowLightColors");
        private static readonly int _urpIndicesShaderId = Shader.PropertyToID("_GothicShadowLightUrpIndices");
        private static readonly int _countShaderId = Shader.PropertyToID("_GothicShadowLightCount");

        private ShadowLightsPass _pass;

        public override void Create()
        {
            _pass = new ShadowLightsPass { renderPassEvent = RenderPassEvent.BeforeRenderingShadows };
        }

        public override void AddRenderPasses(ScriptableRenderer renderer, ref RenderingData renderingData)
        {
            renderer.EnqueuePass(_pass);
        }

        private class ShadowLightsPass : ScriptableRenderPass
        {
            private const int _maxLights = StationaryLightShadowsDomain.MaxShadowLights;

            private readonly Light[] _lights = new Light[_maxLights];
            private readonly Vector4[] _positions = new Vector4[_maxLights];
            private readonly Vector4[] _colors = new Vector4[_maxLights];
            private readonly float[] _urpIndices = new float[_maxLights];
            private StationaryLightsService _lightsService;
            private float _nextResolveTime;

            /// <summary>
            /// The service only exists while the game runs (not for the Editor's scene view, not before the boot) -
            /// asked again once a second until then.
            /// </summary>
            private StationaryLightsService TryResolveLightsService()
            {
                if (!Application.isPlaying || Time.unscaledTime < _nextResolveTime ||
                    ReflexProjectInstaller.DIContainer == null)
                    return null;

                _nextResolveTime = Time.unscaledTime + 1f;
                try
                {
                    return ReflexProjectInstaller.DIContainer.Resolve<StationaryLightsService>();
                }
                catch (System.Exception)
                {
                    return null;
                }
            }

            public override void RecordRenderGraph(RenderGraph renderGraph, ContextContainer frameData)
            {
                _lightsService ??= TryResolveLightsService();
                var count = _lightsService?.FillShadowLights(_lights, _positions, _colors) ?? 0;
                if (count > 0)
                    FindUrpIndices(frameData.Get<UniversalLightData>(), count);

                // Also without any light: the list of the last camera or frame must not stay behind.
                Shader.SetGlobalVectorArray(_positionsShaderId, _positions);
                Shader.SetGlobalVectorArray(_colorsShaderId, _colors);
                Shader.SetGlobalFloatArray(_urpIndicesShaderId, _urpIndices);
                Shader.SetGlobalFloat(_countShaderId, count);
            }

            /// <summary>
            /// URP's additional light index: the visible lights in order, without the main light, up to its cap
            /// (ForwardLights.SetupAdditionalLightConstants).
            /// </summary>
            private void FindUrpIndices(UniversalLightData lightData, int count)
            {
                for (var i = 0; i < count; i++)
                    _urpIndices[i] = -1f;

                var visibleLights = lightData.visibleLights;
                var maxAdditional = UniversalRenderPipeline.maxVisibleAdditionalLights;
                var additionalIndex = 0;
                for (var i = 0; i < visibleLights.Length && additionalIndex < maxAdditional; i++)
                {
                    if (i == lightData.mainLightIndex)
                        continue;
                    var light = visibleLights[i].light;
                    if (light != null && _lightsService.IsShadowLight(light))
                    {
                        for (var j = 0; j < count; j++)
                            if (_lights[j] == light)
                                _urpIndices[j] = additionalIndex;
                    }
                    additionalIndex++;
                }
            }
        }
    }
}
