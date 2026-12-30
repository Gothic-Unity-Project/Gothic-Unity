Shader "Lit/AlphaToCoverage"
{
    Properties
    {
        _MainTex("Texture", 2DArray) = "" {}
        _Cutoff ("Cutoff", Range(0,1)) = 0.7
        _MipScale ("Mip scale", Range(0,1)) = 0.25
        _DistanceFade("Distance to wide coverage", Float) = 10
        [HideInInspector]_StationaryLightCount("Stationary light count", Int) = 0
        [HideInInspector]_WindStrength("Wind strength", Float) = 0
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
            #pragma multi_compile_local _ _WIND
            #pragma multi_compile _ _MAIN_LIGHT_SHADOWS _MAIN_LIGHT_SHADOWS_CASCADE
            #pragma multi_compile_fragment _ _SHADOWS_SOFT _SHADOWS_SOFT_LOW _SHADOWS_SOFT_MEDIUM _SHADOWS_SOFT_HIGH
            #pragma multi_compile_fragment _ _SCREEN_SPACE_OCCLUSION
            #pragma multi_compile _ _ADDITIONAL_LIGHT_SHADOWS

            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Lighting.hlsl"

            CBUFFER_START(UnityPerMaterial)
                float4 _MainTex_TexelSize;
                half _Cutoff;
                half _MipScale;
                float _DistanceFade;
                int _StationaryLightCount;
                float4x4 _StationaryLightIndices;
                float _WindStrength;
            CBUFFER_END

            #include "GothicWind.hlsl"
            #include "GothicAlphaToCoverageForward.hlsl"

            half4 frag(GothicAlphaToCoverageVaryings i) : SV_Target
            {
                return GothicAlphaToCoverageShade(i, 1);
            }
            ENDHLSL
        }

        Pass
        {
            Name "ShadowCaster"
            Tags { "LightMode" = "ShadowCaster" }
            ZWrite On
            ZTest LEqual
            ColorMask 0
            AlphaToMask Off
            // Gothic's polygons are one-sided: a wall facing away from the light still casts its shadow.
            Cull Off

            HLSLPROGRAM
            #pragma vertex GothicShadowVert
            #pragma fragment GothicShadowFrag
            #pragma multi_compile_instancing
            #pragma multi_compile_local _ _WIND
            #pragma multi_compile_vertex _ _CASTING_PUNCTUAL_LIGHT_SHADOW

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
                float _WindStrength;
            CBUFFER_END

            #define GOTHIC_SHADOW_ALPHA_CLIP
            #include "GothicIncludes.hlsl"
            #include "GothicWind.hlsl"
            #include "GothicShadowCaster.hlsl"
            ENDHLSL
        }
        Pass
        {
            Name "DepthOnly"
            Tags { "LightMode" = "DepthOnly" }
            ZWrite On
            ZTest LEqual
            ColorMask R
            AlphaToMask Off

            HLSLPROGRAM
            #pragma vertex GothicDepthVert
            #pragma fragment GothicDepthFrag
            #pragma multi_compile_instancing
            #pragma multi_compile_local _ _WIND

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
                float _WindStrength;
            CBUFFER_END

            #define GOTHIC_SHADOW_ALPHA_CLIP
            #include "GothicIncludes.hlsl"
            #include "GothicWind.hlsl"
            #include "GothicDepthPasses.hlsl"
            ENDHLSL
        }
        Pass
        {
            Name "DepthNormals"
            Tags { "LightMode" = "DepthNormals" }
            ZWrite On
            ZTest LEqual
            AlphaToMask Off

            HLSLPROGRAM
            #pragma vertex GothicDepthVert
            #pragma fragment GothicDepthNormalsFrag
            #pragma multi_compile_instancing
            #pragma multi_compile_local _ _WIND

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
                float _WindStrength;
            CBUFFER_END

            #define GOTHIC_SHADOW_ALPHA_CLIP
            #include "GothicIncludes.hlsl"
            #include "GothicWind.hlsl"
            #include "GothicDepthPasses.hlsl"
            ENDHLSL
        }
    }
}
