// The Witness' meter for Post/exposure.wgsl (witness/exposure): the mean of the square roots of the frame's light, the
// middle of the frame counting most, squared again; the frame is brought to the key value over it, eased towards as the
// game does and within its own bounds. Put after Post/exposure.wgsl.

fn meter_pixel(pixel: vec2u, size: vec2u) -> vec3f {
    let at = (vec2f(pixel) + 0.5) / vec2f(size) * 2.0 - 1.0;
    let colour = textureLoad(hdr_frame, vec2i(pixel), 0).rgb;
    let bright = dot(colour, vec3f(0.299, 0.587, 0.114));
    let counted = select(0.0, min(bright, 1000.0), bright == bright);
    return vec3f(sqrt(3.0 * counted * (1.0 - saturate(dot(at, at)))));
}

fn meter(local: u32, size: vec2u, sum: f32, least: f32, most: f32) -> bool {
    if (local == 0u) {
        // The key, how fast it eases, and the least and most it adapts to; then the viewer's tweak.
        let settings = exposure_settings.game[0];
        let tweak = exposure_settings.game[1].x;
        let mean = sum / f32(size.x * size.y);
        let wanted = saturate(mean * mean);
        let previous = settings.x / exp2(measured[1] - tweak);
        let dt = exposure_settings.mode.z;
        var adapted = mix(previous, wanted, 1.0 - exp(-dt * settings.y));
        if (exposure_settings.mode.y > 0.5 || dt <= 0.0 || !(previous == previous)) {
            adapted = wanted;
        }
        measured[0] = mean * mean;
        measured[1] = log2(settings.x / clamp(adapted, settings.z, settings.w)) + tweak;
        measured[2] = log2(settings.x / clamp(wanted, settings.z, settings.w)) + tweak;
    }
    return true;
}
