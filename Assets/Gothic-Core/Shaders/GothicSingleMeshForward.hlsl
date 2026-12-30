// Forward lighting of Lit/SingleMesh and Lit/SingleMesh-Dynamic (highlighted or faded): one piece of code, so both
// look the same and nothing jumps when DynamicMaterialService swaps them.
// Included inside the pass after the shader's own UnityPerMaterial buffer (needs _MainTex_ST and _Fatness). The pass
// uses GothicSingleMeshVert as its vertex function and returns GothicSingleMeshShade from its fragment function.
#ifndef GOTHIC_SINGLE_MESH_FORWARD_INCLUDED
#define GOTHIC_SINGLE_MESH_FORWARD_INCLUDED

#include "GothicIncludes.hlsl"
#include "GothicShadows.hlsl"

// Texture/sampler live outside the CBUFFER (a sampler inside UnityPerMaterial makes the shader
// SRP-Batcher-incompatible). Only the _ST stays as the per-material constant.
TEXTURE2D(_MainTex);
SAMPLER(sampler_MainTex);

struct GothicSingleMeshAttributes
{
    float4 vertex : POSITION;
    half3 color : COLOR;
    half3 normal : NORMAL;
    half2 uv : TEXCOORD0;

    UNITY_VERTEX_INPUT_INSTANCE_ID
};

struct GothicSingleMeshVaryings
{
    float4 vertex : SV_POSITION;
    half2 uv : TEXCOORD0;
    float3 worldPos : TEXCOORD1;
    // The sun's part (shadowed per pixel); diffuse: lights.
    half3 sunDiffuse : TEXCOORD2;
    half3 normalWS : TEXCOORD3;
    half3 diffuse : COLOR;

    UNITY_VERTEX_OUTPUT_STEREO
};

// Lights - the sun and the ambient come per pixel (GothicSunAndAmbient).
half3 GothicSingleMeshLights(half3 normal, float3 worldPos)
{
    half3 diffuse = 0;

    for (int j = 0; j < min(MAX_VISIBLE_LIGHTS, unity_LightData.y); j++)
    {
        int lightIndex = GetPerObjectLightIndex(j);
        // Shadow casting lights come per pixel (GothicShadowedLights).
        if (GothicIsListedLight(lightIndex))
            continue;
        Light light = CustomGetAdditionalPerObjectLight(lightIndex, worldPos);
        diffuse += AdditionalUnityLightDiffuse(light, normal);
    }

    return diffuse;
}

GothicSingleMeshVaryings GothicSingleMeshVert(GothicSingleMeshAttributes v)
{
    GothicSingleMeshVaryings o;

    UNITY_SETUP_INSTANCE_ID(v);
    UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(o);

    // Fatter or thinner NPCs (0 for everything else).
    float3 position = v.vertex.xyz + v.normal * _Fatness;
    o.worldPos = TransformObjectToWorld(position);
    o.vertex = TransformObjectToHClip(position);
    o.uv = TRANSFORM_TEX(v.uv, _MainTex);
    half3 normalWS = TransformObjectToWorldNormal(v.normal);
    o.sunDiffuse = SunDiffuse(normalWS, v.color);
    o.normalWS = normalWS;
    o.diffuse = GothicSingleMeshLights(normalWS, o.worldPos);
    return o;
}

// brightness: the highlight, on top of the clamped light (like Lit/World). 1 = none.
half4 GothicSingleMeshShade(GothicSingleMeshVaryings i, float brightness, float alpha)
{
    // Single-pass stereo: the fragment reads this eye's slice of URP's screen space textures (SSAO). Without
    // it the right eye read the left eye's ambient occlusion - a dark ghost next to every NPC, right eye only.
    UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(i);
    half4 albedo = SAMPLE_TEXTURE2D(_MainTex, sampler_MainTex, i.uv);
    GothicOcclusion occlusion = GothicGetOcclusion(i.vertex);
    half3 light = GothicSunAndAmbient(i.sunDiffuse, i.worldPos, occlusion) +
        (i.diffuse + GothicShadowedLights(i.worldPos, normalize(i.normalWS), false, false)) * occlusion.direct;
    half3 diffuse = albedo.rgb * GothicClampLight(light) * brightness;

    diffuse = ApplyUnderWaterEffect(diffuse);

#if FOG_LINEAR || FOG_EXP || FOG_EXP2
    diffuse = ApplyFog(diffuse, i.worldPos);
#endif
    return half4(diffuse, alpha);
}

#endif
