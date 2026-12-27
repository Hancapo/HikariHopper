// The Witness' hedges and moss into the sun's shadow, as hedge.hlsl cuts them out. Put after World/world_shadow.hlsl.
static const SamplerState material_sampler = samplers[samplerIndices1[1]];
MATERIAL_TEXTURE(colour_map0, 2);

void fs_world_shadow_masked(MaskedOutput input)
{
    float under = 2.0 * input.alpha - 1.0;
    if (under < 0.985 && colour_map0.Sample(material_sampler, input.uv).a + under < 1.0) { discard; }
}
