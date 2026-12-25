Shader "ArcPractice/Track"
{
    Properties
    {
        _MainTex ("Texture", 2D) = "white" {}
        _Color ("Color", Color) = (1, 1, 1, 1)
        _Phase ("Phase", Float) = 0
        _TextureWidth ("TextureWidth", Float) = 1024
        _XStart ("XStart", Float) = 36
        _XEnd ("XEnd", Float) = 988
        _TrackLength ("TrackLength", Float) = 153.5
        _TrackRepeat ("TrackRepeat", Float) = 4.57142857
        _ScrollMode ("Scroll Track Mode (1=Road, 0=Static)", Float) = 0
    }
    SubShader
    {
        Tags
        {
            "RenderType" = "Transparent"
            "Queue" = "Transparent-100"
            "RenderPipeline" = "UniversalPipeline"
        }

        Pass
        {
            Name "ArcPracticeTrackPass"
            Blend One OneMinusSrcAlpha
            ZWrite Off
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
                float _Phase;
                float _TextureWidth;
                float _XStart;
                float _XEnd;
                float _TrackLength;
                float _TrackRepeat;
                float _ScrollMode;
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
                OUT.uv = IN.uv;
                OUT.color = IN.color * _Color;
                return OUT;
            }

            half4 frag(Varyings IN) : SV_Target
            {
                float2 p = IN.uv;
                half4 c;
                if (_ScrollMode > 0.5)
                {
                    p.x = lerp(_XStart / _TextureWidth, _XEnd / _TextureWidth, p.x);
                    p.y = p.y * (_TrackLength / _TrackRepeat) + _Phase;
                    c = SAMPLE_TEXTURE2D(_MainTex, sampler_MainTex, p);
                    c.a = 1.0h;
                }
                else
                {
                    c = SAMPLE_TEXTURE2D(_MainTex, sampler_MainTex, p);
                }
                c *= IN.color;
                c.a = saturate(c.a);
                c.rgb *= c.a;
                return c;
            }
            ENDHLSL
        }
    }
}
