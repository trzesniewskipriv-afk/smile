Shader "Smile/Water/Cascade"
{
    Properties
    {
        _Impact ("Impact pool", Float) = 0
        _Density ("Aeration", Range(0,1)) = 0.85
    }
    SubShader
    {
        Tags { "RenderPipeline"="HDRenderPipeline" "Queue"="Transparent+6" "RenderType"="Transparent" }
        Pass
        {
            Name "ForwardOnly"
            Tags { "LightMode"="ForwardOnly" }
            Blend SrcAlpha OneMinusSrcAlpha
            ZWrite Off
            ZTest LEqual
            Cull Off
            HLSLPROGRAM
            #pragma target 4.5
            #pragma vertex Vert
            #pragma fragment Frag
            #include "Packages/com.unity.render-pipelines.core/ShaderLibrary/Common.hlsl"
            #include "Packages/com.unity.render-pipelines.high-definition/Runtime/ShaderLibrary/ShaderVariables.hlsl"
            #include "Packages/com.unity.render-pipelines.high-definition/Runtime/ShaderLibrary/ShaderVariablesFunctions.hlsl"
            CBUFFER_START(UnityPerMaterial)
            float _Impact, _Density;
            CBUFFER_END
            float _SmileCascadeNight;
            struct V { float4 pos : SV_POSITION; float2 uv : TEXCOORD0; float3 world : TEXCOORD1; };
            float Seed(float2 p)
            {
                float3 a = frac(p.xyx * float3(0.1031,0.1030,0.0973));
                a += dot(a,a.yzx + 33.33);
                return frac((a.x+a.y)*a.z);
            }
            float Field(float2 p)
            {
                float2 i = floor(p), f = frac(p);
                f = f*f*(3-2*f);
                return lerp(lerp(Seed(i),Seed(i+float2(1,0)),f.x),
                    lerp(Seed(i+float2(0,1)),Seed(i+1),f.x),f.y);
            }
            V Vert(float3 p : POSITION, float2 uv : TEXCOORD0)
            {
                V o;
                float3 w = TransformObjectToWorld(p);
                o.world = GetAbsolutePositionWS(w);
                o.uv = uv;
                if (_Impact < 0.5)
                {
                    float ripple = sin(uv.x*68 + uv.y*17 - _Time.y*6) + sin(uv.x*33 - uv.y*13 + _Time.y*4);
                    w.xz += float2(0.11,0.085)*ripple*uv.y;
                }
                else w.y += 0.038*sin(o.world.x*2.7 + o.world.z - _Time.y*3);
                o.pos = TransformWorldToHClip(w);
                return o;
            }
            float4 Frag(V i) : SV_Target
            {
                float2 uv = i.uv;
                float t = _Time.y;
                float edge = smoothstep(0,0.075,min(uv.x,1-uv.x));
                float a, bubbles;
                if (_Impact > 0.5)
                {
                    float2 p = uv * float2(34,11) - float2(0,t*1.6);
                    float swell = Field(p*0.7);
                    float lace = Field(p*3.1 + swell*2) * 0.6 + Field(p*8.3-t*0.56)*0.4;
                    float rimDistance = abs(uv.y-0.18 + (swell-0.5)*0.22);
                    bubbles = smoothstep(0.27,0.69,lace + 0.23 - rimDistance*0.59);
                    a = bubbles * edge * smoothstep(0,0.08,uv.y) * (1-smoothstep(0.22,0.85,rimDistance));
                }
                else
                {
                    // UV.y is flight time along a ballistic arc, not height.
                    float fall = uv.y*2.45-t;
                    float x = uv.x * 38;
                    float clump = Field(float2(x*0.42,fall*1.2));
                    float warp = (clump-0.5)*(0.6+uv.y);
                    float bands = Field(float2(x*2.6+warp,fall*3.7));
                    float threads = Field(float2(x*9.2+warp*3,fall*9.1));
                    float spray = Field(float2(x*14,fall*39));
                    float mass = 0.49*clump+0.25*bands+0.15*threads+0.11*spray;
                    bubbles = smoothstep(0.26,0.9,mass + uv.y*0.18);
                    float veil = lerp(0.12,0.84,smoothstep(0.65,0.89,_Density));
                    a = edge * lerp(veil,1.0,smoothstep(0.14+uv.y*0.13,0.55,mass)) * smoothstep(0,0.035,uv.y);
                }
                float3 col = lerp(float3(0.014,0.082,0.16),float3(0.59,0.74,0.85),bubbles);
                float d = LinearEyeDepth(LoadCameraDepth(uint2(i.pos.xy)),_ZBufferParams);
                float fade = saturate((d-i.pos.w)*3.2);
                return float4(col * lerp(0.82,0.055,_SmileCascadeNight), saturate(a * _Density * fade));
            }
            ENDHLSL
        }
    }
}
