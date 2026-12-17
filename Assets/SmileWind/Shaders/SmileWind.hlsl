// SmileWind - the project's own tree wind (Assets/SmileWind).
// Included by the Smile/Wind shaders. All values come from SmileWind.SmileWindDriver (C#), once per frame.
//
// Three layers, all plain maths (no texture reads in the vertex shader):
//   1. trunk  - the whole tree leans and sways from its root
//   2. branch - branches bob and get pushed, more the further they reach from the trunk
//   3. leaf   - a small quick flutter on the leaf tips (vertex colour alpha = tip weight)
// Every layer is a smooth field over the tree, so a leaf card moves as one piece and its texture is not stretched.
// Everything is a pure function of "time", so HDRP can evaluate last frame's shape and write correct motion
// vectors: TAA / DLSS then keep moving leaves sharp instead of smearing them.
#ifndef SMILE_WIND_INCLUDED
#define SMILE_WIND_INCLUDED

float4 _SmileWindDirection;    // xyz: direction the wind blows towards (world, flat, normalised)   w: strength (0 = calm, 1 = strong)
float4 _SmileWindGust;         // x: metres the gust pattern has travelled   y: gust speed (m/s)   z: 2*pi / gust wavelength   w: gust amount 0..1
float4 _SmileWindClock;        // x: wind clock (s, wraps)   y: clock seconds per second   z: fade start (m)   w: 1 / fade length
float4 _SmileWindAmplitude;    // x: trunk   y: branch   z: leaf flutter (metres at strength 1)   w: master switch (0 = wind off)
float4 _SmileWindFadeCentre;   // xyz: world position the distance fade is measured from (the rendering camera)

struct SmileWindTree
{
    float3 rootWS;     // world position of the tree's origin
    float2 scale;      // x: horizontal, y: vertical scale of this tree
    float  strength;   // wind strength at this tree: gusts and distance fade already applied
    float  gust;       // 0..1 gust level at this tree
    float  clock;      // wind clock at the evaluated time
    float  phase;      // per-tree phase so neighbours do not sway in step
};

// Note: every clock frequency below is a multiple of 0.05 rad/s. The C# side wraps the clock at 2*pi/0.05 seconds,
// which keeps float precision high for hours of play without any visible jump.

float3 SmileWind_RootWS()
{
    float4x4 m = GetObjectToWorldMatrix();
    return GetAbsolutePositionWS(float3(m[0][3], m[1][3], m[2][3]));
}

// "time" is this frame's time for normal drawing and last frame's time when HDRP builds motion vectors.
// Returns how many seconds to look back (0 for normal drawing).
float SmileWind_LookBack(float time)
{
    return _TimeParameters.x - time;
}

// Gusts: two crossing wave trains that travel with the wind. 0 = lull, 1 = gust front. Evaluated once per tree.
float SmileWind_GustAt(float3 rootWS, float lookBack)
{
    float travelled = _SmileWindGust.x - lookBack * _SmileWindGust.y;
    float2 dir = _SmileWindDirection.xz;
    float along = dot(rootWS.xz, dir) - travelled;
    float across = dot(rootWS.xz, float2(-dir.y, dir.x));
    float k = _SmileWindGust.z;
    float g = 0.6 * sin(along * k + 1.7 * sin(across * k * 0.43 + 0.9)) + 0.4 * sin(along * k * 2.3 + across * k * 1.1 + 2.0);
    g = saturate(g * 0.5 + 0.5);
    return g * g;
}

// Wind strength at a tree for a given gust level, before the distance fade.
float SmileWind_StrengthAt(float gust)
{
    return _SmileWindDirection.w * _SmileWindAmplitude.w * lerp(1.0 - 0.55 * _SmileWindGust.w, 1.0 + 0.6 * _SmileWindGust.w, gust);
}

// Returns false when this tree gets no wind at all (too far, or wind off): callers then skip all the maths.
bool SmileWind_GetTree(float time, out SmileWindTree t)
{
    float4x4 m = GetObjectToWorldMatrix();
    t.rootWS = GetAbsolutePositionWS(float3(m[0][3], m[1][3], m[2][3]));
    t.scale = float2(length(float3(m[0][0], m[1][0], m[2][0])), length(float3(m[0][1], m[1][1], m[2][1])));
    t.strength = 0.0;
    t.gust = 0.0;
    t.clock = 0.0;
    t.phase = 0.0;

    float fade = saturate(1.0 - (distance(t.rootWS, _SmileWindFadeCentre.xyz) - _SmileWindClock.z) * _SmileWindClock.w);
    if (fade * _SmileWindDirection.w * _SmileWindAmplitude.w <= 0.0001)
        return false;

    float lookBack = SmileWind_LookBack(time);
    t.clock = _SmileWindClock.x - lookBack * _SmileWindClock.y;
    t.gust = SmileWind_GustAt(t.rootWS, lookBack);
    t.strength = SmileWind_StrengthAt(t.gust) * fade;
    t.phase = dot(t.rootWS.xz, float2(0.731, 0.413));
    return true;
}

// Layer 1: lean and sway of the whole tree. heightW = height above the root in metres.
float3 SmileWind_TrunkOffset(SmileWindTree t, float heightW, float bendMul)
{
    float bend = heightW * heightW / (heightW + 3.0) * _SmileWindAmplitude.x * bendMul * t.strength;
    float sway = 0.55 * sin(t.clock * 0.75 + t.phase) + 0.2 * sin(t.clock * 1.9 + t.phase * 1.7);
    float side = 0.3 * sin(t.clock * 1.15 + t.phase * 2.3);
    float2 dir = _SmileWindDirection.xz;
    float2 xz = (dir * (0.6 + sway) + float2(-dir.y, dir.x) * side) * bend;
    // Pull the point down a little as it leans, so the trunk bends instead of getting longer.
    float drop = dot(xz, xz) / (2.0 * max(heightW, 0.5));
    return float3(xz.x, -drop, xz.y);
}

// Layer 2: branch motion. Uses only the position inside the tree, so bark and leaves at the same spot move together.
float3 SmileWind_BranchOffset(SmileWindTree t, float3 positionOS)
{
    float reach = length(positionOS.xz) * t.scale.x;
    float amp = reach * reach / (reach + 0.75) * _SmileWindAmplitude.y * t.strength;
    float ph = t.phase + dot(positionOS, float3(0.55, 0.4, 0.5));   // ~7 m wavelength: branches differ, a leaf card stays rigid
    float bob = sin(t.clock * 2.45 + ph);
    float push = 0.3 + 0.3 * sin(t.clock * 1.9 + ph * 1.3 + 1.1);
    float2 dir = _SmileWindDirection.xz;
    return float3(dir.x * push, bob, dir.y * push) * amp;
}

// Layer 3: leaf flutter. tip = 0 where the leaf card meets the branch, 1 at the free end.
float3 SmileWind_LeafOffset(SmileWindTree t, float3 positionOS, float tip, float flutterMul)
{
    float amp = tip * _SmileWindAmplitude.z * flutterMul * t.strength;
    float ph = t.phase + dot(positionOS, float3(2.3, 1.7, 2.9));    // ~1.5 m wavelength
    float up = sin(t.clock * 6.3 + ph) + 0.5 * sin(t.clock * 8.85 + ph * 1.6);
    float side = 0.5 * sin(t.clock * 5.2 + ph * 1.3 + 2.0);
    float2 dir = _SmileWindDirection.xz;
    return float3(-dir.y * side, up, dir.x * side) * amp;
}

float3 SmileWind_ToObject(float3 offsetWS)
{
    return mul((float3x3)GetWorldToObjectMatrix(), offsetWS);
}

// The material sliders of the NatureManufacture shaders are reused as per-material multipliers:
// "Wind Drag" 0.1 and "Wind Shiver Drag" 0.02 (the values the pines ship with) mean 1x.
float SmileWind_BendMul(float drag)          { return clamp(drag * 10.0, 0.0, 3.0); }
float SmileWind_FlutterMul(float shiverDrag) { return clamp(shiverDrag * 50.0, 0.0, 3.0); }

// Leaves and needles: all three layers.
void SmileWind_Leaves(float time, float3 positionOS, float4 vertexColor, float drag, float heightDrag, float shiverDrag,
    out float3 outPositionOS, out float3 outNormal)
{
    outPositionOS = positionOS;
    outNormal = float3(0.0, 1.0, 0.0);

    SmileWindTree t;
    if (!SmileWind_GetTree(time, t))
        return;

    float heightW = max(positionOS.y * t.scale.y - heightDrag, 0.0);
    float3 offsetWS = SmileWind_TrunkOffset(t, heightW, SmileWind_BendMul(drag))
        + SmileWind_BranchOffset(t, positionOS)
        + SmileWind_LeafOffset(t, positionOS, saturate(vertexColor.a * 2.5), SmileWind_FlutterMul(shiverDrag));
    outPositionOS = positionOS + SmileWind_ToObject(offsetWS);
}

// Pixel shader side of the foliage shader's "Wind Color Mix": leaves lighten a touch when a gust passes.
// One value per tree (no per-pixel noise, so nothing shimmers) and no distance fade (so far trees keep the same tone).
void SmileWind_LeafTint(float time, out float windTint)
{
    float gust = SmileWind_GustAt(SmileWind_RootWS(), SmileWind_LookBack(time));
    windTint = saturate(SmileWind_StrengthAt(gust)) * (0.08 + 0.25 * gust);
}

// Trunk and branches (bark): trunk and branch layers, no flutter.
void SmileWind_Wood(float time, float3 positionOS, float drag, float heightDrag, out float3 outPositionOS, out float3 outNormal)
{
    outPositionOS = positionOS;
    outNormal = float3(0.0, 1.0, 0.0);

    SmileWindTree t;
    if (!SmileWind_GetTree(time, t))
        return;

    float heightW = max(positionOS.y * t.scale.y - heightDrag, 0.0);
    float3 offsetWS = SmileWind_TrunkOffset(t, heightW, SmileWind_BendMul(drag)) + SmileWind_BranchOffset(t, positionOS);
    outPositionOS = positionOS + SmileWind_ToObject(offsetWS);
}

// Far cross billboards: trunk layer only.
void SmileWind_Far(float time, float3 positionOS, float drag, float heightDrag, out float3 outPositionOS, out float3 outNormal)
{
    outPositionOS = positionOS;
    outNormal = float3(0.0, 1.0, 0.0);

    SmileWindTree t;
    if (!SmileWind_GetTree(time, t))
        return;

    float heightW = max(positionOS.y * t.scale.y - heightDrag, 0.0);
    outPositionOS = positionOS + SmileWind_ToObject(SmileWind_TrunkOffset(t, heightW, SmileWind_BendMul(drag)));
}

#endif // SMILE_WIND_INCLUDED
