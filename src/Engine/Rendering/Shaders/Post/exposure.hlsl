float3 meter_pixel(uint2 pixel, uint2 size);
bool meter(uint local, uint2 size, float sum, float least, float most);

// What the exposure is measured on, and the exposure eased towards what it measures, as GTA V's post-process does.
//   - The mean luminance (0.2125, 0.7154, 0.0721) of the HDR frame (postfx PS_Lum*), NaNs and infinities left out as
//     the game's conversion pass has it. A world's frame is measured as it is, as the game's always is.
//   - In the 3D viewer the frame is mostly one model, more or less of it as the camera comes and goes, so measured that
//     way the exposure would follow the framing, not the light. So the mean is of a fixed view of the world at that
//     hour instead: all round the horizon, at the elevations a level camera sees, GTA's sky (Scene/sky_system.hlsl) above and
//     the stand-in ground the reflections show below, without the model. Wherever the camera is, the exposure is the
//     same; only the time of day moves it.
//   - The target exposure from the mean, PS_CalculateExposure's CalculateTargetExposure: the curve plus the tweak
//     (the timecycle's, the viewer's, and the push towards the sun), kept in the timecycle's range.
//   - The exposure itself, PS_CalculateExposure's: last frame's moved towards the target by the gap times
//     saturate(Adaptation.step.size.mult x dt) / dt stops a second, at most Adaptation.max.step.size, over the frame
//     time averaged over the last frames (dt); the target at once when that step is no more than
//     Adaptation.min.step.size, and on a reset (a camera cut, the first frame, the viewer's frames).
// The work is laid out over the frame's size: per 16 by 16 tile, then their sum and the exposure. The tone map, the
// bloom and the lens flare take the exposure from here.
// A game may meter the frame its own way (GameLighting.ExposureModule): the module ends with the file that says how, its
// meter_pixel per pixel and its meter over their sums; the engine's, Post/meter_none.hlsl, meters as above.
// Put after Scene/scene.hlsl and Scene/sky_system.hlsl.

Texture2D<float4> hdr_frame : register(t0, space2);
RWByteAddressBuffer partial_sums : register(u1, space2);
ConstantBuffer<SkySystem> frame_sky : register(b2, space2);
RWByteAddressBuffer measured : register(u3, space2);

// What the exposure is worked out with, written each frame.
struct ExposureSettings {
    // Whether the frame is measured as it is (a world's), whether the exposure takes its target at once, and the frame
    // time averaged over the last frames, in seconds.
    float4 mode;
    // Exposure.curve.scale, Exposure.curve.power and Exposure.curve.offset, then the tweak; or a game's own curve.
    float4 curve;
    // The timecycle's least and most exposure.
    float4 range;
    // Adaptation.step.size.mult, Adaptation.max.step.size and Adaptation.min.step.size; a game's own may add to them.
    float4 adaptation;
    // A game's own meter's (WorldPasses.WriteExposure), read by its meter.
    float4 game[4];
};
ConstantBuffer<ExposureSettings> exposure_settings : register(b4, space2);

static const uint LUMINANCE_GROUP = 16u;
groupshared float sums[256];
groupshared float leasts[256];
groupshared float mosts[256];

float frame_luminance(float3 colour)
{
    float l = dot(colour, float3(0.2125, 0.7154, 0.0721));
    // NaN and infinity count as nothing, as the game's conversion pass has it.
    return (l == l && abs(l) < 3.0e38 ? l : 0.0);
}

// The direction a pixel of the work stands for: across, all round the horizon; down, from the top to the bottom of
// a level camera's view.
float3 reference_ray(uint2 pixel, uint2 size)
{
    float around = (float(pixel.x) + 0.5) / float(size.x) * 6.2831853;
    float tan_half = scene.projection.y;
    float rise = (1.0 - (float(pixel.y) + 0.5) / float(size.y) * 2.0) * tan_half;
    return normalize(float3(cos(around), sin(around), rise));
}

// A world's frame as it is; in the viewer, what the world shows in that pixel's direction at this hour: the sky, or
// the ground below the horizon.
float frame_pixel(uint2 pixel, uint2 size)
{
    if (exposure_settings.mode.x > 0.5) {
        return frame_luminance(hdr_frame.Load(int3((int2)pixel, 0)).rgb);
    }
    float3 ray = reference_ray(pixel, size);
    return frame_luminance(lerp(sky_system(frame_sky, ray), frame_sky.ground.rgb, smoothstep(0.0, -0.04, ray.z)));
}

[numthreads(16, 16, 1)]
void cs_luminance(uint3 id : SV_DispatchThreadID, uint local : SV_GroupIndex, uint3 group : SV_GroupID)
{
    uint3 groups = uint3(firstVertex, firstInstance, groupCountZ);
    uint2 size = dimensions(hdr_frame);
    float value = 0.0;
    float least = 3.4e38;
    float most = 0.0;
    if (id.x < size.x && id.y < size.y) {
        // The meter's sum, least and most for the pixel.
        float3 metered = meter_pixel(id.xy, size);
        value = metered.x;
        least = metered.y;
        most = metered.z;
    }
    sums[local] = value;
    leasts[local] = least;
    mosts[local] = most;
    GroupMemoryBarrierWithGroupSync();
    for (uint stride = 128u; stride > 0u; stride = stride >> 1u) {
        if (local < stride) {
            sums[local] += sums[local + stride];
            leasts[local] = min(leasts[local], leasts[local + stride]);
            mosts[local] = max(mosts[local], mosts[local + stride]);
        }
        GroupMemoryBarrierWithGroupSync();
    }
    if (local == 0u) {
        uint tile = group.y * groups.x + group.x;
        uint count = groups.x * groups.y;
        partial_sums.Store<float>(tile * 4, sums[0]);
        partial_sums.Store<float>((count + tile) * 4, leasts[0]);
        partial_sums.Store<float>((count * 2u + tile) * 4, mosts[0]);
    }
}

float target_exposure(float mean);
float adapted_exposure(float previous, float target_stops);

[numthreads(256, 1, 1)]
void cs_luminance_mean(uint local : SV_GroupIndex)
{
    uint2 size = dimensions(hdr_frame);
    uint count = ((size.x + LUMINANCE_GROUP - 1u) / LUMINANCE_GROUP) * ((size.y + LUMINANCE_GROUP - 1u) / LUMINANCE_GROUP);
    float value = 0.0;
    float least = 3.4e38;
    float most = 0.0;
    for (uint i = local; i < count; i += 256u) {
        value += partial_sums.Load<float>(i * 4);
        least = min(least, partial_sums.Load<float>((count + i) * 4));
        most = max(most, partial_sums.Load<float>((count * 2u + i) * 4));
    }
    sums[local] = value;
    leasts[local] = least;
    mosts[local] = most;
    GroupMemoryBarrierWithGroupSync();
    for (uint stride = 128u; stride > 0u; stride = stride >> 1u) {
        if (local < stride) {
            sums[local] += sums[local + stride];
            leasts[local] = min(leasts[local], leasts[local + stride]);
            mosts[local] = max(mosts[local], mosts[local + stride]);
        }
        GroupMemoryBarrierWithGroupSync();
    }
    // A game's own meter takes it from here.
    if (meter(local, size, sums[0], leasts[0], mosts[0])) {
        return;
    }
    if (local == 0u) {
        float mean = sums[0] / float(size.x * size.y);
        float target_stops = target_exposure(mean);
        measured.Store<float>(0 * 4, mean);
        measured.Store<float>(1 * 4, adapted_exposure(measured.Load<float>(1 * 4), target_stops));
        measured.Store<float>(2 * 4, target_stops);
    }
}

// CalculateTargetExposure: the curve from the mean luminance, plus the tweak, in the timecycle's range (the game's push
// away from nought is a cutscene camera's).
float target_exposure(float mean)
{
    float4 curve = exposure_settings.curve;
    float4 range = exposure_settings.range;
    return clamp(curve.x * pow(max(mean, 1e-6), curve.y) + curve.z + curve.w, range.x, range.y);
}

// PS_CalculateExposure: last frame's exposure moved towards the target, as fast as the gap times the step multiplier
// (over the averaged frame time), at most the largest step; the target at once for a step no more than the smallest,
// or on a reset; kept in the timecycle's range.
float adapted_exposure(float previous, float target_stops)
{
    float4 range = exposure_settings.range;
    float dt = exposure_settings.mode.z;
    if (exposure_settings.mode.y > 0.5 || dt <= 0.0 || !(previous == previous) || abs(previous) > 1e6) {
        return target_stops;
    }
    float4 adaptation = exposure_settings.adaptation;
    float multiplier = saturate(adaptation.x * dt) / dt;
    float gap = target_stops - previous;
    float rate = min(adaptation.y, abs(gap) * multiplier);
    float exposure = target_stops;
    if (rate > adaptation.z && gap != 0.0) {
        exposure = previous + rate * sign(gap) * dt;
        exposure = (gap < 0.0 ? clamp(exposure, target_stops, previous) : clamp(exposure, previous, target_stops));
    }
    return clamp(exposure, range.x, range.y);
}
