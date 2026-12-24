// Watch Dogs' meter for Post/exposure.wgsl (watchdogs/exposure): its auto exposure from a histogram of 32 bins, spaced
// evenly in stops from a five hundredth of the white point up to it. The mean of the bins, each taken at its upper
// edge, against the preset's target luminance gives the scale, kept in the preset's range and eased towards by its
// speed. The scene is already lit by the preset's own exposure. Put after Post/exposure.wgsl.

const WD_BINS: f32 = 31.0;

// The preset's target luminance, least and most stops, and speed; then its white point and the viewer's tweak.
fn wd_auto_exposure() -> vec4f {
    return exposure_settings.game[0];
}

fn meter_pixel(pixel: vec2u, size: vec2u) -> vec3f {
    let white = exposure_settings.game[1].x;
    let low = log2(white * 0.002);
    let step = (log2(white) - low) / WD_BINS;
    let luminance = max(frame_luminance(textureLoad(hdr_frame, vec2i(pixel), 0).rgb), 1e-6);
    let bin = clamp(ceil((log2(luminance) - low) / step), 0.0, WD_BINS);
    return vec3f(exp2(low + bin * step));
}

fn meter(local: u32, size: vec2u, sum: f32, least: f32, most: f32) -> bool {
    if (local == 0u) {
        let settings = wd_auto_exposure();
        let tweak = exposure_settings.game[1].y;
        let mean = sum / f32(size.x * size.y);
        let scale = clamp(settings.x / max(mean, 1e-6), exp2(settings.y), exp2(settings.z));
        let previous = exp2(measured[1] - tweak);
        let dt = exposure_settings.mode.z;
        var eased = mix(previous, scale, saturate(settings.w * dt));
        if (exposure_settings.mode.y > 0.5 || dt <= 0.0 || !(previous == previous) || previous > 1e6) {
            eased = scale;
        }
        measured[0] = mean;
        measured[1] = log2(eased) + tweak;
        measured[2] = log2(scale) + tweak;
    }
    return true;
}
