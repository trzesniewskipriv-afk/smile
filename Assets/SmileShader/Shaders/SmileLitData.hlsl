// SmileLitData - stands in for HDRP's Lit/LitData.hlsl inside Smile/Surface and Smile/Character.
// HDRP's own code runs untouched under another name, then the SMILE look is applied on top.
// Nothing from the HDRP package is copied here, so an HDRP update keeps working as long as the function below
// keeps its name and parameters.
#ifndef SMILE_LIT_DATA_INCLUDED
#define SMILE_LIT_DATA_INCLUDED

#define GetSurfaceAndBuiltinData SmileBase_GetSurfaceAndBuiltinData
#include "Packages/com.unity.render-pipelines.high-definition/Runtime/Material/Lit/LitData.hlsl"
#undef GetSurfaceAndBuiltinData

#include "Assets/SmileShader/Shaders/SmileSurfaceStyle.hlsl"

void GetSurfaceAndBuiltinData(FragInputs input, float3 V, inout PositionInputs posInput, out SurfaceData surfaceData, out BuiltinData builtinData)
{
    SmileBase_GetSurfaceAndBuiltinData(input, V, posInput, surfaceData, builtinData);

    // Only the passes that shade pixels need the look; depth, shadow and picking passes stay as they are.
#if (SHADERPASS == SHADERPASS_GBUFFER) || (SHADERPASS == SHADERPASS_FORWARD)
    SmileStyle_ApplyToSurface(input, V, surfaceData, builtinData);
#endif
}

#endif // SMILE_LIT_DATA_INCLUDED
