// SmileLayeredLitData - stands in for HDRP's LayeredLit/LayeredLitData.hlsl inside Smile/Surface Layered.
// Same idea as SmileLitData.hlsl: HDRP's code runs untouched under another name, then the SMILE look goes on top.
#ifndef SMILE_LAYERED_LIT_DATA_INCLUDED
#define SMILE_LAYERED_LIT_DATA_INCLUDED

#define GetSurfaceAndBuiltinData SmileBase_GetSurfaceAndBuiltinData
#include "Packages/com.unity.render-pipelines.high-definition/Runtime/Material/LayeredLit/LayeredLitData.hlsl"
#undef GetSurfaceAndBuiltinData

#include "Assets/SmileShader/Shaders/SmileSurfaceStyle.hlsl"

void GetSurfaceAndBuiltinData(FragInputs input, float3 V, inout PositionInputs posInput, out SurfaceData surfaceData, out BuiltinData builtinData)
{
    SmileBase_GetSurfaceAndBuiltinData(input, V, posInput, surfaceData, builtinData);

#if (SHADERPASS == SHADERPASS_GBUFFER) || (SHADERPASS == SHADERPASS_FORWARD)
    SmileStyle_ApplyToSurface(input, V, surfaceData, builtinData);
#endif
}

#endif // SMILE_LAYERED_LIT_DATA_INCLUDED
