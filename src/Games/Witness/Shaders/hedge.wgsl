// A clipped hedge.
fn witness_shade(input: WitnessVaryings, front: bool) -> vec4f {
    let texel = textureSample(colour_map0, material_sampler, input.uv.xy);
    let normal = witness_unpack_normal(textureSample(normal_map0, material_sampler, input.uv.xy));
    let pixel = witness_pixel(input, normal, 1.0);
    let sun = witness_sunlight(input.relative, pixel.ground) * saturate(dot(pixel.normal, witness_sun())) * 0.78;
    let baked = pixel.baked * witness_probe_ratio(pixel, witness_probe_fade(input.relative)) * 0.39 * (1.0 + saturate(dot(pixel.normal, pixel.ground)));
    return vec4f(texel.rgb * pixel.tint.rgb * 1.1 * (sun + baked + pixel.tint.w), 1.0);
}
