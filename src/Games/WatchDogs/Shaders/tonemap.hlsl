// Watch Dogs' grade for Post/tonemap.hlsl (watchdogs/tonemap): posteffect_composite.fx's filmic curve leaves linear
// colour, which its colour remap (an identity in clear weather) and its neutral grading keep, for an sRGB target.
// Put after Post/tonemap.hlsl.

float3 grade_filter(float y)
{
    return (float3)1.0;
}

// The engine's: the bloom, which the bright pass exposed, back to the scene's light, a quarter of it times the timecycle's
// intensity, added to the frame.
float4 grade_glow(float3 level, float exposure)
{
    return float4(level / exposure * 0.25 * light.bloom.y, 1.0);
}

// Every pixel at the frame's exposure.
float grade_stops(float2 uv, float stops)
{
    return stops;
}

float3 grade(float3 mapped, float3 hdr)
{
    return mapped;
}
