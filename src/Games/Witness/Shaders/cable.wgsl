// A power cable, lit along itself while it carries power.
fn witness_shade(input: WitnessVaryings, front: bool) -> vec4f {
    let albedo = textureSample(colour_map0, material_sampler, input.uv.xy);
    let normal = witness_unpack_normal(textureSample(normal_map0, material_sampler, input.uv.xy));
    var pixel = witness_pixel(input, normal, 1.0);
    pixel.tint.w = 0.0;
    return vec4f(witness_lit(input, pixel, albedo), 1.0);
}
