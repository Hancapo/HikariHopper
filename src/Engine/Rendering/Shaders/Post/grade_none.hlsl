// The engine's grade for Post/tonemap.hlsl (post/tonemap): no filter before the exposure, and after the tone map the
// game's gamma (PS_Composite's), in the window's sRGB. Put after Post/tonemap.hlsl.

float3 grade_filter(float y)
{
    return (float3)1.0;
}

float3 grade(float3 mapped, float3 hdr)
{
    return to_target(game_gamma(mapped));
}
