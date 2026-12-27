// The Witness' grade for Post/tonemap.wgsl (witness/tonemap): its filmic curve on the brightest channel, which keeps the
// hue; its bloom over that; its colour table; and its vignette. Put after Post/tonemap.wgsl.

@group(1) @binding(4) var witness_table: texture_3d<f32>;

fn grade_filter(y: f32) -> vec3f {
    return vec3f(1.0);
}

fn witness_curve(t: f32) -> f32 {
    return filmic(vec3f(t), light.filmic_bright0, light.filmic_bright1).x;
}

// The curve over an exposed colour, by its brightest channel.
fn witness_curved(exposed: vec3f) -> vec3f {
    let top = max(0.01, max(exposed.r, max(exposed.g, exposed.b)));
    return exposed * witness_curve(2.0 * top) / (witness_curve(light.filmic_bright1.z) * top);
}

fn grade(mapped: vec3f, hdr: vec3f) -> vec3f {
    var colour = witness_curved(min(hdr * exp2(frame_mean[1]), vec3f(1024.0)));
    // The game blooms the frame at a tenth of its exposure, and adds this much of it.
    colour += 0.743802 * witness_curved(min(grade_bloom * 0.1, vec3f(1024.0)));
    let size = vec3f(textureDimensions(witness_table));
    let at = pow(saturate(colour), vec3f(1.0 / 2.2)) * (size - 1.0) / size + 0.5 / size;
    colour = pow(textureSampleLevel(witness_table, bloom_sampler, at, 0.0).rgb, vec3f(2.2));
    let corner = grade_uv * 2.0 - 1.0;
    colour *= 1.0 - 0.801653 * smoothstep(0.6, 2.0, dot(corner, corner));
    return to_target(pow(saturate(colour), vec3f(1.0 / 2.2)));
}
