Shader "Hidden/SmileWeather/Overlay"
{
    // Drawn by SmileWeatherOverlayPass (HDRP custom pass, before post processing).
    //   Pass "Rain"  : the falling rain, one mesh, moved here in the vertex shader.
    //   Pass "Flash" : the lightning flash, a fullscreen brighten.
    //   Pass "Bolt"  : the lightning bolt, a glowing ribbon.
    Properties
    {
    }

    HLSLINCLUDE

    #pragma target 4.5
    #pragma only_renderers d3d11 playstation xboxone xboxseries vulkan metal switch switch2

    #include "Packages/com.unity.render-pipelines.high-definition/Runtime/RenderPipeline/RenderPass/CustomPass/CustomPassCommon.hlsl"
    #include "Packages/com.unity.render-pipelines.high-definition/Runtime/Material/NormalBuffer.hlsl"
    #include "SmileWeatherCommon.hlsl"

    // ---- rain -----------------------------------------------------------------------------------------
    float4 _SmileRainBoxes[3];   // xyz = size of each streak box in metres
    float4 _SmileRainParams;     // x strength 0..1, y streak length (m), z half width (m), w size of one pixel at 1 m
    float4 _SmileRainFall;       // x metres fallen (looped), y z sideways drift from the wind (looped)
    float4 _SmileRainCamera;     // camera position, looped the same way
    float4 _SmileRainMotion;     // x z wind push (m/s), y fall speed (m/s)
    float4 _SmileRainForward;    // x y = camera heading on the ground plane, z = how far ahead of the camera the boxes sit
    float4 _SmileRainLook;       // rgb colour, a opacity

    struct RainAttributes
    {
        float3 positionOS : POSITION;   // random seed 0..1
        float4 uv : TEXCOORD0;          // side, along, box, random
    };

    struct RainVaryings
    {
        float4 positionCS : SV_POSITION;
        float3 uvFade : TEXCOORD0;      // side, along, fade
    };

    RainVaryings RainVert(RainAttributes input)
    {
        RainVaryings output;
        output.positionCS = float4(2.0, 2.0, 2.0, 1.0);    // parked outside the screen = not drawn
        output.uvFade = 0;

        float pick = input.uv.w;
        float pick2 = frac(pick * 61.7 + input.positionOS.x * 13.3);
        // Light rain shows only some of the streaks.
        if (pick2 > _SmileRainParams.x)
            return output;

        int box = (int)(input.uv.z + 0.5);
        float3 size = _SmileRainBoxes[box].xyz;

        // Speeds differ a little per streak, in steps of 1/16 so the loop stays seamless.
        float speed = (16.0 + floor(pick * 5.0)) / 16.0;

        float3 p = input.positionOS * size;
        p.y -= _SmileRainFall.x * speed;
        p.xz += _SmileRainFall.yz;

        // Wrap the streak into its box around (a little ahead of) the camera. Result is relative to the camera.
        float3 ahead = float3(_SmileRainForward.x, 0.0, _SmileRainForward.y) * size * _SmileRainForward.z;
        float3 rel = ahead + (frac((p - _SmileRainCamera.xyz - ahead) / size + 0.5) - 0.5) * size;

        // Under a roof, in a cave: no rain.
        float3 world = rel + _WorldSpaceCameraPos.xyz;
        if (_SmileWeatherCoverParams.z > 0.5 && world.y < SmileCoverHeight(world.xz))
            return output;

        // Fade towards the box sides (hides the wrap) and right in front of the lens.
        float3 fromCentre = abs(rel - ahead) / (size * 0.5);
        float fade = 1.0 - smoothstep(0.7, 1.0, max(fromCentre.x, max(fromCentre.y, fromCentre.z)));
        float dist = length(rel);
        fade *= smoothstep(0.3, 1.0, dist) * lerp(0.25, 1.0, smoothstep(1.0, 5.0, dist));   // close streaks are big, keep them faint
        if (fade <= 0.001)
            return output;

        // The streak lies along the way the drop moves (fall plus wind).
        float3 motion = float3(_SmileRainMotion.x, -_SmileRainMotion.y * speed, _SmileRainMotion.z);
        float3 axis = normalize(motion);
        float len = _SmileRainParams.y * (0.7 + 0.6 * pick2 / max(_SmileRainParams.x, 0.001));
        float3 centre = rel - axis * len * (input.uv.y - 0.5);

        // Face the camera. Never thinner than about a pixel; thin ones are made fainter instead.
        float3 side = normalize(cross(axis, rel));
        float halfWidth = _SmileRainParams.z * (0.75 + 0.5 * pick);
        float minHalf = dist * _SmileRainParams.w * 0.6;
        fade *= saturate(halfWidth / max(minHalf, 0.00001));
        halfWidth = max(halfWidth, minHalf);

        float3 positionRWS = centre + side * (input.uv.x * halfWidth);
        output.positionCS = TransformWorldToHClip(positionRWS);
        output.uvFade = float3(input.uv.x, input.uv.y, fade);
        return output;
    }

    float4 RainFrag(RainVaryings input) : SV_Target
    {
        float across = 1.0 - input.uvFade.x * input.uvFade.x;
        float along = smoothstep(0.0, 0.2, input.uvFade.y) * smoothstep(1.0, 0.45, input.uvFade.y);
        float alpha = across * along * input.uvFade.z * _SmileRainLook.a;
        return float4(_SmileRainLook.rgb, alpha);
    }

    // ---- flash ----------------------------------------------------------------------------------------
    // Blend is "picture * (1 + flash)". Things that face the strike catch more of it, and so do the clouds
    // around the strike.
    float4 FlashFrag(Varyings varyings) : SV_Target
    {
        float depth = LoadCameraDepth(varyings.positionCS.xy);
        PositionInputs posInput = GetPositionInput(varyings.positionCS.xy, _ScreenSize.zw, depth, UNITY_MATRIX_I_VP, UNITY_MATRIX_V);
        float3 toStrike = _SmileWeatherFlashDir.xyz;

        float amount;
        if (depth == UNITY_RAW_FAR_CLIP_VALUE)
        {
            float3 look = normalize(posInput.positionWS);
            float facing = saturate(dot(look, toStrike));
            amount = 0.7 + 3.0 * facing * facing * facing * facing;
        }
        else
        {
            NormalData normalData;
            DecodeFromNormalBuffer(posInput.positionSS, normalData);
            amount = 0.4 + 0.6 * saturate(dot(normalData.normalWS, toStrike) * 0.6 + 0.4);
        }
        return float4(_SmileWeatherFlash.rgb * amount, 1.0);
    }

    // ---- bolt -----------------------------------------------------------------------------------------
    float4 _SmileBoltColor;      // rgb = colour times brightness

    struct BoltAttributes
    {
        float3 positionOS : POSITION;   // point on the bolt, world space
        float3 normalOS : NORMAL;       // direction of the bolt there
        float4 uv : TEXCOORD0;          // side, half width (m), brightness (negative = glow), 0 cloud .. 1 ground
    };

    struct BoltVaryings
    {
        float4 positionCS : SV_POSITION;
        float4 data : TEXCOORD0;        // side, brightness, along, thinning
    };

    BoltVaryings BoltVert(BoltAttributes input)
    {
        BoltVaryings output;
        float3 rel = GetCameraRelativePositionWS(input.positionOS);
        float dist = length(rel);
        float3 side = normalize(cross(input.normalOS, rel));

        float halfWidth = input.uv.y;
        float thinning = 1.0;
        if (input.uv.z > 0.0)
        {
            // Core: keep it at least a pixel and a half wide however far away it is.
            float minHalf = dist * _SmileRainParams.w * 1.5;
            thinning = saturate(halfWidth / max(minHalf, 0.00001) + 0.35);
            halfWidth = max(halfWidth, minHalf);
        }

        output.positionCS = TransformWorldToHClip(rel + side * (input.uv.x * halfWidth));
        output.data = float4(input.uv.x, input.uv.z, input.uv.w, thinning);
        return output;
    }

    float4 BoltFrag(BoltVaryings input) : SV_Target
    {
        float edge = saturate(1.0 - abs(input.data.x));
        float brightness = input.data.y;
        float3 colour;
        if (brightness > 0.0)
        {
            // White-hot core with a soft blue edge, fading into the cloud at the top.
            float core = edge * edge;
            core = core * core * 1.0 + edge * edge * 0.12;
            float top = smoothstep(0.0, 0.1, input.data.z);
            colour = _SmileBoltColor.rgb * (core * brightness * top * input.data.w);
        }
        else
        {
            float along = input.data.z;
            float glow = edge * edge * smoothstep(0.0, 0.25, along) * (1.0 - 0.6 * along);
            colour = _SmileBoltColor.rgb * (glow * -brightness * 0.15);
        }
        return float4(colour, 1.0);
    }

    ENDHLSL

    SubShader
    {
        Tags { "RenderPipeline" = "HDRenderPipeline" }

        Pass
        {
            Name "Rain"
            ZWrite Off
            ZTest LEqual
            Cull Off
            Blend SrcAlpha OneMinusSrcAlpha

            HLSLPROGRAM
            #pragma vertex RainVert
            #pragma fragment RainFrag
            ENDHLSL
        }

        Pass
        {
            Name "Flash"
            ZWrite Off
            ZTest Always
            Cull Off
            Blend DstColor One

            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment FlashFrag
            ENDHLSL
        }

        Pass
        {
            Name "Bolt"
            ZWrite Off
            ZTest LEqual
            Cull Off
            Blend One One

            HLSLPROGRAM
            #pragma vertex BoltVert
            #pragma fragment BoltFrag
            ENDHLSL
        }
    }
    Fallback Off
}
