// Red Dead Redemption 2's cut-outs into the sun's shadow, where the game's cascades keep them (Rdr2/cutout.hlsl's
// rdr2_cutout_casts). Put after World/world_shadow.hlsl and Rdr2/cutout.hlsl.

// The start of Rdr2/material.hlsl's MaterialUniforms: base_colour_factor, surface, emission_alpha_layers, decal_opacity,
// flags.
struct Rdr2ShadowMaterial {
    float4 base_colour_factor;
    float4 surface;
    float4 emission_alpha_layers;
    float4 decal_opacity;
    uint4 flags;
};

#ifdef HH_INDIRECT
ConstantBuffer<Rdr2ShadowMaterial> materialHeap[] : register(b0, space110);
#define material materialHeap[materialBase + 1]
#else
ConstantBuffer<Rdr2ShadowMaterial> material : register(b0, space2);
#endif
static const SamplerState material_sampler = samplers[samplerIndices1[1]];
MATERIAL_TEXTURE(base_texture, 2);

void fs_world_shadow_masked(MaskedOutput input)
{
    float alpha = base_texture.Sample(material_sampler, input.uv).a * material.base_colour_factor.a;
    if (((material.flags.w >> 3u) & 3u) == 2u) {
        alpha *= input.alpha;
    }
    if (!rdr2_cutout_casts(alpha, material.flags.w, material.emission_alpha_layers.y)) {
        discard;
    }
}
