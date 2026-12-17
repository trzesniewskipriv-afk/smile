// Full-screen SMILE style pass. Runs once per camera after HDRP's post processing (AfterPostProcess).
// The camera picture is copied first (CustomPassUtils.Copy), then this pass reads the copy and writes the result
// back to the camera. Work: gentle sharpening (kept inside the neighbour range, so no halos), deep shadows, and a
// tiny dither that hides banding in dark gradients. Everything is neutral when the settings are zero.
Shader "Hidden/Smile/StyleScreen"
{
    HLSLINCLUDE

    #include "Packages/com.unity.render-pipelines.high-definition/Runtime/RenderPipeline/RenderPass/CustomPass/CustomPassCommon.hlsl"
    #include "Assets/SmileShader/Shaders/SmileStyle.hlsl"

    TEXTURE2D_X(_SmileStyleSource);

    float4 FullScreenPass(Varyings varyings) : SV_Target
    {
        int2 pixel = int2(varyings.positionCS.xy);
        int2 last = int2(_ScreenSize.xy) - 1;

        float3 c = LOAD_TEXTURE2D_X(_SmileStyleSource, pixel).rgb;
        float3 n = LOAD_TEXTURE2D_X(_SmileStyleSource, clamp(pixel + int2(0, -1), 0, last)).rgb;
        float3 s = LOAD_TEXTURE2D_X(_SmileStyleSource, clamp(pixel + int2(0, 1), 0, last)).rgb;
        float3 e = LOAD_TEXTURE2D_X(_SmileStyleSource, clamp(pixel + int2(1, 0), 0, last)).rgb;
        float3 w = LOAD_TEXTURE2D_X(_SmileStyleSource, clamp(pixel + int2(-1, 0), 0, last)).rgb;

        // Sharpen in perceptual space (square root of light), then keep the result inside the range of the
        // neighbouring pixels so edges do not get white or black halos.
        float3 pc = sqrt(max(c, 0.0));
        float3 pn = sqrt(max(n, 0.0));
        float3 ps = sqrt(max(s, 0.0));
        float3 pe = sqrt(max(e, 0.0));
        float3 pw = sqrt(max(w, 0.0));
        float3 blur = (pn + ps + pe + pw) * 0.25;
        float3 low = min(min(min(pn, ps), min(pe, pw)), pc);
        float3 high = max(max(max(pn, ps), max(pe, pw)), pc);
        float amount = _SmileScreen.x * 0.8;
        float3 sharp = clamp(pc + (pc - blur) * amount, low, high);

        float3 color = sharp * sharp;
        color = SmileStyle_DeepShadows(color);

        if (_SmileScreen.w > 0.5)
            color += (SmileStyle_Noise(varyings.positionCS.xy) - 0.5) * (1.0 / 255.0);

        return float4(max(color, 0.0), 1.0);
    }

    ENDHLSL

    SubShader
    {
        Pass
        {
            Name "SmileStyleScreen"
            ZWrite Off
            ZTest Always
            Blend Off
            Cull Off

            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment FullScreenPass
            ENDHLSL
        }
    }
    Fallback Off
}
