// Watch Dogs' grade for Post/tonemap.wgsl (watchdogs/tonemap): posteffect_composite.fx's filmic curve leaves linear
// colour, which its colour remap (an identity in clear weather) and its neutral grading keep, for an sRGB target.
// Put after Post/tonemap.wgsl.

fn grade_filter(y: f32) -> vec3f {
    return vec3f(1.0);
}

fn grade(mapped: vec3f, hdr: vec3f) -> vec3f {
    return mapped;
}
