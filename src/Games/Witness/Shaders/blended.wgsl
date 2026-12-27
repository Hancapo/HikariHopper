// Two layers, the second where the vertices' alpha passes the blend map.
fn witness_shade(input: WitnessVaryings, front: bool) -> vec4f {
    let uv = input.uv.xy;
    let blend = saturate((input.colour.a - textureSample(blend_map0, material_sampler, uv).r) / max(0.001, material.blend.x) + 0.5);
    let albedo = mix(textureSample(colour_map0, material_sampler, uv), textureSample(colour_map1, material_sampler, uv), blend);
    let normal = witness_unpack_normal(textureSample(normal_map0, material_sampler, uv));
    return vec4f(witness_lit(input, witness_pixel(input, normal, 1.0), albedo), 1.0);
}
