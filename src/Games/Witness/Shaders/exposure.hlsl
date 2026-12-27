// The Witness' meter for Post/exposure.hlsl (witness/exposure): the mean of the square roots of the frame's light, the
// middle of the frame counting most, squared again; the frame is brought to the key value over it, eased towards as the
// game does and within its own bounds. Put after Post/exposure.hlsl.

float3 meter_pixel(uint2 pixel, uint2 size)
{
    float2 at = ((float2)pixel + 0.5) / (float2)size * 2.0 - 1.0;
    float3 colour = hdr_frame.Load(int3((int2)pixel, 0)).rgb;
    float bright = dot(colour, float3(0.299, 0.587, 0.114));
    float counted = (bright == bright ? min(bright, 1000.0) : 0.0);
    return (float3)(sqrt(3.0 * counted * (1.0 - saturate(dot(at, at)))));
}

bool meter(uint local, uint2 size, float sum, float least, float most)
{
    if (local == 0u) {
        // The key, how fast it eases, and the least and most it adapts to; then the viewer's tweak.
        float4 settings = exposure_settings.game[0];
        float tweak = exposure_settings.game[1].x;
        float mean = sum / float(size.x * size.y);
        float wanted = saturate(mean * mean);
        float previous = settings.x / exp2(measured.Load<float>(1 * 4) - tweak);
        float dt = exposure_settings.mode.z;
        float adapted = lerp(previous, wanted, 1.0 - exp(-dt * settings.y));
        if (exposure_settings.mode.y > 0.5 || dt <= 0.0 || !(previous == previous)) {
            adapted = wanted;
        }
        measured.Store<float>(0 * 4, mean * mean);
        measured.Store<float>(1 * 4, log2(settings.x / clamp(adapted, settings.z, settings.w)) + tweak);
        measured.Store<float>(2 * 4, log2(settings.x / clamp(wanted, settings.z, settings.w)) + tweak);
    }
    return true;
}
