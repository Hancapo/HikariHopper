// The coloured water the swamp's machines stand in: what's behind it bent by its bumps and lost into its colour.
fn witness_vertex(position: vec3f, colour: vec4f, middle: vec3f) -> vec3f {
    return position;
}

fn witness_shade(input: WitnessVaryings, front: bool) -> vec4f {
    let tint = witness_colour(witness_placement(input.placement));
    if (witness.sun.w < 0.5) {
        return vec4f(8.0 * tint.rgb, 0.5);
    }
    let shift = material.foliage.w * witness.wind.w;
    let bend = 0.0625 * normalize(witness_unpack_normal(textureSample(normal_map0, material_sampler, 0.5 * input.uv.xy - shift))
        + witness_unpack_normal(textureSample(normal_map0, material_sampler, 0.5 * input.uv.xy + vec2f(shift, 0.0)))).xy;
    let screen = witness_screen(input);
    let straight = witness_depth(screen) - input.position.w;
    let bent = witness_depth(screen + bend * saturate(8.0 * straight)) - input.position.w;
    let gap = clamp(select(straight, bent, bent > 0.0), 0.0, 12.0) * 0.1 * tint.w;
    let behind = water_background_at(vec2i(saturate(screen + bend * saturate(8.0 * bent)) * water_viewport()));
    return vec4f(mix(behind, 8.0 * tint.rgb, 1.0 - exp2(-0.765535 * gap * gap)), 1.0);
}
