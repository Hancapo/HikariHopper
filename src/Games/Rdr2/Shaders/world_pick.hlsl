// Red Dead Redemption 2's cut-outs in the world's picking: their holes aren't them, what's behind is picked; and its
// decals, picked where they show. Put after World/world_pick.hlsl and Rdr2/cutout.hlsl.

// The start of Rdr2/material.hlsl's MaterialUniforms, as Rdr2/world_shadow.hlsl reads it, for the cut-outs' test.
struct Rdr2PickMaterial {
    float4 base_colour_factor;
    float4 surface;
    float4 emission_alpha_layers;
    float4 decal_opacity;
    uint4 flags;
};

#ifdef HH_INDIRECT
ConstantBuffer<Rdr2PickMaterial> materialHeap[] : register(b0, space110);
#define material materialHeap[materialBase + 1]
#else
ConstantBuffer<Rdr2PickMaterial> material : register(b0, space2);
#endif
static const SamplerState material_sampler = samplers[samplerIndices1[1]];
MATERIAL_TEXTURE(base_texture, 2);

// A cut-out's holes aren't it: what's behind them is picked.
uint4 fs_world_pick_masked(PickOutput input) : SV_Target0
{
    uint4 hit = picked(input.position, input.source, input.offset);
    float alpha = base_texture.Sample(material_sampler, input.uv).a * material.base_colour_factor.a;
    if (((material.flags.w >> 3u) & 3u) == 2u) {
        alpha *= input.alpha;
    }
    if (!rdr2_cutout_picks(alpha, material.flags.w, material.emission_alpha_layers.y)) {
        discard;
    }
    return hit;
}

// How much a decal shows, as Rdr2/material.hlsl draws it: its base colour's alpha, by its vertices' where they carry
// it (an edge faded out), by its opacity.
float rdr2_decal_coverage(PickOutput input)
{
    float alpha = base_texture.Sample(material_sampler, input.uv).a * material.base_colour_factor.a;
    if (((material.flags.w >> 3u) & 3u) == 2u) {
        alpha *= input.alpha;
    }
    return alpha * material.decal_opacity.x;
}

// A decal is picked where it shows, at a quarter or more; what it lies on elsewhere.
uint4 fs_world_pick_decal(PickOutput input) : SV_Target0
{
    uint4 hit = picked(input.position, input.source, input.offset);
    if (rdr2_decal_coverage(input) < 0.25) {
        discard;
    }
    return hit;
}

// A model of decals alone is outlined where they show, as they're picked.
float4 fs_world_mask_decal(PickOutput input) : SV_Target0
{
    if (rdr2_decal_coverage(input) < 0.25) {
        discard;
    }
    return float4(1.0, 0.0, 0.0, 1.0);
}
