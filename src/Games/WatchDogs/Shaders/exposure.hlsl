// Watch Dogs' meter for Post/exposure.hlsl (watchdogs/exposure): its auto exposure from a histogram of 32 bins, spaced
// evenly in stops from a five hundredth of the white point up to it. The mean of the bins, each taken at its upper
// edge, against the preset's target luminance gives the scale, kept in the preset's range and eased towards by its
// speed. The scene is already lit by the preset's own exposure. Put after Post/exposure.hlsl.

static const float WD_BINS = 31.0;

// The preset's target luminance, least and most stops, and speed; then its white point and the viewer's tweak.
float4 wd_auto_exposure()
{
    return exposure_settings.game[0];
}

float3 meter_pixel(uint2 pixel, uint2 size)
{
    float white = exposure_settings.game[1].x;
    float low = log2(white * 0.002);
    float step = (log2(white) - low) / WD_BINS;
    float luminance = max(frame_luminance(hdr_frame.Load(int3((int2)pixel, 0)).rgb), 1e-6);
    float bin = clamp(ceil((log2(luminance) - low) / step), 0.0, WD_BINS);
    return (float3)(exp2(low + bin * step));
}

bool meter(uint local, uint2 size, float sum, float least, float most)
{
    if (local == 0u) {
        float4 settings = wd_auto_exposure();
        float tweak = exposure_settings.game[1].y;
        float mean = sum / float(size.x * size.y);
        float scale = clamp(settings.x / max(mean, 1e-6), exp2(settings.y), exp2(settings.z));
        float previous = exp2(measured.Load<float>(1 * 4) - tweak);
        float dt = exposure_settings.mode.z;
        float eased = lerp(previous, scale, saturate(settings.w * dt));
        if (exposure_settings.mode.y > 0.5 || dt <= 0.0 || !(previous == previous) || previous > 1e6) {
            eased = scale;
        }
        measured.Store<float>(0 * 4, mean);
        measured.Store<float>(1 * 4, log2(eased) + tweak);
        measured.Store<float>(2 * 4, log2(scale) + tweak);
    }
    return true;
}
