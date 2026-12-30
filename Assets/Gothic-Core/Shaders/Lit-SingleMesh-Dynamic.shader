Shader "Lit/SingleMesh-Dynamic"
{
    Properties
    {
        _MainTex("Texture", 2D) = "white" {}
        _FocusBrightness("FocusBrightness", Range(1, 100)) = 1
        _Alpha("Alpha", Range(0,1)) = 1
        [HideInInspector]_Fatness("Fatness", Float) = 0
    }
    SubShader
    {
        Tags
        {
            "RenderType" = "Transparent"
            "RenderPipeline" = "UniversalPipeline"
            "Queue" = "Transparent"
        }

        Pass
        {
            Blend SrcAlpha OneMinusSrcAlpha

            HLSLPROGRAM
            #pragma vertex GothicSingleMeshVert
            #pragma fragment frag
            #pragma multi_compile_fog
            #pragma multi_compile_instancing
            #pragma multi_compile _ _MAIN_LIGHT_SHADOWS _MAIN_LIGHT_SHADOWS_CASCADE
            #pragma multi_compile_fragment _ _SHADOWS_SOFT _SHADOWS_SOFT_LOW _SHADOWS_SOFT_MEDIUM _SHADOWS_SOFT_HIGH
            #pragma multi_compile _ _ADDITIONAL_LIGHT_SHADOWS
            // No _SCREEN_SPACE_OCCLUSION: a transparent object isn't in the depth prepass, the occlusion texture holds
            // what is behind it. GothicGetOcclusion returns 1.
            // Swapped in at runtime (highlight, see-through): compiled at once in the editor instead of drawing the
            // cyan placeholder for the first frames. No effect on builds.
            #pragma editor_sync_compilation

            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Lighting.hlsl"

            CBUFFER_START(UnityPerMaterial)
                float4 _MainTex_ST;
                float _FocusBrightness;
                float _Alpha;
                float _Fatness;
            CBUFFER_END

            #include "GothicSingleMeshForward.hlsl"

            half4 frag(GothicSingleMeshVaryings i) : SV_Target
            {
                return GothicSingleMeshShade(i, _FocusBrightness, _Alpha);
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

            CBUFFER_START(UnityPerMaterial)
                float4 _MainTex_ST;
                float _FocusBrightness;
                float _Alpha;
                float _Fatness;
            CBUFFER_END

            #define GOTHIC_SHADOW_FATNESS
            #include "GothicIncludes.hlsl"
            #include "GothicShadowCaster.hlsl"
            ENDHLSL
        }
    }
}
