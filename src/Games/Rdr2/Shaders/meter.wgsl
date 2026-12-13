// Red Dead Redemption 2's meter for Post/exposure.wgsl (rdr2/exposure, while its world is shown): its world, lit in its
// own units, is exposed as its own post-process does it (Rdr2Exposure.cs): its curve, scale ln(L + horizontal offset) +
// vertical offset - 10 + bending L, blended with its blend curve, then with the curve for its cube's luminance by the
// timecycle's cubemap amount, plus its tweak, in its range; and its adaptation, the step at least its least and at most
// its most, the target at once at its threshold (the adaptation's w). Its L is metered as the game's avgLuminanceCompute
// meters it: over the timecycle's spot meter, each pixel's luminance (at least visualsettings.dat's absolute least)
// between the least and the most there in a histogram of 256 bins, spaced evenly in ln(L); then the darkest lowlights
// percent and the brightest highlights percent left out, the mean of the middle (ComputeAverageLuminanceFromHistogramCS).
// The cube's luminance is the mean of its six faces' (LuminanceFromCubemapLastMipCS): the game's is the reflection probe
// round the camera; the viewer's, which renders none, is the sky's ambient cube (Rdr2/sky.wgsl's). Its histogram and its
// exposure are its own passes after the engine's sums (Rdr2Lighting.MeasureOwn). Put after Post/exposure.wgsl.

// RDR2's meter: its histogram's bins, and the least, the most and the mean luminance over the spot meter.
struct Rdr2Meter {
    bins: array<atomic<u32>, 256>,
    least: f32,
    most: f32,
    mean: f32,
    pixels: f32,
};
@group(1) @binding(5) var<storage, read_write> rdr2_meter: Rdr2Meter;
// RDR2's sky's light (Rdr2/sky.wgsl's sky_light): its ambient cube's faces after the key light.
@group(1) @binding(6) var<storage, read> rdr2_cube: array<vec4f, 7>;

// Its settings past the engine's (Rdr2WorldPasses.WriteExposure): its blend curve, as its curve; the blend curve's
// weight, its tweak, and how much of the cube's luminance it takes; its spot meter over the frame, from its top left to
// its bottom right (0 to 1); and its lowlights and highlights fractions left out, and its least luminance.
fn rdr2_blend_curve() -> vec4f {
    return exposure_settings.game[0];
}

fn rdr2_exposure() -> vec4f {
    return exposure_settings.game[1];
}

fn rdr2_spot_meter() -> vec4f {
    return exposure_settings.game[2];
}

fn rdr2_bands() -> vec4f {
    return exposure_settings.game[3];
}

var<workgroup> tile_bins: array<atomic<u32>, 256>;

// RDR2's luminance of a pixel as its meter takes it: at least the least, which NaN and infinity count as.
fn rdr2_luminance(colour: vec3f) -> f32 {
    let least = rdr2_bands().z;
    let l = dot(colour, vec3f(0.2125, 0.7154, 0.0721));
    return select(max(l, least), least, !(l == l) || abs(l) >= 3.0e38);
}

// Whether a pixel is in RDR2's spot meter.
fn rdr2_metered(pixel: vec2u, size: vec2u) -> bool {
    let at = vec2f(pixel);
    let span = rdr2_spot_meter() * vec4f(vec2f(size), vec2f(size));
    return all(at >= span.xy) && all(at < span.zw);
}

// A pixel's luminance, least and most: over the spot meter, the least and the most besides the sum; none outside it.
fn meter_pixel(pixel: vec2u, size: vec2u) -> vec3f {
    if (rdr2_metered(pixel, size)) {
        return vec3f(rdr2_luminance(textureLoad(hdr_frame, vec2i(pixel), 0).rgb));
    }
    return vec3f(0.0, 3.4e38, 0.0);
}

// The spot meter's least, most and mean for its histogram, the histogram emptied; its exposure follows it.
fn meter(local: u32, size: vec2u, sum: f32, least: f32, most: f32) -> bool {
    atomicStore(&rdr2_meter.bins[local], 0u);
    if (local == 0u) {
        let span = (rdr2_spot_meter().zw - rdr2_spot_meter().xy) * vec2f(size);
        rdr2_meter.pixels = max(span.x, 0.0) * max(span.y, 0.0);
        rdr2_meter.least = least;
        rdr2_meter.most = most;
        rdr2_meter.mean = sum / max(rdr2_meter.pixels, 1.0);
    }
    return true;
}

// RDR2's histogram (ComputeSceneHistogramCS): each spot-metered pixel in its bin, 255 ln(L / least) / ln(most / least).
@compute @workgroup_size(16, 16)
fn cs_rdr2_histogram(@builtin(global_invocation_id) id: vec3u, @builtin(local_invocation_index) local: u32) {
    atomicStore(&tile_bins[local], 0u);
    workgroupBarrier();
    let size = textureDimensions(hdr_frame, 0);
    if (id.x < size.x && id.y < size.y && rdr2_metered(id.xy, size)) {
        let least = max(rdr2_meter.least, 1e-30);
        let span = log(rdr2_meter.most / least);
        let l = rdr2_luminance(textureLoad(hdr_frame, vec2i(id.xy), 0).rgb);
        var bin = 0u;
        if (span > 0.0) {
            bin = u32(clamp(log(l / least) / span * 255.0, 0.0, 255.0));
        }
        atomicAdd(&tile_bins[bin], 1u);
    }
    workgroupBarrier();
    let counted = atomicLoad(&tile_bins[local]);
    if (counted > 0u) {
        atomicAdd(&rdr2_meter.bins[local], counted);
    }
}

// RDR2's metered luminance and its exposure (ComputeAverageLuminanceFromHistogramCS, then PS_CalculateExposure): its
// bins taken darkest first, each at least (most / least)^(bin / 255), the lowlights' share of the pixels, then the
// middle's, the highlights' last; the middle's mean, and the cube's, are what the exposure's worked out from.
@compute @workgroup_size(1)
fn cs_rdr2_exposure() {
    // The pixels the histogram counted (the spot meter's within the frame); none metered keeps the exposure as it was.
    var pixels = 0.0;
    for (var bin = 0u; bin < 256u; bin++) {
        pixels += f32(atomicLoad(&rdr2_meter.bins[bin]));
    }
    if (pixels < 1.0) {
        return;
    }
    let least = max(rdr2_meter.least, 1e-30);
    let most = max(rdr2_meter.most, least);
    let lows = round(pixels * rdr2_bands().x);
    let highs = round(pixels * rdr2_bands().y);
    let middles = round(pixels - (lows + highs));
    let below_highs = lows + middles;
    var before = 0.0;
    var middle = 0.0;
    for (var bin = 0u; bin < 256u; bin++) {
        var count = f32(atomicLoad(&rdr2_meter.bins[bin]));
        let value = clamp(least * pow(max(most / least, 0.0), f32(bin) / 255.0), least, most);
        // The lowlights' first, then the middle's from what's left.
        let low = clamp(lows - before, 0.0, count);
        count -= low;
        let mid = clamp(below_highs - (before + low), 0.0, count);
        middle += mid * value;
        before += f32(atomicLoad(&rdr2_meter.bins[bin]));
    }
    let metered = select(0.0, middle / middles, middles > 0.0);
    // The cube's luminance: the mean of its faces', each at least the least.
    var cube = 0.0;
    for (var face = 1; face < 7; face++) {
        cube += rdr2_luminance(rdr2_cube[face].rgb) / 6.0;
    }
    let target_stops = rdr2_target_exposure(metered, cube);
    measured[0] = metered;
    measured[1] = rdr2_adapted_exposure(measured[1], target_stops);
    measured[2] = target_stops;
    measured[3] = cube;
}

// RDR2's target (PS_CalculateExposure): its curve blended with its blend curve by the weight, then with its curve for
// the cube's luminance by the cubemap amount, plus its tweak, in its range.
fn rdr2_target_exposure(metered: f32, cube: f32) -> f32 {
    let curve = exposure_settings.curve;
    let main = rdr2_curve(curve, metered);
    var blended = main + (rdr2_curve(rdr2_blend_curve(), metered) - main) * rdr2_exposure().x;
    blended += (rdr2_curve(curve, cube) - blended) * rdr2_exposure().z;
    return clamp(blended + rdr2_exposure().y, exposure_settings.range.x, exposure_settings.range.y);
}

// RDR2's curve for a luminance: scale ln(L + horizontal offset) + vertical offset - 10 + bending L.
fn rdr2_curve(curve: vec4f, luminance: f32) -> f32 {
    return curve.x * log(max(luminance + curve.z, 1e-30)) + curve.y - 10.0 + curve.w * luminance;
}

// Its adaptation (PS_CalculateExposure's): last frame's exposure moved towards the target, the step at least the least
// and at most the most, the target at once at the threshold, or on a reset; kept in the range.
fn rdr2_adapted_exposure(previous: f32, target_stops: f32) -> f32 {
    let range = exposure_settings.range;
    let dt = exposure_settings.mode.z;
    if (exposure_settings.mode.y > 0.5 || dt <= 0.0 || !(previous == previous) || abs(previous) > 1e6) {
        return target_stops;
    }
    let adaptation = exposure_settings.adaptation;
    let multiplier = saturate(adaptation.x * dt) / dt;
    let gap = target_stops - previous;
    let step = clamp(abs(gap) * multiplier, adaptation.z, adaptation.y);
    if (step <= adaptation.w || gap == 0.0) {
        return clamp(target_stops, range.x, range.y);
    }
    let moved = previous + sign(gap) * step * dt;
    return clamp(select(min(moved, target_stops), max(moved, target_stops), gap < 0.0), range.x, range.y);
}
