// The engine's meter for Post/exposure.wgsl (post/exposure): each pixel's luminance (frame_pixel), the mean of them all,
// and the exposure worked out from it there. Put after Post/exposure.wgsl.

fn meter_pixel(pixel: vec2u, size: vec2u) -> vec3f {
    return vec3f(frame_pixel(pixel, size));
}

fn meter(local: u32, size: vec2u, sum: f32, least: f32, most: f32) -> bool {
    return false;
}
