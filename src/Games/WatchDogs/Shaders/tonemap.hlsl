// Watch Dogs' grade for Post/tonemap.hlsl (watchdogs/tonemap): posteffect_composite.fx's filmic curve leaves linear
// colour, which its colour remap (an identity in clear weather) and its neutral grading keep, for an sRGB target.
// Put after Post/tonemap.hlsl.

float3 grade_filter(float y)
{
    return (float3)1.0;
}

float3 grade(float3 mapped, float3 hdr)
{
    return mapped;
}
