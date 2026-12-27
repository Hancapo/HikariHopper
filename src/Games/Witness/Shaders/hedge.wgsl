// A hedge, or moss: layers of itself stacked along its normals (WitnessScene). The vertices' red says where it grows; their
// alpha, how far under the top it grows there each layer is, a half for level with it; and their green which layer that is,
// darker the lower it is.
fn witness_shade(input: WitnessVaryings, front: bool) -> vec4f {
    let texel = textureSample(colour_map0, material_sampler, input.uv.xy);
    let under = 2.0 * input.colour.a - 1.0;
    // Whole well under its top, and leaf by leaf towards it.
    if (under < 0.985 && texel.a + under < 1.0) { discard; }
    let normal = witness_unpack_normal(textureSample(normal_map0, material_sampler, input.uv.xy));
    let pixel = witness_pixel(input, normal, 1.0);
    let sun = witness_sunlight(input.relative, pixel.ground) * saturate(dot(pixel.normal, witness_sun())) * 0.78;
    let baked = pixel.baked * witness_probe_ratio(pixel, witness_probe_fade(input.relative)) * 0.39 * (1.0 + saturate(dot(pixel.normal, pixel.ground)));
    return vec4f(texel.rgb * pixel.tint.rgb * (0.5 + 0.6 * input.colour.g) * (sun + baked + pixel.tint.w), 1.0);
}
