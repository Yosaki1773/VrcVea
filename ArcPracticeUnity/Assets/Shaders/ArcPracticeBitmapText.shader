Shader "ArcPractice/BitmapText"
{
    Properties
    {
        [PerRendererData] _MainTex ("Font Atlas", 2D) = "white" {}
        _Color ("Tint", Color) = (1, 1, 1, 1)
        _FaceColor ("Face Color", Color) = (1, 1, 1, 1)
        _OutlineColor ("Outline Color", Color) = (0.3137255, 0.2352941, 0.3529412, 1)
    }

    SubShader
    {
        Tags
        {
            "Queue" = "Transparent"
            "IgnoreProjector" = "True"
            "RenderType" = "Transparent"
            "RenderPipeline" = "UniversalPipeline"
        }

        Cull Off
        ZWrite Off
        ZTest [unity_GUIZTestMode]
        Blend One OneMinusSrcAlpha

        Pass
        {
            Name "ArcPracticeBitmapTextPass"

            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"

            TEXTURE2D(_MainTex);
            SAMPLER(sampler_MainTex);

            CBUFFER_START(UnityPerMaterial)
                float4 _MainTex_ST;
                half4 _Color;
                half4 _FaceColor;
                half4 _OutlineColor;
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
                half4 color : COLOR;
            };

            Varyings vert(Attributes IN)
            {
                Varyings OUT;
                OUT.positionHCS = TransformObjectToHClip(IN.positionOS.xyz);
                OUT.uv = TRANSFORM_TEX(IN.uv, _MainTex);
                OUT.color = IN.color * _Color;
                return OUT;
            }

            // Exact AffdataEdit TMPBitmapText.shader FreeType coverage decode:
            // R = stroked outline coverage, A = crisp interior glyph coverage.
            half4 frag(Varyings IN) : SV_Target
            {
                half4 coverage = SAMPLE_TEXTURE2D(_MainTex, sampler_MainTex, IN.uv);
                half4 face = IN.color * _FaceColor;
                half4 outline = _OutlineColor;
                outline.a *= IN.color.a;

                half4 col = lerp(outline, face, coverage.a);
                col.a *= max(coverage.r, coverage.a);
                clip(col.a - 0.001h);
                col.rgb *= col.a;
                return col;
            }
            ENDHLSL
        }
    }
}
