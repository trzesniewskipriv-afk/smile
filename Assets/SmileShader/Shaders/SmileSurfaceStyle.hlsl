// SmileSurfaceStyle - applies the SMILE look to one pixel of a lit surface.
// Called by the Smile shaders right after HDRP has filled in the surface, so everything HDRP knows about the
// material (textures, decals, emission) is already in "surfaceData" / "builtinData"; this only reshapes it.
// The lighting itself stays HDRP's own, which keeps the picture realistic and works with deferred rendering.
#ifndef SMILE_SURFACE_STYLE_INCLUDED
#define SMILE_SURFACE_STYLE_INCLUDED

#include "Assets/SmileShader/Shaders/SmileStyle.hlsl"

void SmileStyle_ApplyToSurface(FragInputs input, float3 V, inout SurfaceData surfaceData, inout BuiltinData builtinData)
{
    float3 flatNormal = surfaceData.geomNormalWS;      // the mesh surface itself
    float3 authoredNormal = surfaceData.normalWS;      // after normal map, detail map and decals
    float distanceToCamera = length(input.positionRWS);

    // --- Colour: optional tint / saturation of the base colour ----------------------------------------------
    // HDRP has already multiplied the baked and ambient light by the old colour, so that light gets the same change.
    float3 authoredColor = surfaceData.baseColor;
    float3 color = authoredColor * (1.0 + _SmileAlbedo.rgb);
    color = max(lerp(SmileLuma(color).xxx, color, 1.0 + _SmileAlbedo.a), 0.0);
    surfaceData.baseColor = color;
    builtinData.bakeDiffuseLighting *= (color + 1e-4) / (authoredColor + 1e-4);

    // --- Bumpy surfaces: stronger normal maps close to the camera --------------------------------------------
    float nearness = saturate(1.0 - (distanceToCamera - _SmileSurfaceFade.x) * _SmileSurfaceFade.y);
    float3 normal = SmileStyle_BoostBump(authoredNormal, flatNormal, _SmileSurface.x * nearness);

    // --- Dark crevices: slopes of the bumps lose ambient light, authored occlusion maps get deeper -----------
    float occlusion = SmileStyle_Crevice(authoredNormal, flatNormal, _SmileSurface.y)
        * pow(max(surfaceData.ambientOcclusion, 0.001), _SmileSurface.z);
    surfaceData.ambientOcclusion *= occlusion;
    surfaceData.specularOcclusion *= occlusion;

    // --- Rain: a film of water makes the surface smoother and hides small bumps ------------------------------
    // (The weather system darkens the wet ground itself; here real lights get their wet highlights.)
#ifndef _SURFACE_TYPE_TRANSPARENT
    float wet = SmileStyle_Wetness(flatNormal);
    if (wet > 0.0)
    {
        surfaceData.perceptualSmoothness = lerp(surfaceData.perceptualSmoothness,
            max(surfaceData.perceptualSmoothness, _SmileWetResponse.x), wet);
        normal = normalize(lerp(normal, flatNormal, wet * _SmileWetResponse.y));
    }
#endif

    surfaceData.normalWS = normal;
    // Keep the tangent at right angles to the (possibly changed) normal.
    float3 tangent = surfaceData.tangentWS - normal * dot(surfaceData.tangentWS, normal);
    float tangentLength = length(tangent);
    surfaceData.tangentWS = tangentLength > 1e-5 ? tangent / tangentLength : surfaceData.tangentWS;

    // --- Shimmer guard: stronger bumps glitter in the distance; where the normal changes fast from one pixel
    // to the next the highlight is widened a little instead (same maths as HDRP's geometric specular AA).
    // Derivatives must stay outside the branches above, so this call is unconditional; the strength lerp makes
    // a 0 setting exactly neutral.
    float filteredSmoothness = GeometricNormalFiltering(surfaceData.perceptualSmoothness, normal, 0.25, 0.3);
    surfaceData.perceptualSmoothness = lerp(surfaceData.perceptualSmoothness, filteredSmoothness, saturate(_SmileSurface.w));

    // --- Neon: the rules for everything emissive --------------------------------------------------------------
    builtinData.emissiveColor = SmileStyle_Neon(builtinData.emissiveColor);

    // --- Rim glow (Smile/Character) ---------------------------------------------------------------------------
#ifdef SMILE_RIM
    builtinData.emissiveColor += SmileStyle_Rim(normal, V) * GetInverseCurrentExposureMultiplier();
#endif
}

#endif // SMILE_SURFACE_STYLE_INCLUDED
