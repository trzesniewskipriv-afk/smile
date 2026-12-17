Shader "Hidden/SmileWeather/Wet"
{
    // Drawn by SmileWeatherWetPass (HDRP custom pass, after the solid world is lit, before sky and fog).
    // One fullscreen draw that makes what the rain reached look wet:
    //   - darker (wet stone, wood and soil soak up light)
    //   - a sheen of sky light, strongest at flat angles
    //   - puddles on flat ground that mirror the sky, with rain rings while it rains
    // Blend is "shine + picture * darkening", so nothing is copied and nothing is read back.
    Properties
    {
    }

    HLSLINCLUDE

    #pragma target 4.5
    #pragma only_renderers d3d11 playstation xboxone xboxseries vulkan metal switch switch2

    #include "Packages/com.unity.render-pipelines.high-definition/Runtime/RenderPipeline/RenderPass/CustomPass/CustomPassCommon.hlsl"
    #include "Packages/com.unity.render-pipelines.high-definition/Runtime/Material/NormalBuffer.hlsl"
    #include "SmileWeatherCommon.hlsl"

    float4 _SmileWetParams;      // x darkening, y shine, z puddle amount, w time (s)

    // Rain rings: every cell of a grid gets one ring that grows and fades, each on its own beat.
    // Returns how much the water surface tilts (x, z).
    float2 RainRings(float2 worldXZ, float cellsPerMetre, float time, float rain, float seed)
    {
        float2 p = worldXZ * cellsPerMetre + seed * 17.3;
        float2 cell = floor(p);
        float2 f = frac(p);
        float r1 = SmileHash(cell + seed);
        float r2 = SmileHash(cell + 31.0 + seed);
        float r3 = SmileHash(cell + 67.0 + seed);
        // Light rain: only some cells have a drop.
        if (r3 > rain * 1.2)
            return 0.0;

        float2 centre = 0.5 + (float2(r1, r2) - 0.5) * 0.4;
        float beat = frac(time * (0.9 + r1 * 0.5) + r2);
        float2 d = f - centre;
        float dist = length(d);
        float radius = beat * 0.3;
        float ring = sin((dist - radius) * 70.0) * smoothstep(0.045, 0.0, abs(dist - radius));
        ring *= (1.0 - beat) * (1.0 - beat);
        return d / max(dist, 0.0001) * ring;
    }

    float4 WetFrag(Varyings varyings) : SV_Target
    {
        float depth = LoadCameraDepth(varyings.positionCS.xy);
        if (depth == UNITY_RAW_FAR_CLIP_VALUE)
            return float4(0.0, 0.0, 0.0, 1.0);      // sky: untouched

        PositionInputs posInput = GetPositionInput(varyings.positionCS.xy, _ScreenSize.zw, depth, UNITY_MATRIX_I_VP, UNITY_MATRIX_V);
        float3 world = GetAbsolutePositionWS(posInput.positionWS);
        float3 V = GetWorldSpaceNormalizeViewDir(posInput.positionWS);
        float dist = length(posInput.positionWS);

        NormalData normalData;
        DecodeFromNormalBuffer(posInput.positionSS, normalData);
        float3 N = normalData.normalWS;

        // ---- did the rain reach this spot? ----------------------------------------------------------
        // Inside the map: only what lies at (or just under) the highest surface of its cell is in the rain.
        // Outside the map (far away): assume open sky.
        float2 fromCamera = abs(posInput.positionWS.xz);
        float inMap = 1.0 - smoothstep(_SmileWeatherCoverParams.y * 0.8, _SmileWeatherCoverParams.y * 0.95, max(fromCamera.x, fromCamera.y));
        inMap *= _SmileWeatherCoverParams.z;
        float open = saturate((world.y - SmileCoverHeight(world.xz) + 0.75) / 0.35);
        open = lerp(1.0, open, inMap);

        // Rain comes from above: undersides stay dry, walls get less than floors.
        float facing = saturate(N.y * 0.7 + 0.65);
        float wet = _SmileWeather.y * open * facing;
        if (wet <= 0.002)
            return float4(0.0, 0.0, 0.0, 1.0);

        // ---- puddles --------------------------------------------------------------------------------
        float nearFade = 1.0 - smoothstep(60.0, 110.0, dist);
        float level = smoothstep(0.9, 0.985, N.y);
        float soaked = saturate(_SmileWeather.y * 1.6 - 0.35);
        float amount = _SmileWetParams.z * soaked;
        float pattern = SmileNoise(world.xz * 0.19) * 0.65 + SmileNoise(world.xz * 0.53 + 11.0) * 0.35;
        float puddle = level * open * smoothstep(1.0 - amount, 1.0 - amount + 0.1, pattern) * nearFade;

        // ---- surface the sky is mirrored in ---------------------------------------------------------
        float3 mirrorN = N;
        if (puddle > 0.001)
        {
            float2 tilt = 0.0;
            float rain = _SmileWeather.x;
            if (rain > 0.01 && dist < 45.0)
            {
                float t = _SmileWetParams.w;
                tilt = RainRings(world.xz, 2.6, t, rain, 0.0) + RainRings(world.xz, 3.7, t * 1.13, rain, 5.0);
                tilt *= (1.0 - smoothstep(25.0, 45.0, dist)) * 0.35;
            }
            float3 water = normalize(float3(tilt.x, 1.0, tilt.y));
            mirrorN = normalize(lerp(N, water, puddle));
        }

        float NdotV = saturate(dot(mirrorN, V));
        float fresnel = pow(1.0 - NdotV, 5.0);
        // Open water mirrors the sky like water does. Merely wet surfaces only get a gentle sheen, and only
        // where they look up at the sky (a post effect cannot know what a wall really reflects).
        float mirror = lerp((0.03 + 0.2 * fresnel) * saturate(N.y * 1.5) * 0.5, 0.02 + 0.45 * fresnel, puddle);
        float3 R = reflect(-V, mirrorN);
        R.y = abs(R.y);
        float blur = lerp(3.5, 0.5, puddle);
        // The sky texture has no clouds in it: dim it by the cloud cover and the gloom so puddles stay believable.
        float3 sky = SampleSkyTexture(R, blur, 0).rgb * GetCurrentExposureMultiplier();
        sky *= lerp(1.0, 0.2, saturate(max(_SmileWeather.w, _SmileWeather.z)));
        float farFade = lerp(0.35, 1.0, 1.0 - smoothstep(80.0, 260.0, dist));
        float3 shine = sky * (mirror * wet * _SmileWetParams.y * farFade);

        // ---- darkening ------------------------------------------------------------------------------
        float dark = saturate(_SmileWetParams.x * wet * (1.0 + 0.6 * puddle));
        return float4(shine, 1.0 - dark);
    }

    ENDHLSL

    SubShader
    {
        Tags { "RenderPipeline" = "HDRenderPipeline" }

        Pass
        {
            Name "Wet"
            ZWrite Off
            ZTest Always
            Cull Off
            Blend One SrcAlpha

            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment WetFrag
            ENDHLSL
        }
    }
    Fallback Off
}
