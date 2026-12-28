// The engine's grade for Post/tonemap.hlsl (post/tonemap): no filter before the exposure, and after the tone map the
// game's gamma (PS_Composite's), in the window's sRGB. Put after Post/tonemap.hlsl.

float3 grade_filter(float y)
{
    return (float3)1.0;
}

// PS_Composite: the bloom, which the bright pass exposed, back to the scene's light, a quarter of it times the timecycle's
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
    return to_target(game_gamma(mapped));
}
