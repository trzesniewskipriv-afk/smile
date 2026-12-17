// Falling water made of 3D strands (built by SmileWaterfallBuilder).
// Everything that decides how the water looks comes from the strand simulation:
//   uv0.x  position across the fall (m), uv0.y  flight time since the lip (s)
//   uv1    seed, speed (m/s), half width (m), half depth (m)
//   uv2    xyz offset of this vertex from the strand's centre line (object space), w 0 on the centre line / 1 at the side edges
//   uv3    xyz lateral axis of the strand, w sky visibility behind the strand (cliff side)
//   uv4    sine of the rock horizon towards 0°, 45°, 90°, 135° (world azimuth from +X towards +Z)
//   uv5    sine of the rock horizon towards 180°, 225°, 270°, 315°
//   color  r aeration, g breakup, b sky visibility in front, a fade at the strand ends
// Patterns are written in "launch time" (time - flight time), so a ripple born at the lip rides
// down with the water and stretches as gravity speeds it up. Foam is never painted on: it is the
// aeration the simulation produced, shown wherever the water broke up, sheared or hit rock.
Shader "Smile/Water/FallingWater"
{
    Properties
    {
        // The river's own optics (HDRP Water Surface values, copied from the river), so the fall is the same water.
        _RefractionColor ("River refraction colour", Vector) = (0.15, 0.535, 0.875, 0)
        _ScatteringColor ("River scattering colour", Vector) = (0.012, 0.093, 0.47, 0)
        _AbsorptionDistance ("River absorption distance (m)", Float) = 9.4
        _AmbientScattering ("River ambient scattering", Range(0, 1)) = 0.25
        _ApparentDepth ("Apparent depth of the falling water (m)", Range(0, 10)) = 4
        _ScatterGain ("Water colour brightness", Range(0, 8)) = 1
        _FoamAlbedo ("Aerated water albedo", Color) = (0.82, 0.88, 0.92, 1)
        _Roughness ("Surface roughness", Range(0.02, 0.6)) = 0.09
        _Refraction ("Refraction strength", Range(0, 3)) = 1
        _Pulse ("Thickness pulses", Range(0, 1)) = 0.5
        _Holes ("Breakup holes", Range(0, 1.5)) = 1
        _FoamResponse ("Aeration response", Range(0, 2)) = 1
        _Sway ("Sway (m)", Range(0, 1)) = 0.22
        _FallFront ("Fall front direction (world, set by the builder)", Vector) = (0, 0, 1, 0)
        // 0 off, 1 sky reflection, 2 sky ambient, 3 exposure, 4 aeration, 5 breakup, 6 sky visibility, 7 alpha factors, 8 sun visibility
        [IntRange] _DebugView ("Debug view (0 = off)", Range(0, 8)) = 0
    }
    SubShader
    {
        Tags { "RenderPipeline"="HDRenderPipeline" "Queue"="Transparent+5" "RenderType"="Transparent" }
        Pass
        {
            Name "ForwardOnly"
            Tags { "LightMode"="ForwardOnly" }
            Blend SrcAlpha OneMinusSrcAlpha
            ZWrite On
            ZTest LEqual
            Cull Back
            HLSLPROGRAM
            #pragma target 4.5
            #pragma vertex Vert
            #pragma fragment Frag
            #include "Packages/com.unity.render-pipelines.core/ShaderLibrary/Common.hlsl"
            #include "Packages/com.unity.render-pipelines.high-definition/Runtime/ShaderLibrary/ShaderVariables.hlsl"
            #include "Packages/com.unity.render-pipelines.high-definition/Runtime/ShaderLibrary/ShaderVariablesFunctions.hlsl"
            #include "Packages/com.unity.render-pipelines.high-definition/Runtime/Sky/SkyUtils.hlsl"

            CBUFFER_START(UnityPerMaterial)
            float4 _RefractionColor, _ScatteringColor, _FoamAlbedo, _FallFront;
            float _AbsorptionDistance, _AmbientScattering, _ApparentDepth, _ScatterGain;
            float _Roughness, _Refraction, _Pulse, _Holes, _FoamResponse, _Sway, _DebugView;
            CBUFFER_END

            float4 _SmileSunDirection;   // xyz towards the sun, w = 1 while a sun is found
            float4 _SmileSunColor;       // rgb sun illuminance (lux, linear colour)

            struct Attributes
            {
                float3 pos : POSITION;
                float3 normal : NORMAL;
                float4 tangent : TANGENT;
                float2 uv0 : TEXCOORD0;
                float4 uv1 : TEXCOORD1;
                float4 uv2 : TEXCOORD2;
                float4 uv3 : TEXCOORD3;
                float4 uv4 : TEXCOORD4;
                float4 uv5 : TEXCOORD5;
                float4 color : COLOR;
            };

            struct Varyings
            {
                float4 pos : SV_POSITION;
                float3 rws : TEXCOORD0;
                float3 normal : TEXCOORD1;
                float3 flow : TEXCOORD2;
                float3 lateral : TEXCOORD3;
                float2 uv : TEXCOORD4;
                float4 data : TEXCOORD5;
                float4 color : TEXCOORD6;
                float4 misc : TEXCOORD7;   // x sky behind, y edge (0 centre, 1 side edge), z sun visibility
            };

            float Hash(float2 p)
            {
                float3 a = frac(p.xyx * float3(0.1031, 0.1030, 0.0973));
                a += dot(a, a.yzx + 33.33);
                return frac((a.x + a.y) * a.z);
            }

            float Noise(float2 p)
            {
                float2 i = floor(p), f = frac(p);
                f = f * f * (3.0 - 2.0 * f);
                return lerp(lerp(Hash(i), Hash(i + float2(1, 0)), f.x),
                            lerp(Hash(i + float2(0, 1)), Hash(i + 1.0), f.x), f.y);
            }

            float3 SunDirection()
            {
                return normalize(_SmileSunDirection.xyz + float3(0, 1e-4, 0));
            }

            // How much of the sun this vertex sees past the cliff and the rocks (baked horizon, any sun position).
            float SunVisibility(float4 h0, float4 h1)
            {
                float3 L = SunDirection();
                float a = frac(atan2(L.z, L.x) / (2.0 * PI) + 1.0) * 8.0;
                float h[8] = { h0.x, h0.y, h0.z, h0.w, h1.x, h1.y, h1.z, h1.w };
                uint i0 = (uint)a % 8u;
                uint i1 = (i0 + 1u) % 8u;
                float horizon = lerp(h[i0], h[i1], frac(a));
                return saturate((L.y - horizon) / 0.06 + 0.5);
            }

            Varyings Vert(Attributes i)
            {
                Varyings o;
                float tau = i.uv0.y;
                float launch = _Time.y - tau;
                float seed = i.uv1.x;
                // Varicose (Rayleigh-Plateau) swelling: bulges are born at the lip and grow as the strand thins.
                float grow = saturate(tau * 0.55) * _Pulse;
                float pulse = Noise(float2(seed * 37.0, launch * 2.1)) * 2.0 - 1.0;
                float3 centre = i.pos - i.uv2.xyz;
                float3 p = centre + i.uv2.xyz * (1.0 + pulse * grow * 0.55);
                // The whole strand flaps a little across the fall, more the longer it has flown.
                float sway = (Noise(float2(seed * 13.0 + 5.0, launch * 0.8)) - 0.5) * _Sway * saturate(tau * 0.7);
                p += i.uv3.xyz * sway;
                float3 rws = TransformObjectToWorld(p);
                o.pos = TransformWorldToHClip(rws);
                o.rws = rws;
                o.normal = TransformObjectToWorldNormal(i.normal);
                o.flow = TransformObjectToWorldDir(i.tangent.xyz);
                o.lateral = TransformObjectToWorldDir(i.uv3.xyz);
                o.uv = i.uv0;
                o.data = i.uv1;
                o.color = i.color;
                o.misc = float4(i.uv3.w, i.uv2.w, SunVisibility(i.uv4, i.uv5), 0);
                return o;
            }

            float3 Sky(float3 dir, float lod)
            {
                return SampleSkyTexture(dir, lod, 0).rgb;
            }

            float GGX(float NdotH, float a2)
            {
                float d = NdotH * NdotH * (a2 - 1.0) + 1.0;
                return a2 / (PI * d * d + 1e-6);
            }

            float4 Frag(Varyings i) : SV_Target
            {
                float tau = i.uv.y;
                float launch = _Time.y - tau;
                float seed = i.data.x;
                float halfW = max(i.data.z, 0.02);
                float halfD = max(i.data.w, 0.004);
                float aer = saturate(i.color.r * _FoamResponse);
                float brk = i.color.g;
                float fade = i.color.a;
                float across = i.uv.x;
                float backSky = i.misc.x;
                float edge = i.misc.y;
                float sunVis = i.misc.z;

                // 1) Breakup: holes open in the sheet and travel down with it.
                float h = Noise(float2(across * 1.3 + seed * 91.0, launch * 2.2 + seed * 7.0)) * 0.6
                        + Noise(float2(across * 4.1, launch * 6.3 + seed * 3.0)) * 0.4;
                float threshold = brk * 0.64 * _Holes;
                float coverage = smoothstep(threshold - 0.015, threshold + 0.06, h);
                // Torn edges are where air is dragged into the water.
                float torn = brk * (1.0 - smoothstep(threshold, threshold + 0.16, h));

                // 2) Streaks along the flow (launch time maps onto speed, so they stretch by themselves).
                float2 sp = float2(across * 7.0, launch * 6.0 + seed * 3.0);
                float s0 = Noise(sp);
                float sx = Noise(sp + float2(0.3, 0.0));
                float sy = Noise(sp + float2(0.0, 0.3));
                float2 grad = float2(sx - s0, sy - s0) / 0.3;

                float3 N = normalize(i.normal);
                float3 T = normalize(i.flow - N * dot(i.flow, N));
                float3 B = cross(N, T);
                float bump = 0.16 + 0.3 * brk;
                N = normalize(N - (B * grad.x + T * grad.y * 0.25) * bump);

                float3 V = GetWorldSpaceNormalizeViewDir(i.rws);
                float NdotV = saturate(dot(N, V)) + 1e-3;

                // 3) Path length through the sheet (thickness seen at this angle). The colour is the river's:
                //    HDRP's absorption (refraction colour over the absorption distance), seen through the depth
                //    the river shows, so the falling water keeps the colour of the river it comes from.
                float chord = min(2.0 * halfD / max(NdotV, 0.2), 2.0 * halfW) * (0.75 + 0.5 * s0);
                float3 sigma = (3.912 / max(_AbsorptionDistance, 0.1)) * (1.0 - saturate(_RefractionColor.rgb));
                float3 transmit = exp(-sigma * _ApparentDepth * (0.5 + saturate(chord / 0.25)));

                // 4) Refraction: what is behind, bent by the water surface.
                float2 screenUV = i.pos.xy * _ScreenSize.zw;
                float3 nView = mul((float3x3)UNITY_MATRIX_V, N);
                float2 refrUV = clamp(screenUV - nView.xy * (0.012 + chord * 0.08) * _Refraction, 0.001, 0.999);
                float sceneAtRefr = LinearEyeDepth(SampleCameraDepth(refrUV), _ZBufferParams);
                if (sceneAtRefr < i.pos.w) refrUV = screenUV;
                float3 behind = SampleCameraColor(refrUV, 0);

                // 5) Light. HDRP renders pre-exposed, so physical light needs the exposure multiplier.
                float exposure = GetCurrentExposureMultiplier();
                float3 L = SunDirection();
                float sunUp = _SmileSunDirection.w * saturate(L.y * 8.0 + 0.4);
                float3 sun = _SmileSunColor.rgb * sunUp * sunVis * exposure;
                float3 front = _FallFront.xyz;
                float3 R = reflect(-V, N);
                float skyVisR = lerp(backSky, i.color.b, saturate(dot(R, front) * 0.5 + 0.5));
                float skyVisN = lerp(backSky, i.color.b, saturate(dot(N, front) * 0.5 + 0.5));
                float rough = lerp(_Roughness, 0.35, brk * 0.6);
                // The Indirect Lighting Controller multipliers keep the water as bright as the HDRP rocks around it.
                float3 skyRefl = Sky(R, rough * 6.0) * exposure * skyVisR * _ReflectionLightingMultiplier;
                float3 skyAmb = Sky(normalize(N + float3(0, 0.6, 0)), 6.0) * exposure * skyVisN * _IndirectDiffuseLightingMultiplier;

                float fresnel = 0.02 + 0.98 * pow(1.0 - NdotV, 5.0);
                float3 H = normalize(L + V);
                float NdotL = saturate(dot(N, L));
                float a2 = max(rough * rough, 0.0025);
                a2 *= a2;
                float spec = min(GGX(saturate(dot(N, H)), a2) * 0.25 * fresnel / max(NdotV, 0.05), 40.0);
                float3 sunSpec = sun * spec * NdotL;

                // Light scattered inside the water towards the eye (the river's scattering colour); the absorption
                // blends between it and what is seen through the water, as on the river surface.
                float backlit = pow(saturate(dot(-V, L)), 4.0);
                float3 scatter = _ScatteringColor.rgb * _ScatterGain
                               * (skyAmb * _AmbientScattering + sun * (0.25 + 0.75 * backlit) * 0.06 / PI);

                float3 clearSurface = skyRefl * fresnel + sunSpec;
                float3 through = (behind * transmit + scatter * (1.0 - transmit)) * (1.0 - fresnel);

                // 6) Aerated (white) water: a bubbly, translucent mass lit from all sides. It comes in streaks that
                //    ride down with the water; the share of white follows the simulated aeration.
                float fp = Noise(float2(across * 5.0 + seed * 17.0, launch * 7.0)) * 0.6
                         + Noise(float2(across * 14.0, launch * 19.0 + seed * 5.0)) * 0.4;
                float foam = smoothstep(1.0 - aer * 0.9, 1.12 - aer * 0.9, fp);
                foam = saturate(foam + torn * 0.85);
                float wrap = saturate((dot(N, L) + 0.45) / 1.45);
                float3 white = _FoamAlbedo.rgb * (skyAmb + sun * (wrap + 0.5 * backlit) / PI)
                             + sunSpec * 0.3;

                float3 lit = lerp(clearSurface, white, foam);
                float3 colour = through * (1.0 - foam) + lit;

                // 7) Soft contact where the strand dives into the lake or slides on rock.
                float sceneHere = LinearEyeDepth(LoadCameraDepth(uint2(i.pos.xy)), _ZBufferParams);
                float soft = saturate((sceneHere - i.pos.w) * 3.0);
                // Side edges cross-fade with the neighbouring strands, so together they read as one sheet.
                float edgeAlpha = 1.0 - smoothstep(0.55, 1.0, edge);
                float alpha = coverage * fade * soft * edgeAlpha;
                if (_DebugView > 0.5)
                {
                    float3 d = _DebugView < 1.5 ? skyRefl
                             : _DebugView < 2.5 ? skyAmb
                             : _DebugView < 3.5 ? exposure * 1000.0
                             : _DebugView < 4.5 ? aer
                             : _DebugView < 5.5 ? brk
                             : _DebugView < 6.5 ? float3(i.color.b, backSky, 0)
                             : _DebugView < 7.5 ? float3(coverage, fade, soft * edgeAlpha)
                             : sunVis.xxx;
                    return float4(d, 1);
                }
                clip(alpha - 0.02);
                return float4(colour, alpha);
            }
            ENDHLSL
        }
    }
}
