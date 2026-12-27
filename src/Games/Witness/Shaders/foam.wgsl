// The foam laid over the sea by the shore's own decals, as white as the shore's: the blend map says where.
fn witness_shade(input: WitnessVaryings, front: bool) -> vec4f {
    let mask = textureSample(blend_map0, material_sampler, input.uv.xy + vec2f(0.0, material.specular.w * witness.wind.w)).r * input.colour.r;
    let baked = select(witness.default_light.rgb, witness_baked(witness_placement(input.placement), input.uv.zw), material.flags.x > 0.5);
    let sun = witness_sunlight(input.relative, vec3f(0.0, 0.0, 1.0)) * saturate(witness_sun().z);
    return vec4f(0.2 * (baked + 0.7 * sun), smoothstep(0.085, 0.1, mask * 0.5));
}
