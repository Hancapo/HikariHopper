fn witness_shade(input: WitnessVaryings, front: bool) -> vec4f {
    let uv = input.uv.xy + vec2f(0.0, material.specular.w * witness.wind.w);
    let mask = textureSample(blend_map0, material_sampler, uv).r;
    let alpha = saturate((mask + input.colour.r - 1.0) / max(0.001, material.blend.x) + input.colour.r);
    let texel = textureSample(colour_map0, material_sampler, uv);
    let normal = witness_unpack_normal(textureSample(normal_map0, material_sampler, uv));
    let albedo = vec4f(witness_tinted(texel.rgb, input.relative, material.mean0.rgb, material.tint.x), texel.a);
    return vec4f(witness_lit(input, witness_pixel(input, normal, 1.0), albedo), alpha);
}
