// The Witness' plants into the sun's shadow, where their colour maps keep them. Put after World/world_shadow.hlsl.
static const SamplerState material_sampler = samplers[samplerIndices1[1]];
MATERIAL_TEXTURE(colour_map0, 2);

void fs_world_shadow_masked(MaskedOutput input)
{
    if (colour_map0.Sample(material_sampler, input.uv).a < 0.4) { discard; }
}
