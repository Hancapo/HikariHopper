// The Witness' plants into the sun's shadow, where their colour maps keep them. Put after World/world_shadow.wgsl.
@group(1) @binding(1) var material_sampler: sampler;
@group(1) @binding(2) var colour_map0: texture_2d<f32>;

@fragment
fn fs_world_shadow_masked(input: MaskedOutput) {
    if (textureSample(colour_map0, material_sampler, input.uv).a < 0.4) { discard; }
}
