Shader "Lit/AlphaToCoverage-Dynamic"
{
    Properties
    {
        _MainTex("Texture", 2DArray) = "" {}
        _Cutoff ("Cutoff", Range(0,1)) = 0.7
        _MipScale ("Mip scale", Range(0,1)) = 0.25
        _DistanceFade("Distance to wide coverage", Float) = 10
        [HideInInspector]_StationaryLightCount("Stationary light count", Int) = 0
        _FocusBrightness("FocusBrightness", Range(1, 100)) = 1
    }
    SubShader
    {
        Tags
        {
            "RenderType" = "TransparentCutout" "RenderPipeline" = "UniversalPipeline" "Queue" = "AlphaTest"
        }
        AlphaToMask On

        Pass
        {
            HLSLPROGRAM
            #pragma vertex GothicAlphaToCoverageVert
            #pragma fragment frag
            #pragma multi_compile_fog
            #pragma multi_compile_instancing
            #pragma multi_compile _ _MAIN_LIGHT_SHADOWS _MAIN_LIGHT_SHADOWS_CASCADE
            #pragma multi_compile_fragment _ _SHADOWS_SOFT _SHADOWS_SOFT_LOW _SHADOWS_SOFT_MEDIUM _SHADOWS_SOFT_HIGH
            #pragma multi_compile _ _ADDITIONAL_LIGHT_SHADOWS
            // No _SCREEN_SPACE_OCCLUSION: this shader has no DepthOnly/DepthNormals pass (AlphaTest queue, but not in
            // the depth prepass), the occlusion texture holds what is behind it. GothicGetOcclusion returns 1.
            // Swapped in at runtime (highlight, see-through): compiled at once in the editor instead of drawing the
            // cyan placeholder for the first frames. No effect on builds.
            #pragma editor_sync_compilation

            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Lighting.hlsl"

            CBUFFER_START(UnityPerMaterial)
                float4 _MainTex_TexelSize;
                half _Cutoff;
                half _MipScale;
                float _DistanceFade;
                int _StationaryLightCount;
                float4x4 _StationaryLightIndices;
                float _FocusBrightness;
            CBUFFER_END

            #include "GothicAlphaToCoverageForward.hlsl"

            half4 frag(GothicAlphaToCoverageVaryings i) : SV_Target
            {
                return GothicAlphaToCoverageShade(i, _FocusBrightness);
            }
            ENDHLSL
        }

        // Highlighted (hovered by the hand) or faded objects keep their shadow - the swap to this shader dropped it.
        Pass
        {
            Name "ShadowCaster"
            Tags { "LightMode" = "ShadowCaster" }
            ZWrite On
            ZTest LEqual
            ColorMask 0
            AlphaToMask Off
            Blend Off
            Cull Off

            HLSLPROGRAM
            #pragma vertex GothicShadowVert
            #pragma fragment GothicShadowFrag
            #pragma multi_compile_instancing
            #pragma multi_compile_vertex _ _CASTING_PUNCTUAL_LIGHT_SHADOW
            #pragma editor_sync_compilation

            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Lighting.hlsl"

            TEXTURE2D_ARRAY(_MainTex);
            SAMPLER(sampler_MainTex);

            CBUFFER_START(UnityPerMaterial)
                float4 _MainTex_TexelSize;
                half _Cutoff;
                half _MipScale;
                float _DistanceFade;
                int _StationaryLightCount;
                float4x4 _StationaryLightIndices;
                float _FocusBrightness;
            CBUFFER_END

            #define GOTHIC_SHADOW_ALPHA_CLIP
            #include "GothicIncludes.hlsl"
            #include "GothicShadowCaster.hlsl"
            ENDHLSL
        }
    }
}
