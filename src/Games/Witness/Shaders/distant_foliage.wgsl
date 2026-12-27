fn witness_shade(input: WitnessVaryings, front: bool) -> vec4f {
    if (textureSample(colour_map0, material_sampler, input.uv.xy).r < 0.4) { discard; }
    let light = input.colour.rgb * (0.2 + 0.8 * input.colour.a);
    return vec4f(light * light * 16.0, 1.0);
}
