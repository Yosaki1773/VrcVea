Shader "ArcPractice/Arc"
{
    Properties
    {
        _MainTex ("Arc Body Texture", 2D) = "white" {}
        _Color ("Base Tint", Color) = (1, 1, 1, 1)
        _ClipAtJudgePlane ("Clip Z > 0", Float) = 1.0
        _ClipAbsZ90 ("Clip abs(worldZ) > 90", Float) = 1.0
    }
    SubShader
    {
        Tags
        {
            "RenderType" = "Transparent"
            "Queue" = "Transparent+20"
            "RenderPipeline" = "UniversalPipeline"
        }

        Pass
        {
            Name "ArcPracticeArcPass"
            Blend One OneMinusSrcAlpha
            ZWrite Off
            ZTest LEqual
            Cull Off

            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"

            TEXTURE2D(_MainTex);
            SAMPLER(sampler_MainTex);

            CBUFFER_START(UnityPerMaterial)
                float4 _MainTex_ST;
                half4 _Color;
                float _ClipAtJudgePlane;
                float _ClipAbsZ90;
            CBUFFER_END

            struct Attributes
            {
                float4 positionOS : POSITION;
                float2 uv : TEXCOORD0;
                half4 color : COLOR;
            };

            struct Varyings
            {
                float4 positionHCS : SV_POSITION;
                float2 uv : TEXCOORD0;
                float worldZ : TEXCOORD1;
                half4 color : COLOR;
            };

            Varyings vert(Attributes IN)
            {
                Varyings OUT;
                float3 posWS = TransformObjectToWorld(IN.positionOS.xyz);
                OUT.positionHCS = TransformWorldToHClip(posWS);
                OUT.uv = TRANSFORM_TEX(IN.uv, _MainTex);
                OUT.worldZ = posWS.z;
                OUT.color = IN.color * _Color;
                return OUT;
            }

            half4 frag(Varyings IN) : SV_Target
            {
                if (_ClipAtJudgePlane > 0.5 && IN.worldZ > 0.002) discard;
                if (_ClipAbsZ90 > 0.5) clip(90.0 - abs(IN.worldZ));

                // Exact AffdataEdit Arcade/Arc & NoteIndirect premultiplied Gamma blending
                half4 tex = SAMPLE_TEXTURE2D(_MainTex, sampler_MainTex, IN.uv);
                half4 col = tex * IN.color;
                col.a = saturate(col.a);
                col.rgb *= col.a;
                return col;
            }
            ENDHLSL
        }
    }
}
