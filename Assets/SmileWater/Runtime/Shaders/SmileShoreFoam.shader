Shader "Smile/Water/ShoreFoam"
{
    Properties
    {
        _Color ("Foam Color", Color) = (0.912,0.874,0.791,1)
        _Alpha ("Alpha", Range(0,1)) = 0.55
        _NoiseScale ("Noise Scale", Range(0.5,12)) = 3.5
        _Softness ("Softness", Range(0,1)) = 0.45
    }

    SubShader
    {
        Tags { "RenderPipeline"="HDRenderPipeline" "Queue"="Transparent+10" "RenderType"="Transparent" }

        Pass
        {
            Name "ForwardOnly"
            Tags { "LightMode"="ForwardOnly" }

            ZWrite Off
            ZTest LEqual
            Cull Off
            Blend SrcAlpha OneMinusSrcAlpha

            HLSLPROGRAM
            #pragma target 4.5
            #pragma only_renderers d3d11 d3d12 vulkan metal
            #pragma vertex Vert
            #pragma fragment Frag

            #include "Packages/com.unity.render-pipelines.core/ShaderLibrary/Common.hlsl"
            #include "Packages/com.unity.render-pipelines.high-definition/Runtime/ShaderLibrary/ShaderVariables.hlsl"
            #include "Packages/com.unity.render-pipelines.high-definition/Runtime/ShaderLibrary/ShaderVariablesFunctions.hlsl"

            float4 _Color;
            float _Alpha;
            float _NoiseScale;
            float _Softness;

            struct Attributes
            {
                float3 positionOS : POSITION;
                float2 uv : TEXCOORD0;
            };

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float2 uv : TEXCOORD0;
            };

            Varyings Vert(Attributes input)
            {
                Varyings output;
                float3 positionWS = TransformObjectToWorld(input.positionOS);
                output.positionCS = TransformWorldToHClip(positionWS);
                output.uv = input.uv;
                return output;
            }

            float Hash21(float2 p)
            {
                p = frac(p * float2(123.34, 456.21));
                p += dot(p, p + 45.32);
                return frac(p.x * p.y);
            }

            float ValueNoise(float2 p)
            {
                float2 i = floor(p);
                float2 f = frac(p);
                f = f * f * (3.0 - 2.0 * f);
                float a = Hash21(i);
                float b = Hash21(i + float2(1.0, 0.0));
                float c = Hash21(i + float2(0.0, 1.0));
                float d = Hash21(i + float2(1.0, 1.0));
                return lerp(lerp(a, b, f.x), lerp(c, d, f.x), f.y);
            }

            float4 Frag(Varyings input) : SV_Target
            {
                float2 d = input.uv - 0.5;
                float radial = 1.0 - smoothstep(0.3, 1.0, length(d) * 2.0);

                float n = ValueNoise(input.uv * _NoiseScale) * 0.55
                        + ValueNoise(input.uv * _NoiseScale * 2.3 + 11.7) * 0.30
                        + ValueNoise(input.uv * _NoiseScale * 4.9 + 37.1) * 0.15;

                float foam = radial * smoothstep(0.34, 0.72, n);
                foam = pow(foam, lerp(1.8, 0.8, _Softness));

                return float4(_Color.rgb, foam * _Color.a * _Alpha);
            }
            ENDHLSL
        }
    }
    Fallback Off
}
