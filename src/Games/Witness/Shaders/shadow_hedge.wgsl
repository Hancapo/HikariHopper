// The Witness' hedges and moss into the sun's shadow, as hedge.wgsl cuts them out. Put after World/world_shadow.wgsl.
@group(1) @binding(1) var material_sampler: sampler;
@group(1) @binding(2) var colour_map0: texture_2d<f32>;

@fragment
fn fs_world_shadow_masked(input: MaskedOutput) {
    let under = 2.0 * input.alpha - 1.0;
    if (under < 0.985 && textureSample(colour_map0, material_sampler, input.uv).a + under < 1.0) { discard; }
}
