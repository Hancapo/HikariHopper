fn witness_shade(input: WitnessVaryings, front: bool) -> vec4f {
    let uv = input.uv.xy + vec2f(0.0, material.specular.w * witness.wind.w);
    let texel = textureSample(colour_map0, material_sampler, uv);
    let normal = witness_unpack_normal(textureSample(normal_map0, material_sampler, uv));
    return vec4f(witness_lit(input, witness_pixel(input, normal, 1.0), texel), 1.0);
}
