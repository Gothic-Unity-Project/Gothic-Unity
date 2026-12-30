// Dynamic sun/moon shadows on Gothic's light (GD3D11-like): the shadow only darkens the light that comes from the sun -
// Gothic's baked vertex light on outdoor polygons, the sun part of objects and NPCs. Ambient light, lightmaps and
// fires/torches stay. Surfaces facing away from the sun get no extra shadow: Gothic's vertex light already has it.
// The shadow map is URP's main light (the "Sun" light of SkyService); its shadowStrength follows the time of day.
// Without the shadow keywords (Quest, shadows off) GothicSunShadow is 1 and compiles away.
#ifndef GOTHIC_SHADOWS_INCLUDED
#define GOTHIC_SHADOWS_INCLUDED

#if defined(_MAIN_LIGHT_SHADOWS) || defined(_MAIN_LIGHT_SHADOWS_CASCADE) || defined(_MAIN_LIGHT_SHADOWS_SCREEN)
    #define GOTHIC_RECEIVE_SUN_SHADOWS
#endif

// 1 = lit, down to 1 - shadowStrength in the sun's shadow. Faded out towards the shadow distance.
half GothicSunShadow(float3 worldPos)
{
#if defined(GOTHIC_RECEIVE_SUN_SHADOWS)
    float4 shadowCoord = TransformWorldToShadowCoord(worldPos);
    half shadow = MainLightRealtimeShadow(shadowCoord);
    return lerp(shadow, 1, GetMainLightShadowFade(worldPos));
#else
    return 1;
#endif
}

// How much of a surface's light comes from the sun's direction: 0 facing away, 1 facing it (a soft edge, so the
// terminator doesn't show the shadow map's bias). _SunDirection points from the sun to the ground.
half GothicSunFacing(half3 normalWS)
{
    return saturate(dot(normalWS, -_SunDirection) * 4);
}

// Screen space ambient occlusion (URP's SSAO feature, PC): indirect darkens Gothic's baked light and the ambient,
// direct (weaker, the feature's "direct lighting strength") the sun and the fires. 1 without SSAO.
struct GothicOcclusion
{
    half indirect;
    half direct;
};

GothicOcclusion GothicGetOcclusion(float4 positionCS)
{
    GothicOcclusion occlusion;
#if defined(_SCREEN_SPACE_OCCLUSION)
    AmbientOcclusionFactor ao = GetScreenSpaceAmbientOcclusion(GetNormalizedScreenSpaceUV(positionCS));
    occlusion.indirect = ao.indirectAmbientOcclusion;
    occlusion.direct = ao.directAmbientOcclusion;
#else
    occlusion.indirect = 1;
    occlusion.direct = 1;
#endif
    return occlusion;
}

// Gothic's light is 0...1 per channel (8 bit vertex light): a lamp's pool next to another's and the baked light
// burnt the colors out (bright orange) - the sum stops at 1, like in the engine.
half3 GothicClampLight(half3 light)
{
    return min(light, 1.0);
}

// Objects and plants: sun (shadowed) + ambient, both occluded, per pixel.
half3 GothicSunAndAmbient(half3 sunDiffuse, float3 worldPos, GothicOcclusion occlusion)
{
    return saturate(sunDiffuse * GothicSunShadow(worldPos) * occlusion.direct + _AmbientColor * occlusion.indirect);
}

// This frame's shadow casting lights: the few closest lamps and fires, the torch, spells (GothicShadowLightsFeature).
// Their values are ours, the same as in the pool's slots and the Unity lights (LampLight) - URP only adds the shadow.
// Without _ADDITIONAL_LIGHT_SHADOWS (Quest, lower quality levels, none this frame) nothing reads the list: the pool
// and the objects' per-object lights light everything.
// Same as StationaryLightShadowsDomain.MaxShadowLights.
#define GOTHIC_MAX_SHADOW_LIGHTS 10

// w: 1/range²
float4 _GothicShadowLightPositions[GOTHIC_MAX_SHADOW_LIGHTS];
// a: 1 = indoor light, like _GlobalStationaryLightColors.
half4 _GothicShadowLightColors[GOTHIC_MAX_SHADOW_LIGHTS];
// The light among URP's additional lights, -1: URP doesn't have it this frame.
float _GothicShadowLightUrpIndices[GOTHIC_MAX_SHADOW_LIGHTS];
float _GothicShadowLightCount;

// True for one of the object's per-object lights (URP's additional light index) that GothicShadowedLights adds.
bool GothicIsListedLight(int urpLightIndex)
{
    bool isListed = false;
#if defined(_ADDITIONAL_LIGHT_SHADOWS)
    int count = min(GOTHIC_MAX_SHADOW_LIGHTS, (int)_GothicShadowLightCount);
    for (int k = 0; k < count; k++)
        isListed = isListed || (int)_GothicShadowLightUrpIndices[k] == urpLightIndex;
#endif
    return isListed;
}

// The shadow casting lights, per pixel with their cube shadow. World and plants (isStationaryFalloff): like a
// stationary light (StationaryLightFalloff, no N·L, StationaryLighting.hlsl - which skips them). Objects and NPCs: like their
// other lights (AdditionalUnityLightDiffuse).
// isOutdoorSurface: an indoor light without a shadow this frame skips it like in the pool, the roof can't stop it.
half3 GothicShadowedLights(float3 worldPos, half3 normalWS, bool isStationaryFalloff, bool isOutdoorSurface)
{
    half3 diffuse = 0;
#if defined(_ADDITIONAL_LIGHT_SHADOWS)
    int count = min(GOTHIC_MAX_SHADOW_LIGHTS, (int)_GothicShadowLightCount);
    for (int k = 0; k < count; k++)
    {
        float4 positionAndAttenuation = _GothicShadowLightPositions[k];
        half4 color = _GothicShadowLightColors[k];
        float3 lightVector = positionAndAttenuation.xyz - worldPos;
        float distanceSqr = max(dot(lightVector, lightVector), HALF_MIN);
        half3 lightDirection = half3(lightVector * rsqrt(distanceSqr));
        half attenuation = isStationaryFalloff
            ? StationaryLightFalloff(distanceSqr, positionAndAttenuation.w)
            : CustomDistanceAttenuation(distanceSqr, positionAndAttenuation.w) *
              saturate(dot(lightDirection, normalWS));
        if (attenuation <= 0)
            continue;

        // URP reads its arrays with the index unchecked: never hand it a -1.
        int urpLightIndex = (int)_GothicShadowLightUrpIndices[k];
        int safeLightIndex = max(urpLightIndex, 0);
        half4 shadowParams = GetAdditionalLightShadowParams(safeLightIndex);
        // w: the light's first shadow slice, -1 = none (no place in the atlas, nothing in its range casts a shadow).
        bool hasShadow = urpLightIndex >= 0 && shadowParams.w >= 0;
        half shadow = 1;
        UNITY_BRANCH
        if (hasShadow)
            shadow = AdditionalLightRealtimeShadow(safeLightIndex, worldPos, lightDirection, shadowParams,
                GetAdditionalLightShadowSamplingData(safeLightIndex));
        else if (isOutdoorSurface && color.a > 0.5)
            shadow = 0;

        diffuse += color.rgb * attenuation * shadow * _PointLightIntensity;
    }
#endif
    return diffuse;
}

// The baked light of a sun-facing surface, darkened by the shadow at worldPos.
half3 GothicApplySunShadow(half3 bakedLight, half3 normalWS, float3 worldPos)
{
#if defined(GOTHIC_RECEIVE_SUN_SHADOWS)
    half facing = GothicSunFacing(normalWS);
    return bakedLight * lerp(1, GothicSunShadow(worldPos), facing);
#else
    return bakedLight;
#endif
}

#endif
