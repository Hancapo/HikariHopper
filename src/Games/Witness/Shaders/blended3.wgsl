// Three layers, each as strong as its vertex colour times its blend map; each can take the island's colours.
fn witness_shade(input: WitnessVaryings, front: bool) -> vec4f {
    let uv = input.uv.xy;
    let sharp = 1.0 / max(0.001, material.blend.x);
    let weights = input.colour.rgb * vec3f(textureSample(blend_map0, material_sampler, uv).r, textureSample(blend_map1, material_sampler, uv).r,
        textureSample(blend_map2, material_sampler, uv).r);
    let second = saturate((weights.y - weights.x) / max(weights.x + weights.y, 1e-5) * sharp + 0.5);
    let top = max(weights.x, weights.y);
    let third = saturate((weights.z - top) / max(top + weights.z, 1e-5) * sharp + 0.5);
    let share = vec3f((1.0 - third) * (1.0 - second), (1.0 - third) * second, third);
    let texel0 = textureSample(colour_map0, material_sampler, uv);
    let texel1 = textureSample(colour_map1, material_sampler, uv);
    let texel2 = textureSample(colour_map2, material_sampler, uv);
    let colour = witness_tinted(texel0.rgb, input.relative, material.mean0.rgb, material.tint.x) * share.x
        + witness_tinted(texel1.rgb, input.relative, material.mean1.rgb, material.tint.y) * share.y
        + witness_tinted(texel2.rgb, input.relative, material.mean2.rgb, material.tint.z) * share.z;
    let normal = witness_unpack_normal(textureSample(normal_map0, material_sampler, uv)) * share.x
        + witness_unpack_normal(textureSample(normal_map1, material_sampler, uv)) * share.y
        + witness_unpack_normal(textureSample(normal_map2, material_sampler, uv)) * share.z;
    let shine = dot(vec3f(texel0.a, texel1.a, texel2.a), share);
    return vec4f(witness_lit(input, witness_pixel(input, normal, 1.0), vec4f(colour, shine)), 1.0);
}
