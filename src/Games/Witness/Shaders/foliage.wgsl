// Leaves, lit through from behind.
fn witness_shade(input: WitnessVaryings, front: bool) -> vec4f {
    let texel = textureSample(colour_map0, material_sampler, input.uv.xy);
    if (witness_is_blade(input)) {
        return witness_blade_shade(input, texel);
    }
    if (witness_card_alpha(input, texel.a) < 0.4) { discard; }
    let normal = witness_unpack_normal(textureSample(normal_map0, material_sampler, input.uv.xy));
    let pixel = witness_pixel(input, normal, select(-1.0, 1.0, front));
    let facing = dot(pixel.normal, witness_sun());
    let through = select(0.2 + 0.8 * facing, 0.5 * (0.4 - 0.6 * facing), facing < 0.0);
    // Leaves shadow each other however they face.
    let sun = witness_sunlight(input.relative, witness_sun()) * through * 0.451306;
    let baked = pixel.baked * witness_probe_ratio(pixel, witness_probe_fade(input.relative)) * 0.39 * (1.0 + saturate(dot(pixel.normal, pixel.ground)));
    return vec4f(texel.rgb * pixel.tint.rgb * (sun + baked), 1.0);
}
