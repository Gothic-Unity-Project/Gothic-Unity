#ifndef GOTHIC_COMMON_INCLUDED
#define GOTHIC_COMMON_INCLUDED

#define REFERENCE_TEX_ARRAY_SIZE 256

float3 _SunDirection;
real3 _SunColor;
real3 _AmbientColor;
// Time of day (Gothic's sky polyColor, SkyService): scales the outdoor world's baked light. Sun/ambient above already
// contain it. Stationary lights (fires, torches) are added on top and stay as bright at night.
real3 _DayLightColor;
real _PointLightIntensity;
bool _UnderwaterEffect;
float3 _UnderwaterColor;

float3 ApplyFog(float3 color, float3 worldPos)
{
    float viewDistance = length(_WorldSpaceCameraPos - worldPos);
    float unityFogFactor = saturate(viewDistance * unity_FogParams.z + unity_FogParams.w);
    return lerp(unity_FogColor.rgb, color, unityFogFactor);
}

float CalcMipLevel(float2 uv)
{
    float2 dx = ddx(uv);
    float2 dy = ddy(uv);
    float delta_max_sqr = max(dot(dx, dx), dot(dy, dy));

    return max(0.0, 0.5 * log2(delta_max_sqr));
}

// Animated textures of the world's solid materials (waterfalls, lava), one table per world (WorldMeshBuilder):
// xy = scroll in vertex uv per millisecond, z = frame count (array slices from the first one on), w = fps.
// Water animates per vertex instead (Lit-Water). Only the color passes animate: depth and shadows keep the first frame
// (waterfalls cast no shadow worth it, and depth priming is off).
#define GOTHIC_MAX_TEXTURE_ANIMATIONS 32
float4 _GothicTextureAnimations[GOTHIC_MAX_TEXTURE_ANIMATIONS];
float _GothicTextureAnimationCount;

// uv: the array uv (xy scaled by uvScale, z = slice, w = max mip level). marker: the vertex color's alpha, the
// table entry + 1 of world polygons - 0 (and VOB meshes' colors) match none, the uv stays.
float4 GothicAnimateTexture(float4 uv, float2 uvScale, half marker)
{
    int index = (int)(marker * 255.0 + 0.5) - 1;
    if (index < 0 || index >= (int)_GothicTextureAnimationCount)
        return uv;

    float4 animation = _GothicTextureAnimations[index];
    // The array slice repeats every 1 in uv: the offset wraps, so it keeps its precision over hours of play.
    uv.xy += frac(animation.xy * uvScale * (_Time.y * 1000.0));
    uv.z += floor(fmod(_Time.y * animation.w, max(animation.z, 1.0)));
    return uv;
}

// Lamps and fires: a bit stronger than their Gothic color - the light sum stops at 1 (GothicClampLight), so pools
// next to each other don't burn out.
#define STATIONARY_LIGHT_STRENGTH 1.4

// 1 at the light, 0 at its range: 1 - (d/R)² keeps the pool's middle bright (linear 1 - d/R faded at once).
float StationaryLightFalloff(float distanceSqr, float oneOverRangeSqr)
{
    return saturate(1.0 - distanceSqr * oneOverRangeSqr) * STATIONARY_LIGHT_STRENGTH;
}

float CustomDistanceAttenuation(float distanceSqr, float rcpSqrRange)
{
    return 1 - saturate(distanceSqr * rcpSqrRange);
}

Light CustomGetAdditionalPerObjectLight(int perObjectLightIndex, float3 positionWS)
{
    // Abstraction over Light input constants
    #if USE_STRUCTURED_BUFFER_FOR_LIGHT_DATA
                float4 lightPositionWS = _AdditionalLightsBuffer[perObjectLightIndex].position;
                half3 color = _AdditionalLightsBuffer[perObjectLightIndex].color.rgb;
                half4 distanceAndSpotAttenuation = _AdditionalLightsBuffer[perObjectLightIndex].attenuation;
                half4 spotDirection = _AdditionalLightsBuffer[perObjectLightIndex].spotDirection;
                uint lightLayerMask = _AdditionalLightsBuffer[perObjectLightIndex].layerMask;
    #else
    float4 lightPositionWS = _AdditionalLightsPosition[perObjectLightIndex];
    half3 color = _AdditionalLightsColor[perObjectLightIndex].rgb;
    half4 distanceAndSpotAttenuation = _AdditionalLightsAttenuation[perObjectLightIndex];
    half4 spotDirection = _AdditionalLightsSpotDir[perObjectLightIndex];
    uint lightLayerMask = asuint(_AdditionalLightsLayerMasks[perObjectLightIndex]);
    #endif

    // Directional lights store direction in lightPosition.xyz and have .w set to 0.0.
    // This way the following code will work for both directional and punctual lights.
    float3 lightVector = lightPositionWS.xyz - positionWS * lightPositionWS.w;
    float distanceSqr = max(dot(lightVector, lightVector), HALF_MIN);

    half3 lightDirection = half3(lightVector * rsqrt(distanceSqr));
    // full-float precision required on some platforms
    float attenuation = CustomDistanceAttenuation(distanceSqr, distanceAndSpotAttenuation.x) * AngleAttenuation(
        spotDirection.xyz, lightDirection, distanceAndSpotAttenuation.zw);

    Light light;
    light.direction = lightDirection;
    light.distanceAttenuation = attenuation;
    light.shadowAttenuation = 1.0;
    // This value can later be overridden in GetAdditionalLight(uint i, float3 positionWS, half4 shadowMask)
    light.color = color;
    light.layerMask = lightLayerMask;

    return light;
}

half3 AdditionalUnityLightDiffuse(Light light, real3 normal)
{
    real diffuseDot = saturate(dot(light.direction, normal));
    return light.color * light.distanceAttenuation * diffuseDot * _PointLightIntensity;
}

half3 SunAndAmbientDiffuse(float3 normal, half3 vertexShadowmap)
{
    half diffuseDot = saturate(dot(normal, -_SunDirection));
    return saturate(diffuseDot * _SunColor * vertexShadowmap + _AmbientColor);
}

// The sun's part of SunAndAmbientDiffuse - per vertex; the fragment adds the ambient after the sun's shadow
// (GothicSunAndAmbient in GothicShadows.hlsl).
half3 SunDiffuse(float3 normal, half3 vertexShadowmap)
{
    return saturate(dot(normal, -_SunDirection)) * _SunColor * vertexShadowmap;
}

// Apply underwater color tinting when flag is enabled
half3 ApplyUnderWaterEffect(half3 diffuse)
{
    if (_UnderwaterEffect)
    {
        diffuse *= _UnderwaterColor;
    }
    return diffuse;
}

#endif
