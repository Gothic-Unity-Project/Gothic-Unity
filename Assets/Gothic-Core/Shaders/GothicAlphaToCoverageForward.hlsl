// Forward lighting of Lit/AlphaToCoverage and Lit/AlphaToCoverage-Dynamic (highlighted): one piece of code, so both
// look the same and nothing jumps when DynamicMaterialService swaps them.
// Included inside the pass after the shader's own UnityPerMaterial buffer (needs _MainTex_TexelSize, _Cutoff,
// _MipScale, _DistanceFade, _StationaryLightCount and _StationaryLightIndices). A shader with the _WIND keyword
// includes GothicWind.hlsl before. The pass uses GothicAlphaToCoverageVert as its vertex function and returns
// GothicAlphaToCoverageShade from its fragment function.
#ifndef GOTHIC_ALPHA_TO_COVERAGE_FORWARD_INCLUDED
#define GOTHIC_ALPHA_TO_COVERAGE_FORWARD_INCLUDED

#include "GothicIncludes.hlsl"
#include "StationaryLighting.hlsl"
#include "GothicShadows.hlsl"

TEXTURE2D_ARRAY(_MainTex);
SAMPLER(sampler_MainTex);

struct GothicAlphaToCoverageAttributes
{
    float4 vertex : POSITION;
    float3 normal : NORMAL;
    float4 uv : TEXCOORD0;
    half3 color : COLOR;

    UNITY_VERTEX_INPUT_INSTANCE_ID
};

struct GothicAlphaToCoverageVaryings
{
    float4 vertex : SV_POSITION;
    float4 uv : TEXCOORD0;
    float distance : TEXCOORD1;
    float3 worldPos : TEXCOORD2;
    // The sun's part (shadowed per pixel); diffuse: fires/torches.
    half3 sunDiffuse : TEXCOORD3;
    half3 diffuse : COLOR;

    UNITY_VERTEX_OUTPUT_STEREO
};

// Fires/torches - the sun and the ambient come per pixel (GothicSunAndAmbient).
half3 GothicAlphaToCoverageLights(half3 normal, float3 worldPos)
{
    half3 diffuse = 0;

    for (uint k = 0; k < min(_StationaryLightCount, MAX_AFFECTING_STATIONARY_LIGHTS); k++)
    {
        uint lightIndex = _StationaryLightIndices[k / 4][k % 4];
        // Shadow casting lights come per pixel through URP (GothicShadowedLights).
        if (!IsStationaryLightShadowed(lightIndex))
            diffuse += AdditionalStationaryDiffuse(lightIndex, worldPos, normal);
    }

    return diffuse;
}

GothicAlphaToCoverageVaryings GothicAlphaToCoverageVert(GothicAlphaToCoverageAttributes v)
{
    GothicAlphaToCoverageVaryings o;

    UNITY_SETUP_INSTANCE_ID(v);
    UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(o);

    o.worldPos = TransformObjectToWorld(v.vertex.xyz);
#if defined(_WIND)
    o.worldPos = ApplyWind(o.worldPos);
    o.vertex = TransformWorldToHClip(o.worldPos);
#else
    o.vertex = TransformObjectToHClip(v.vertex.xyz);
#endif
    float3 toCamera = o.worldPos - _WorldSpaceCameraPos;
    o.distance = length(toCamera);
    o.uv = float4(v.uv.xy * REFERENCE_TEX_ARRAY_SIZE * _MainTex_TexelSize.xy, v.uv.zw);
    half3 normalWS = TransformObjectToWorldNormal(v.normal);
    o.sunDiffuse = SunDiffuse(normalWS, v.color);
    o.diffuse = GothicAlphaToCoverageLights(normalWS, o.worldPos);

    return o;
}

// brightness: the highlight, on top of the clamped light (like Lit/World). 1 = none.
half4 GothicAlphaToCoverageShade(GothicAlphaToCoverageVaryings i, float brightness)
{
    // Single-pass stereo: the fragment reads this eye's slice of URP's screen space textures (SSAO). Without
    // it the right eye read the left eye's ambient occlusion - a dark ghost next to every NPC, right eye only.
    UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(i);
    float mipLevel = CalcMipLevel(i.uv.xy * _MainTex_TexelSize.zw);
    half4 albedo = SAMPLE_TEXTURE2D_ARRAY_LOD(_MainTex, sampler_MainTex, i.uv.xy, i.uv.z,
                            clamp(mipLevel, 0, i.uv.w));
    // Rescale alpha by mip level since preserved coverage mip maps can't be generated at runtime.
    // Reuse mipLevel from above (CalcMipLevel already returns >= 0) instead of recomputing ddx/ddy + log2.
    albedo.a *= 1 + mipLevel * _MipScale;
    // Rescale alpha by partial derivative, faded by distance. This way, at a distance, the wide coverage is kept to
    // reduce aliasing further.
    albedo.a = lerp((albedo.a - _Cutoff) / max(fwidth(albedo.a), 0.0001) + 0.5, albedo.a,
                                          saturate(max(i.distance, 0.0001) / _DistanceFade));

    GothicOcclusion occlusion = GothicGetOcclusion(i.vertex);
    half3 light = GothicSunAndAmbient(i.sunDiffuse, i.worldPos, occlusion) +
        (i.diffuse + GothicShadowedLights(i.worldPos, half3(0, 1, 0), true)) * occlusion.direct;
    half3 diffuse = albedo.rgb * GothicClampLight(light) * brightness;

    diffuse = ApplyUnderWaterEffect(diffuse);

#if FOG_LINEAR || FOG_EXP || FOG_EXP2
    diffuse = ApplyFog(diffuse, i.worldPos);
#endif
    return half4(diffuse, albedo.a);
}

#endif
