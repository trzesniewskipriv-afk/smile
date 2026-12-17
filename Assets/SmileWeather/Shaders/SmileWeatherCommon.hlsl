#ifndef SMILE_WEATHER_COMMON_INCLUDED
#define SMILE_WEATHER_COMMON_INCLUDED

// Shared by the weather shaders. Everything here is set from C# (Assets/SmileWeather/Runtime).

// x rain, y wetness, z gloom, w clouds. All 0..1, all 0 when no weather runs.
float4 _SmileWeather;

// Top-down map around the camera: height (metres, world) of the highest roof, rock or ground in each cell.
// -10000 = nothing known there yet, treated as open sky.
TEXTURE2D(_SmileWeatherCover);
SAMPLER(sampler_SmileWeatherCover);
// x = 1 / (map width in metres), y = half the map width in metres, z = 1 when the map is live.
float4 _SmileWeatherCoverParams;

// Lightning: rgb = flash colour times strength, w = strength. Direction points from the camera to the strike.
float4 _SmileWeatherFlash;
float4 _SmileWeatherFlashDir;

float SmileCoverHeight(float2 worldXZ)
{
    return SAMPLE_TEXTURE2D_LOD(_SmileWeatherCover, sampler_SmileWeatherCover, worldXZ * _SmileWeatherCoverParams.x, 0).r;
}

// Steady random number per whole-number cell. Integer maths, so it does not fall apart far from the origin.
float SmileHash(float2 cell)
{
    int2 i = (int2)floor(cell);
    uint n = (uint)i.x * 1597334677u ^ (uint)i.y * 3812015801u;
    n = (n ^ (n >> 15)) * 2246822519u;
    n ^= n >> 13;
    return (float)(n & 0xFFFFFFu) / 16777215.0;
}

float SmileNoise(float2 p)
{
    float2 i = floor(p);
    float2 f = frac(p);
    f = f * f * (3.0 - 2.0 * f);
    float a = SmileHash(i);
    float b = SmileHash(i + float2(1.0, 0.0));
    float c = SmileHash(i + float2(0.0, 1.0));
    float d = SmileHash(i + float2(1.0, 1.0));
    return lerp(lerp(a, b, f.x), lerp(c, d, f.x), f.y);
}

#endif
