fn witness_shade(input: WitnessVaryings, front: bool) -> vec4f {
    let texel = textureSample(colour_map0, material_sampler, input.uv.xy);
    let normal = witness_unpack_normal(textureSample(normal_map0, material_sampler, input.uv.xy));
    let pixel = witness_pixel(input, normal, 1.0);
    return vec4f(witness_lit(input, pixel, texel), saturate(1.0 - material.foliage.x) * texel.a);
}
