Shader "Smile/Water/SmileWaterSurface"
{
    Properties
    {
        _ShallowColor ("Shallow Color", Color) = (0.208,0.373,0.441,0.784)
        _DepthColor ("Deep Color", Color) = (0.16,0.281,0.382,1)
        _BlendColor ("Blend Color", Color) = (0.36,1,0.867,0.22)
        _FoamColor ("Foam Color", Color) = (0.912,0.874,0.791,1)
        _ReflectionColor ("Reflection Color", Color) = (1,1,1,0.376)
        _SpecularColor ("Specular Color", Color) = (0.063,0.326,0.375,0.161)
        _SSSColor ("SubSurface Color", Color) = (0,0.324,0.015,0.239)
        _SkyColor ("Reflection Sky Color", Color) = (0.6,0.75,0.9,1)

        _NormalTexS ("Shallow Wave Normal", 2D) = "bump" {}
        _NormalTexD ("Deep Wave Normal", 2D) = "bump" {}
        _NormalTexR ("Rolling Wave Normal", 2D) = "bump" {}
        _FoamTex ("Foam Texture", 2D) = "white" {}

        _NormalStrength ("Normal Strength", Range(0,1)) = 1
        _RefractStrength ("Refraction Strength", Range(0,1)) = 0.5
        _DepthFade ("Depth Fade", Float) = 12.8936
        _ShallowFade ("Shallow Fade", Float) = 45.6943
        _EdgeFade ("Edge Fade", Float) = 73.36
        _EdgeFoamFade ("Edge Foam Fade", Float) = 105.164955
        _OverallTransparency ("Overall Transparency", Range(0,1)) = 1
        _OverallBrightness ("Overall Brightness", Float) = 1
        _FoamScale ("Foam Scale", Float) = 1
        _WaveScale ("Wave Scale", Float) = 0.2
        _WaveSpeed ("Wave Speed", Float) = 0.02
        _SunDirection ("Sun Direction", Vector) = (0.3,0.8,0.5,0)

        _Tessellation ("Tessellation", Range(1,32)) = 4
        _TessMin ("Tessellation Min Distance", Float) = 10
        _TessMax ("Tessellation Max Distance", Float) = 60
        _WaveHeight ("Wave Height", Float) = 0.15
    }

    SubShader
    {
        Tags { "RenderPipeline"="HDRenderPipeline" "Queue"="Transparent" "RenderType"="Transparent" }

        Pass
        {
            Name "ForwardOnly"
            Tags { "LightMode"="ForwardOnly" }

            Cull Off
            ZWrite Off
            Blend SrcAlpha OneMinusSrcAlpha

            HLSLPROGRAM
            #pragma target 5.0
            #pragma only_renderers d3d11 d3d12 vulkan metal
            #pragma require tessellation
            #pragma vertex Vert
            #pragma hull Hull
            #pragma domain Domain
            #pragma fragment Frag

            #include "Packages/com.unity.render-pipelines.core/ShaderLibrary/Common.hlsl"
            #include "Packages/com.unity.render-pipelines.high-definition/Runtime/ShaderLibrary/ShaderVariables.hlsl"
            #include "Packages/com.unity.render-pipelines.high-definition/Runtime/ShaderLibrary/ShaderVariablesFunctions.hlsl"

            TEXTURE2D(_NormalTexS);
            TEXTURE2D(_NormalTexD);
            TEXTURE2D(_NormalTexR);
            TEXTURE2D(_FoamTex);
            SAMPLER(sampler_NormalTexS);

            float4 _ShallowColor;
            float4 _DepthColor;
            float4 _BlendColor;
            float4 _FoamColor;
            float4 _ReflectionColor;
            float4 _SpecularColor;
            float4 _SSSColor;
            float4 _SkyColor;
            float _NormalStrength;
            float _RefractStrength;
            float _DepthFade;
            float _ShallowFade;
            float _EdgeFade;
            float _EdgeFoamFade;
            float _OverallTransparency;
            float _OverallBrightness;
            float _FoamScale;
            float _WaveScale;
            float _WaveSpeed;
            float4 _SunDirection;
            float _Tessellation;
            float _TessMin;
            float _TessMax;
            float _WaveHeight;

            TEXTURE2D(_SmileCausticsTex);
            SAMPLER(sampler_SmileCausticsTex);
            float4 _CausticTint;
            float _CausticStrength;
            float _CausticScale;
            float _CausticSpeed;
            float _SmileCausticsOn;

            struct Attributes
            {
                float3 positionOS : POSITION;
            };

            struct TessControlPoint
            {
                float3 positionOS : INTERNALTESSPOS;
            };

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float3 positionWS : TEXCOORD0;
                float eyeDepth : TEXCOORD1;
            };

            float SmileWaveHeight(float2 xz, float t)
            {
                float h = 0.0;
                h += sin(xz.x * 0.42 + t * 1.35) * 0.45;
                h += sin(xz.y * 0.31 - t * 1.10) * 0.30;
                h += sin((xz.x + xz.y) * 0.23 + t * 0.85) * 0.25;
                return h * _WaveHeight;
            }

            TessControlPoint Vert(Attributes input)
            {
                TessControlPoint output;
                output.positionOS = input.positionOS;
                return output;
            }

            struct TessellationFactors
            {
                float edge[3] : SV_TessFactor;
                float inside : SV_InsideTessFactor;
            };

            TessellationFactors PatchConstantFunction(InputPatch<TessControlPoint, 3> patch)
            {
                TessellationFactors f;
                float3 p0 = TransformObjectToWorld(patch[0].positionOS);
                float3 p1 = TransformObjectToWorld(patch[1].positionOS);
                float3 p2 = TransformObjectToWorld(patch[2].positionOS);
                float3 center = (p0 + p1 + p2) / 3.0;
                // HDRP world space is camera-relative, so the camera sits at the origin.
                float dist = length(center);
                float factor = clamp(1.0 - (dist - _TessMin) / max(_TessMax - _TessMin, 0.001), 0.0, 1.0) * _Tessellation;
                factor = max(factor, 1.0);
                f.edge[0] = factor;
                f.edge[1] = factor;
                f.edge[2] = factor;
                f.inside = factor;
                return f;
            }

            [domain("tri")]
            [partitioning("fractional_odd")]
            [outputtopology("triangle_cw")]
            [outputcontrolpoints(3)]
            [patchconstantfunc("PatchConstantFunction")]
            TessControlPoint Hull(InputPatch<TessControlPoint, 3> patch, uint id : SV_OutputControlPointID)
            {
                return patch[id];
            }

            [domain("tri")]
            Varyings Domain(TessellationFactors factors, OutputPatch<TessControlPoint, 3> patch, float3 bary : SV_DomainLocation)
            {
                Varyings output;
                float3 positionOS = patch[0].positionOS * bary.x + patch[1].positionOS * bary.y + patch[2].positionOS * bary.z;
                float3 positionWS = TransformObjectToWorld(positionOS);
                positionWS.y += SmileWaveHeight(positionWS.xz, _Time.y);
                output.positionCS = TransformWorldToHClip(positionWS);
                output.positionWS = positionWS;
                output.eyeDepth = output.positionCS.w;
                return output;
            }

            float3 SampleWaveNormal(TEXTURE2D_PARAM(tex, samp), float2 uv, float strength)
            {
                float4 nTex = SAMPLE_TEXTURE2D(tex, samp, uv);
                float3 n = UnpackNormalScale(nTex, 1.0);
                n.xy *= strength;
                return normalize(n);
            }

            float4 Frag(Varyings input) : SV_Target
            {
                float2 uv = input.positionWS.xz * _WaveScale;
                float2 flow = float2(1.0, 0.0) * _WaveSpeed * _Time.y;

                float3 nS = SampleWaveNormal(TEXTURE2D_ARGS(_NormalTexS, sampler_NormalTexS), uv + flow, _NormalStrength);
                float3 nD = SampleWaveNormal(TEXTURE2D_ARGS(_NormalTexS, sampler_NormalTexS), uv * 0.5 - flow * 0.25, _NormalStrength);
                float3 nR = SampleWaveNormal(TEXTURE2D_ARGS(_NormalTexS, sampler_NormalTexS), uv * 0.25 + flow * 0.125, _NormalStrength);
                float3 n = normalize(float3(nS.xy + nD.xy + nR.xy, nS.z * nD.z * nR.z));
                float3 N = normalize(float3(n.x, 1.0, n.y));

                float2 screenUV = input.positionCS.xy / _ScreenSize.xy;
                uint2 pixel = uint2(input.positionCS.xy);
                float sceneEye = LinearEyeDepth(LoadCameraDepth(pixel), _ZBufferParams);
                float depthDiff = saturate((sceneEye - input.eyeDepth) / 800.0);

                float2 refractUV = screenUV - n.xz * _RefractStrength * 0.05;
                float3 scene = SampleCameraColor(refractUV, 0).rgb;

                if (_SmileCausticsOn > 0.5)
                {
                    float2 causticUV = input.positionWS.xz * _CausticScale + _Time.y * _CausticSpeed;
                    float caustic = SAMPLE_TEXTURE2D(_SmileCausticsTex, sampler_SmileCausticsTex, causticUV).r;
                    float causticDepth = saturate((sceneEye - input.eyeDepth) * 2.0);
                    scene += _CausticTint.rgb * caustic * _CausticStrength * causticDepth;
                }

                float shallowMask = saturate(4.1 * _ShallowFade * depthDiff);
                float depthMask = saturate(4.1 * _DepthFade * depthDiff);
                float edgeDepth = saturate(lerp(1.0, -10.0, _EdgeFade * depthDiff));
                float edgeFoam = saturate(lerp(1.0, -10.0, _EdgeFoamFade * depthDiff));

                float3 col = scene;
                col = lerp(col, _ShallowColor.rgb, shallowMask * _ShallowColor.a);
                col = lerp(col, _DepthColor.rgb, depthMask * _DepthColor.a);
                col = lerp(col, col * _BlendColor.rgb * 2.0, _BlendColor.a);

                float3 V = normalize(GetWorldSpaceViewDir(input.positionWS));
                float3 L = normalize(_SunDirection.xyz);
                float NdotV = saturate(dot(N, V));
                float fresnel = pow(1.0 - NdotV, 5.0);

                col = lerp(col, _SkyColor.rgb * _ReflectionColor.rgb * 0.5, fresnel * _ReflectionColor.a);

                float sss = saturate(lerp(-5.0, 0.8, dot(V, -L))) * saturate(0.1 + N.y);
                col += _SSSColor.rgb * sss;

                float h = saturate(dot(N, normalize(L + V)));
                col += _SpecularColor.rgb * pow(h, 64.0) * _SpecularColor.a;

                float foamTex = SAMPLE_TEXTURE2D(_FoamTex, sampler_NormalTexS, uv * _FoamScale).r;
                float foam = saturate(edgeFoam * foamTex * _FoamColor.a);
                col = lerp(col, _FoamColor.rgb, foam);

                col *= _OverallBrightness;

                col = lerp(scene, col, _OverallTransparency);
                col = lerp(col, scene, edgeDepth);

                return float4(col, 1.0);
            }
            ENDHLSL
        }
    }
}
