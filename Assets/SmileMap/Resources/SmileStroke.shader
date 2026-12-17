Shader "Smile/Water/Stroke"
{
    Properties
    {
        _Color ("Color", Color) = (0.63,0.82,0.84,0.8)
        _Alpha ("Alpha", Range(0,1)) = 0.8
        _Thickness ("Thickness", Range(0.05,0.6)) = 0.28
        _Noise ("Noise", Range(0,1)) = 0.55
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
            float _Thickness;
            float _Noise;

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
                float r = length(d) * 2.0;
                r += (ValueNoise(input.uv * 11.0 + _Time.y * 0.49) - 0.5) * 0.08;

                // Soft band hugging the outer edge of the quad.
                float edge = 1.0 - _Thickness * 0.5;
                float band = 1.0 - smoothstep(0.0, _Thickness, abs(r - edge));
                band *= 1.0 - smoothstep(0.93, 1.0, r);

                float n = ValueNoise(input.uv * 7.0) * 0.6
                        + ValueNoise(input.uv * 15.0 + 5.0) * 0.4;
                band = pow(saturate(band), 5.0) + 0.38 * (1.0 - smoothstep(0.0, 0.035, abs(r - 0.63)));
                band *= smoothstep(0.14, 0.71, n); 

                return float4(_Color.rgb, saturate(band) * _Color.a * _Alpha);
            }
            ENDHLSL
        }
    }
    Fallback Off
}
