// Red Dead Redemption 2's meter for Post/exposure.hlsl (rdr2/exposure, while its world is shown): its world, lit in its
// own units, is exposed as its own post-process does it (Rdr2Exposure.cs): its curve, scale ln(L + horizontal offset) +
// vertical offset - 10 + bending L, blended with its blend curve, then with the curve for its cube's luminance by the
// timecycle's cubemap amount, plus its tweak, in its range; and its adaptation, the step at least its least and at most
// its most, the target at once at its threshold (the adaptation's w). Its L is metered as the game's avgLuminanceCompute
// meters it: over the timecycle's spot meter, each pixel's luminance (at least visualsettings.dat's absolute least)
// between the least and the most there in a histogram of 256 bins, spaced evenly in ln(L); then the darkest lowlights
// percent and the brightest highlights percent left out, the mean of the middle (ComputeAverageLuminanceFromHistogramCS).
// The cube's luminance is the mean of its six faces' (LuminanceFromCubemapLastMipCS): the game's is the reflection probe
// round the camera; the viewer's, which renders none, is the sky's ambient cube (Rdr2/sky.hlsl's). Its histogram and its
// exposure are its own passes after the engine's sums (Rdr2Lighting.MeasureOwn). Put after Post/exposure.hlsl.

// RDR2's meter: its histogram's bins, and the least, the most and the mean luminance over the spot meter.
// Histogram bins occupy the first 256 words. The remaining fields use byte offsets.
static const uint METER_LEAST = 256 * 4;
static const uint METER_MOST = 257 * 4;
static const uint METER_MEAN = 258 * 4;
static const uint METER_PIXELS = 259 * 4;
RWByteAddressBuffer rdr2_meter : register(u5, space2);
// RDR2's sky's light (Rdr2/sky.hlsl's sky_light): its ambient cube's faces after the key light.
ByteAddressBuffer rdr2_cube : register(t6, space2);

// Its settings past the engine's (Rdr2WorldPasses.WriteExposure): its blend curve, as its curve; the blend curve's
// weight, its tweak, and how much of the cube's luminance it takes; its spot meter over the frame, from its top left to
// its bottom right (0 to 1); and its lowlights and highlights fractions left out, and its least luminance.
float4 rdr2_blend_curve()
{
    return exposure_settings.game[0];
}

float4 rdr2_exposure()
{
    return exposure_settings.game[1];
}

float4 rdr2_spot_meter()
{
    return exposure_settings.game[2];
}

float4 rdr2_bands()
{
    return exposure_settings.game[3];
}

groupshared uint tile_bins[256];

// RDR2's luminance of a pixel as its meter takes it: at least the least, which NaN and infinity count as.
float rdr2_luminance(float3 colour)
{
    float least = rdr2_bands().z;
    float l = dot(colour, float3(0.2125, 0.7154, 0.0721));
    return (!(l == l) || abs(l) >= 3.0e38 ? least : max(l, least));
}

// Whether a pixel is in RDR2's spot meter.
bool rdr2_metered(uint2 pixel, uint2 size)
{
    float2 at = (float2)pixel;
    float4 span = rdr2_spot_meter() * float4((float2)size, (float2)size);
    return all(at >= span.xy) && all(at < span.zw);
}

// A pixel's luminance, least and most: over the spot meter, the least and the most besides the sum; none outside it.
float3 meter_pixel(uint2 pixel, uint2 size)
{
    if (rdr2_metered(pixel, size)) {
        return (float3)(rdr2_luminance(hdr_frame.Load(int3((int2)pixel, 0)).rgb));
    }
    return float3(0.0, 3.4e38, 0.0);
}

// The spot meter's least, most and mean for its histogram, the histogram emptied; its exposure follows it.
bool meter(uint local, uint2 size, float sum, float least, float most)
{
    rdr2_meter.Store<uint>(local * 4, 0u);
    if (local == 0u) {
        float2 span = (rdr2_spot_meter().zw - rdr2_spot_meter().xy) * (float2)size;
        rdr2_meter.Store<float>(METER_PIXELS, max(span.x, 0.0) * max(span.y, 0.0));
        rdr2_meter.Store<float>(METER_LEAST, least);
        rdr2_meter.Store<float>(METER_MOST, most);
        rdr2_meter.Store<float>(METER_MEAN, sum / max(rdr2_meter.Load<float>(METER_PIXELS), 1.0));
    }
    return true;
}

// RDR2's histogram (ComputeSceneHistogramCS): each spot-metered pixel in its bin, 255 ln(L / least) / ln(most / least).
[numthreads(16, 16, 1)]
void cs_rdr2_histogram(uint3 id : SV_DispatchThreadID, uint local : SV_GroupIndex)
{
    tile_bins[local] = 0u;
    GroupMemoryBarrierWithGroupSync();
    uint2 size = dimensions(hdr_frame);
    if (id.x < size.x && id.y < size.y && rdr2_metered(id.xy, size)) {
        float least = max(rdr2_meter.Load<float>(METER_LEAST), 1e-30);
        float span = log(rdr2_meter.Load<float>(METER_MOST) / least);
        float l = rdr2_luminance(hdr_frame.Load(int3((int2)id.xy, 0)).rgb);
        uint bin = 0u;
        if (span > 0.0) {
            bin = uint(clamp(log(l / least) / span * 255.0, 0.0, 255.0));
        }
        InterlockedAdd(tile_bins[bin], 1u);
    }
    GroupMemoryBarrierWithGroupSync();
    uint counted = tile_bins[local];
    if (counted > 0u) {
        rdr2_meter.InterlockedAdd(local * 4, counted);
    }
}

float rdr2_target_exposure(float metered, float cube);
float rdr2_adapted_exposure(float previous, float target_stops);

// RDR2's metered luminance and its exposure (ComputeAverageLuminanceFromHistogramCS, then PS_CalculateExposure): its
// bins taken darkest first, each at least (most / least)^(bin / 255), the lowlights' share of the pixels, then the
// middle's, the highlights' last; the middle's mean, and the cube's, are what the exposure's worked out from.
[numthreads(1, 1, 1)]
void cs_rdr2_exposure()
{
    // The pixels the histogram counted (the spot meter's within the frame); none metered keeps the exposure as it was.
    float pixels = 0.0;
    for (uint bin = 0u; bin < 256u; bin++) {
        pixels += float(rdr2_meter.Load<uint>(bin * 4));
    }
    if (pixels < 1.0) {
        return;
    }
    float least = max(rdr2_meter.Load<float>(METER_LEAST), 1e-30);
    float most = max(rdr2_meter.Load<float>(METER_MOST), least);
    float lows = round(pixels * rdr2_bands().x);
    float highs = round(pixels * rdr2_bands().y);
    float middles = round(pixels - (lows + highs));
    float below_highs = lows + middles;
    float before = 0.0;
    float middle = 0.0;
    for (uint bin = 0u; bin < 256u; bin++) {
        float count = float(rdr2_meter.Load<uint>(bin * 4));
        float value = clamp(least * pow(max(most / least, 0.0), float(bin) / 255.0), least, most);
        // The lowlights' first, then the middle's from what's left.
        float low = clamp(lows - before, 0.0, count);
        count -= low;
        float mid = clamp(below_highs - (before + low), 0.0, count);
        middle += mid * value;
        before += float(rdr2_meter.Load<uint>(bin * 4));
    }
    float metered = (middles > 0.0 ? middle / middles : 0.0);
    // The cube's luminance: the mean of its faces', each at least the least.
    float cube = 0.0;
    for (int face = 1; face < 7; face++) {
        cube += rdr2_luminance(rdr2_cube.Load<float4>(face * 16).rgb) / 6.0;
    }
    float target_stops = rdr2_target_exposure(metered, cube);
    measured.Store<float>(0 * 4, metered);
    measured.Store<float>(1 * 4, rdr2_adapted_exposure(measured.Load<float>(1 * 4), target_stops));
    measured.Store<float>(2 * 4, target_stops);
    measured.Store<float>(3 * 4, cube);
}

float rdr2_curve(float4 curve, float luminance);

// RDR2's target (PS_CalculateExposure): its curve blended with its blend curve by the weight, then with its curve for
// the cube's luminance by the cubemap amount, plus its tweak, in its range.
float rdr2_target_exposure(float metered, float cube)
{
    float4 curve = exposure_settings.curve;
    float main = rdr2_curve(curve, metered);
    float blended = main + (rdr2_curve(rdr2_blend_curve(), metered) - main) * rdr2_exposure().x;
    blended += (rdr2_curve(curve, cube) - blended) * rdr2_exposure().z;
    return clamp(blended + rdr2_exposure().y, exposure_settings.range.x, exposure_settings.range.y);
}

// RDR2's curve for a luminance: scale ln(L + horizontal offset) + vertical offset - 10 + bending L.
float rdr2_curve(float4 curve, float luminance)
{
    return curve.x * log(max(luminance + curve.z, 1e-30)) + curve.y - 10.0 + curve.w * luminance;
}

// Its adaptation (PS_CalculateExposure's): last frame's exposure moved towards the target, the step at least the least
// and at most the most, the target at once at the threshold, or on a reset; kept in the range.
float rdr2_adapted_exposure(float previous, float target_stops)
{
    float4 range = exposure_settings.range;
    float dt = exposure_settings.mode.z;
    if (exposure_settings.mode.y > 0.5 || dt <= 0.0 || !(previous == previous) || abs(previous) > 1e6) {
        return target_stops;
    }
    float4 adaptation = exposure_settings.adaptation;
    float multiplier = saturate(adaptation.x * dt) / dt;
    float gap = target_stops - previous;
    float step = clamp(abs(gap) * multiplier, adaptation.z, adaptation.y);
    if (step <= adaptation.w || gap == 0.0) {
        return clamp(target_stops, range.x, range.y);
    }
    float moved = previous + sign(gap) * step * dt;
    return clamp((gap < 0.0 ? max(moved, target_stops) : min(moved, target_stops)), range.x, range.y);
}
