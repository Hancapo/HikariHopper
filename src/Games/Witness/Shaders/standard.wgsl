fn witness_shade(input: WitnessVaryings, front: bool) -> vec4f {
    let albedo = textureSample(colour_map0, material_sampler, input.uv.xy);
    let normal = witness_unpack_normal(textureSample(normal_map0, material_sampler, input.uv.xy));
    return vec4f(witness_lit(input, witness_pixel(input, normal, 1.0), albedo), 1.0);
}
