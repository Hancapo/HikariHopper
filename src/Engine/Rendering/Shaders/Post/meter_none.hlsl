// The engine's meter for Post/exposure.hlsl (post/exposure): each pixel's luminance (frame_pixel), the mean of them all,
// and the exposure worked out from it there. Put after Post/exposure.hlsl.

float3 meter_pixel(uint2 pixel, uint2 size)
{
    return (float3)(frame_pixel(pixel, size));
}

bool meter(uint local, uint2 size, float sum, float least, float most)
{
    return false;
}
