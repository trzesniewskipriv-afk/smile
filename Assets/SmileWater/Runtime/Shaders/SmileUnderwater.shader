Shader "FullScreen/SmileUnderwater"
{
    Properties
    {
        _SmileUnderwaterColor ("Underwater Color (a = fog amount)", Color) = (0.008,0.11,0.43,0.72)
        _SmileFogDensity ("Fog Density", Float) = 0.04
        _CausticBoost ("Caustics On Surfaces", Range(0,8)) = 3
        _CausticDark ("Caustics In Dark Places", Range(0,0.5)) = 0.08
        _CausticSplit ("Caustic Rainbow Split (m)", Range(0,0.2)) = 0.012
        _ShaftStrength ("Sun Shafts", Range(0,4)) = 1.4
        _ShaftLength ("Sun Shaft March Length (m)", Range(5,120)) = 36
        _ShaftScale ("Sun Shaft Width (x caustic scale)", Range(0.05,1)) = 0.26
        _WallStrength ("Cave Wall Reflections", Range(0,3)) = 1
        _WallReach ("Cave Reflection Height (m)", Range(2,50)) = 18
    }

    HLSLINCLUDE

    #include "Packages/com.unity.render-pipelines.high-definition/Runtime/RenderPipeline/RenderPass/CustomPass/CustomPassCommon.hlsl"

    float4 _SmileUnderwaterColor;
    float _SmileFogDensity, _CausticBoost, _CausticDark, _CausticSplit;
    float _ShaftStrength, _ShaftLength, _ShaftScale, _WallStrength, _WallReach;
    float _SmileUWDebug;

    // Set per camera by SmileWaterUnderwaterPass.
    float4 _SmileUWSurface;    // surface y, caustic strength, direct sun, depth falloff
    float4 _SmileUWLightDir;   // xyz: refracted sunlight; w: sealed tunnel
    float4 _SmileUWLightColor;
    float4 _SmilePool;         // world-space pool center and influence radius
    float4 _SmileOpening;      // shaft center xz, radius, enabled

    TEXTURE2D(_SmileCausticsTex);
    SAMPLER(sampler_SmileCausticsTex);
    float4 _CausticTint;
    float _CausticStrength, _CausticScale, _CausticSpeed, _SmileCausticsOn;

    float Ripple(float2 uv, float lod)
    {
        return SAMPLE_TEXTURE2D_LOD(_SmileCausticsTex, sampler_SmileCausticsTex, uv, lod).r;
    }

    // The flipbook is stored in sRGB. Lift its fine, dim veins after sampling in linear space.
    float CausticAt(float2 plane, float scale, float lod)
    {
        float2 uv = plane * scale;
        float t = _Time.y * _CausticSpeed;
        float a = Ripple(uv + t * float2(0.48, 0.29), lod);
        float b = Ripple(float2(-uv.y, uv.x) * 0.73 + float2(0.37, 0.11) - t * float2(0.37, 0.53), lod);
        return max(0.0, sqrt(a + b * 0.62) - 0.13) + 0.5 * sqrt(a * b);
    }

    float3 RayToPixel(float2 uv, float depth)
    {
        float3 p = ComputeWorldSpacePosition(uv, depth, UNITY_MATRIX_I_VP);
        return p - GetCameraRelativePositionWS(_WorldSpaceCameraPos);
    }

    float3 RockNormal(float3 ray)
    {
        float3 n = cross(ddy(ray), ddx(ray));
        n *= rsqrt(max(dot(n, n), 1e-14));
        return dot(n, ray) < 0.0 ? n : -n;
    }

    // World-space projections keep the ripple pattern attached to sloping banks,
    // vertical rock and overhangs as the camera moves.
    float RockLight(float3 p, float3 n, float lod)
    {
        float3 w = n * n;
        w *= w;
        w /= max(1e-5, w.x + w.y + w.z);
        float scale = _CausticScale * 0.48;
        float2 sway = 0.21 * sin(p.y * float2(0.64, 0.45) + _Time.y * float2(0.65, 0.52));
        return w.x * CausticAt(p.zy * float2(1.0, 1.42) + sway, scale, lod)
             + w.y * CausticAt(p.xz + sway, scale, lod)
             + w.z * CausticAt(p.xy * float2(1.0, 1.42) - sway, scale, lod);
    }

    float3 ReflectedLight(float3 p, float3 n, float dist)
    {
        float h = p.y - _SmilePool.y;
        float radius = length(p.xz - _SmilePool.xz) / max(_SmilePool.w, 0.01);
        float weight = smoothstep(0.12, 0.78, h) * (1.0 - smoothstep(0.68, 1.0, radius));
        weight *= exp(-max(0.0, h) * 1.45 / _WallReach) * (1 - smoothstep(_WallReach, 2 * _WallReach, h));
        weight *= 1.0 - smoothstep(0.28, 0.92, n.y);
        weight *= 1.0 - smoothstep(75.0, 165.0, dist);
        if (weight <= 0.0) return 0;
        float lod = clamp(log2(max(dist * 0.023, 1.0)), 0.0, 3.0);
        float pattern = RockLight(p, n, lod);
        float3 blue = float3(0.17, 0.56, 1.0) * _SmileUWLightColor.rgb;
        return blue * _CausticTint.rgb * weight * _WallStrength * _CausticStrength * (0.014 + pattern * 0.52);
    }

    float2 SurfaceXZ(float3 p, float3 L, float surfaceY)
    {
        return p.xz - L.xz * (max(surfaceY - p.y, 0.0) / max(-L.y, 0.15));
    }

    // March only the submerged segment. Project each sample back along the
    // refracted sun ray. A cave's skylight clips the beam at the pool surface.
    float3 Sunlight(float3 V, float3 L, float path, float2 pix)
    {
        float alignment = saturate(dot(V, -L));
        float distanceToMarch = min(path, _ShaftLength);
        const int steps = 20;
        float ds = distanceToMarch / steps;
        float2 entry = SurfaceXZ(_WorldSpaceCameraPos, L, _SmileUWSurface.x);
        float2 slope = V.xz - L.xz * V.y / L.y;
        float scale = _CausticScale * _ShaftScale * 0.42;
        float lod = clamp(log2(max(1.0, length(slope) * ds * scale * 58.0)), 0.65, 3.2);
        // Screen-stable stratification breaks up fixed step bands without temporal flicker.
        float jitter = 0.25 + 0.5 * frac(52.9829189 * frac(dot(floor(pix), float2(0.06711056, 0.00583715))));
        float2 drift = _Time.y * _CausticSpeed * float2(0.12, -0.07);
        float integral = 0;
        [loop]
        for (int i = 0; i < steps; i++)
        {
            float t = (i + jitter) * ds;
            float2 hit = entry + slope * t;
            float below = max(0.0, _SmileUWSurface.x - _WorldSpaceCameraPos.y - V.y * t);
            float aperture = 1.0;
            if (_SmileOpening.w > 0.5)
            {
                float r = length(hit - _SmileOpening.xy) / max(_SmileOpening.z, 0.1);
                aperture = 1.0 - smoothstep(0.52, 1.42, r);
            }
            float2 uv = hit * scale + drift;
            float a = Ripple(uv, lod);
            float b = Ripple(uv.yx * float2(-0.49, 0.49) + 0.27 - drift, 1.5);
            float beam = smoothstep(0.018, 0.38, a + 0.28 * b) + 0.055 * aperture;
            integral += beam * aperture * exp(-below * 0.045 - t * 0.057);
        }
        float phase = 0.39 + 1.65 * pow(alignment, 5.0);
        return integral * ds * 0.071 * phase * _ShaftStrength * _SmileUWSurface.z *
               _SmileUWLightColor.rgb * float3(0.49, 0.72, 1.0);
    }

    float4 FullScreenPass(Varyings varyings) : SV_Target
    {
        UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(varyings);
        float2 pix = varyings.positionCS.xy;
        float2 uv = pix * _ScreenSize.zw;
        float3 color = CustomPassSampleCameraColor(uv, 0);
        float depth = CustomPassLoadCameraDepth(pix);
        float3 ray = RayToPixel(uv, depth);
        float3 p = ray + _WorldSpaceCameraPos;
        float3 N = RockNormal(ray);
        float dist = max(length(ray), 0.0001);
        float3 V = ray / dist;
        float surfaceY = _SmileUWSurface.x;
        float3 L = _SmileUWLightDir.xyz;
        float3 lightCol = _SmileUWLightColor.rgb;
        bool sealed = _SmileUWLightDir.w > 0.5;
        float below = surfaceY - p.y;
        float waterDepth = max(0.0, surfaceY - _WorldSpaceCameraPos.y);
        float path = min(dist, 150.0);
        if (!sealed && V.y > 0.001) path = min(path, waterDepth / V.y);

        // Absorb red and green preferentially, retaining highlights and local detail
        // in near-field objects. Redirect some of the green cast into blue light.
        float green = max(0.0, color.g - min(color.r, color.b));
        float immersion = 1.0 - exp(-0.46 * path);
        color += float3(0.0, -0.4, 0.38) * green * immersion;
        float3 transmission = exp(-path * _SmileFogDensity * float3(1.9, 1.48, 0.66));
        float3 haze = _SmileUnderwaterColor.rgb * _SmileUnderwaterColor.a * (0.19 + 0.81 * lightCol);
        haze *= sealed ? 0.4 : 0.55 + 0.45 * exp(-waterDepth * 0.046);
        color = color * transmission + haze * (1.0 - transmission);

        if (_SmileCausticsOn > 0.5 && depth != UNITY_RAW_FAR_CLIP_VALUE)
        {
            float lod = clamp(log2(max(dist * _CausticScale * 0.29, 1.0)), 0.0, 4.0);
            float3 c;
            float fade = 1.0;
            if (sealed)
            {
                c = RockLight(p, N, lod);
                fade = 0.48;
            }
            else
            {
                float2 xz = SurfaceXZ(p, L, surfaceY);
                float2 split = _CausticSplit * float2(1.0, 0.6);
                c.r = CausticAt(xz + split, _CausticScale, lod);
                c.g = CausticAt(xz, _CausticScale, lod);
                c.b = CausticAt(xz - split, _CausticScale, lod);
                fade = smoothstep(0.12, 0.58, below) * (0.24 + 0.76 * saturate(dot(N, -L)));
                fade *= exp(-max(0.0, below) * _SmileUWSurface.w);
                if (_SmilePool.w > 0.0 && below > 0.0)
                    c = lerp(c, RockLight(p, N, lod), 1.0 - abs(N.y));
            }
            float k = fade * exp(-dist * 0.055) * _SmileUWSurface.y * _CausticStrength;
            if (_SmileUWDebug > 1.5) return float4(c, 1);
            if (_SmileUWDebug > 0.5) return float4(k, _SmileUWSurface.y, lightCol.g, 1);
            color += c * float3(0.52, 0.79, 1.0) * lightCol * _CausticTint.rgb * k *
                     (_CausticDark + min(color, 0.5) * _CausticBoost);
            if (_SmilePool.w > 0.0 && below < 0.0)
                color += ReflectedLight(p, N, dist) * transmission;
        }

        if (_ShaftStrength > 0.0 && _SmileUWSurface.z > 0.0 && _SmileCausticsOn > 0.5)
            color += Sunlight(V, L, path, pix);
        return float4(color, 1);
    }

    float4 CaveAirPass(Varyings varyings) : SV_Target
    {
        UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(varyings);
        float2 pix = varyings.positionCS.xy;
        float depth = CustomPassLoadCameraDepth(pix);
        float3 ray = RayToPixel(pix * _ScreenSize.zw, depth);
        float3 N = RockNormal(ray);
        if (depth == UNITY_RAW_FAR_CLIP_VALUE || _SmileCausticsOn < 0.5) return 0;
        return float4(ReflectedLight(_WorldSpaceCameraPos + ray, N, length(ray)), 0);
    }
    ENDHLSL

    SubShader
    {
        ZWrite Off ZTest Always Cull Off
        Pass
        {
            Name "SmileUnderwater"
            Blend Off
            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment FullScreenPass
            ENDHLSL
        }
        Pass
        {
            Name "SmileCaveReflections"
            Blend One One
            ColorMask RGB
            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment CaveAirPass
            ENDHLSL
        }
    }
    Fallback Off
}
