// A grate, a net, a fence: a solid surface cut out by its blend map and its vertices' alpha.
fn witness_shade(input: WitnessVaryings, front: bool) -> vec4f {
    if (saturate(textureSample(blend_map0, material_sampler, input.uv.xy).r + 2.0 * input.colour.a - 1.0) < 0.5) { discard; }
    let albedo = textureSample(colour_map0, material_sampler, input.uv.xy);
    let normal = witness_unpack_normal(textureSample(normal_map0, material_sampler, input.uv.xy));
    return vec4f(witness_lit(input, witness_pixel(input, normal, 1.0), albedo), 1.0);
}
