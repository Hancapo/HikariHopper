// The engine's grade for Post/tonemap.wgsl (post/tonemap): no filter before the exposure, and after the tone map the
// game's gamma (PS_Composite's), in the window's sRGB. Put after Post/tonemap.wgsl.

fn grade_filter(y: f32) -> vec3f {
    return vec3f(1.0);
}

fn grade(mapped: vec3f, hdr: vec3f) -> vec3f {
    return to_target(game_gamma(mapped));
}
