// SmileStyle - the one shared "style brain" of the SMILE look (Assets/SmileShader).
// Every Smile shader (Smile/Surface, Smile/Surface Layered, Smile/Character) and the full-screen style pass include
// this file, so the whole game follows the same dials. The look: realistic first, with neon accents - sharp, bumpy
// surfaces, deep shadows, emissive parts that read as neon.
//
// The dials are set once per frame by SmileShader.SmileStyle (C#) from the SmileStyleSettings asset.
// Rule of the house: every dial is stored so that 0 means "no change". If nothing sets them (style switched off,
// or a build where the driver is missing) a Smile shader draws exactly like the HDRP shader it was copied from.
#ifndef SMILE_STYLE_INCLUDED
#define SMILE_STYLE_INCLUDED

// ---------------------------------------------------------------------------------------------------------------
// Dials
// ---------------------------------------------------------------------------------------------------------------
float4 _SmileSurface;       // x: extra bump (0.4 = normal maps 40% stronger)   y: crevice darkening 0..1   z: ambient occlusion deepening (0 = as authored)   w: shimmer guard 0..1
float4 _SmileSurfaceFade;   // x: distance where the extra bump starts to fade (m)   y: 1 / fade length
float4 _SmileAlbedo;        // rgb: base colour tint minus 1 (0 = untouched)   a: extra saturation (-1 = grey, 0 = untouched)
float4 _SmileNeon;          // x: emissive boost (0 = as authored, 1 = twice as bright)   y: extra emissive saturation   z: pull towards the palette 0..1   w: rim glow strength
float4 _SmileRim;           // rgb: rim glow colour (linear)   a: rim sharpness (power)
float4 _SmilePalette0;      // rgb: the three neon palette colours, linear, brightest channel = 1
float4 _SmilePalette1;
float4 _SmilePalette2;
float4 _SmileWetResponse;   // x: smoothness a fully wet surface reaches   y: how much the film of water flattens bumps   z: how wet walls get compared to the ground   w: 1 = react to rain, 0 = ignore it
float4 _SmileScreen;        // x: sharpen 0..1   y: shadow depth 0..1   z: where the shadow curve lets go (perceptual 0..1)   w: 1 = dither
float4 _SmileShadowTint;    // rgb: colour the deepest shadows drift towards, minus 1 (0 = neutral)

// Owned by the weather system (Assets/SmileWeather): x rain, y ground wetness, z gloom, w cloud cover, all 0..1.
// Stays 0 while no weather runs.
float4 _SmileWeather;

// ---------------------------------------------------------------------------------------------------------------
// Helpers
// ---------------------------------------------------------------------------------------------------------------
float SmileLuma(float3 c)
{
    return dot(c, float3(0.2126, 0.7152, 0.0722));
}

// ---------------------------------------------------------------------------------------------------------------
// Surfaces
// ---------------------------------------------------------------------------------------------------------------

// Bumpy surfaces: tilts the shading normal further away from the flat surface, as if the normal map were stronger.
// extra = 0 returns the normal untouched.
float3 SmileStyle_BoostBump(float3 normalWS, float3 flatNormalWS, float extra)
{
    float along = dot(normalWS, flatNormalWS);
    float3 across = normalWS - flatNormalWS * along;
    return normalize(flatNormalWS * max(along, 0.001) + across * (1.0 + extra));
}

// Dark crevices: 1 on the flat parts of a normal map, lower on the slopes of its bumps.
// The result goes into ambient and specular occlusion, so slopes lose sky light and HDRP's micro shadows
// make the bumps shade themselves under the sun.
float SmileStyle_Crevice(float3 normalWS, float3 flatNormalWS, float strength)
{
    float flatness = saturate(dot(normalWS, flatNormalWS));
    return lerp(1.0, flatness * flatness, strength);
}

// Rain: how wet this bit of surface is, 0..1. The ground and other up-facing faces take the full wetness,
// walls a share of it, undersides stay dry.
float SmileStyle_Wetness(float3 flatNormalWS)
{
    float facing = saturate(flatNormalWS.y * 1.4 + _SmileWetResponse.z);
    return saturate(_SmileWeather.y) * _SmileWetResponse.w * facing;
}

// Neon rules for everything emissive: purer colour, an optional pull towards the palette, then brighter.
// Greys and whites have no hue, so lamps and screens that glow white stay white.
float3 SmileStyle_Neon(float3 emissive)
{
    float luma = SmileLuma(emissive);
    float3 e = max(lerp(luma.xxx, emissive, 1.0 + _SmileNeon.y), 0.0);

    float peak = max(e.r, max(e.g, e.b));
    if (_SmileNeon.z > 0.0 && peak > 0.0)
    {
        float low = min(e.r, min(e.g, e.b));
        float purity = (peak - low) / peak;
        float3 hue = e / peak;
        float3 d0 = hue - _SmilePalette0.rgb;
        float3 d1 = hue - _SmilePalette1.rgb;
        float3 d2 = hue - _SmilePalette2.rgb;
        float s0 = dot(d0, d0);
        float s1 = dot(d1, d1);
        float s2 = dot(d2, d2);
        float3 nearest = s0 < s1 ? (s0 < s2 ? _SmilePalette0.rgb : _SmilePalette2.rgb) : (s1 < s2 ? _SmilePalette1.rgb : _SmilePalette2.rgb);
        e = lerp(e, nearest * peak, _SmileNeon.z * purity);
    }

    return e * (1.0 + _SmileNeon.x);
}

// Rim glow: a thin light along the silhouette, in the palette colour. Returns a colour in screen brightness
// (the caller removes the camera exposure so the rim looks the same by day and by night).
float3 SmileStyle_Rim(float3 normalWS, float3 viewDirWS)
{
    float edge = 1.0 - saturate(dot(normalWS, viewDirWS));
    return _SmileRim.rgb * (pow(edge, max(_SmileRim.a, 0.01)) * _SmileNeon.w);
}

// ---------------------------------------------------------------------------------------------------------------
// Screen (used by the full-screen style pass; colours are display-ready, linear, 0..1)
// ---------------------------------------------------------------------------------------------------------------

// Deep shadows: pulls the darks down and leaves mid greys and highlights alone. The hue is kept.
// "perceptual" below means brightness as the eye sees it (square root of linear light).
float3 SmileStyle_DeepShadows(float3 color)
{
    float luma = max(SmileLuma(color), 1e-6);
    float perceptual = sqrt(luma);
    float release = smoothstep(0.0, max(_SmileScreen.z, 0.05), perceptual);   // 0 in the darks, 1 from the pivot upwards
    float darkness = 1.0 - release;
    float scaled = perceptual * (1.0 - _SmileScreen.y * darkness);
    color *= (scaled * scaled) / luma;
    // Colour of the deepest shadows (neutral unless the settings give them a tint).
    color *= 1.0 + _SmileShadowTint.rgb * darkness;
    return color;
}

// Cheap screen-space noise, 0..1, different for every pixel. Hides banding in dark gradients.
float SmileStyle_Noise(float2 pixel)
{
    return frac(52.9829189 * frac(dot(pixel, float2(0.06711056, 0.00583715))));
}

#endif // SMILE_STYLE_INCLUDED
