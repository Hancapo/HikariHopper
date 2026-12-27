// GTA V's cut-outs in the world's picking: their holes aren't them, what's behind is picked, where the alpha is under
// their reference (hair's, at half); and its decals, picked (and outlined) where they show, as Gta5/surface.hlsl's decal
// alpha has them: the diffuse map's, by the vertex alpha for the decal shaders, and for a night-only decal by the
// day/night balance (the pick asset's id.y); decal_dirt's, the map's channels its mask takes, by the vertex alpha.
// Put after World/world_pick.hlsl.

// Gta5/surface.hlsl's Material, as far as its decal's kind and mask, decal (the 31st): the alpha reference is extra.x (the fourth); whether the
// vertex alpha is a decal's, parallax_global.y (the nineteenth); whether a decal is night-only, environment.z (the 26th).
struct GtaPickMaterial {
    float4 values[31];
};

#ifdef HH_INDIRECT
ConstantBuffer<GtaPickMaterial> materialHeap[] : register(b0, space110);
#define material materialHeap[materialBase + 1]
#else
ConstantBuffer<GtaPickMaterial> material : register(b0, space2);
#endif
static const SamplerState surface_sampler = samplers[samplerIndices1[1]];
MATERIAL_TEXTURE(diffuse_map, 2);

uint4 fs_world_pick_masked(PickOutput input) : SV_Target0
{
    uint4 hit = picked(input.position, input.source, input.offset);
    if (diffuse_map.Sample(surface_sampler, input.uv).a < min(material.values[3].x, 128.5 / 255.0)) {
        discard;
    }
    return hit;
}

// How much a decal shows, as it's drawn.
float gta_decal_coverage(PickOutput input)
{
    float4 map = diffuse_map.Sample(surface_sampler, input.uv);
    float alpha = (material.values[30].x > 2.5 ? saturate(dot(map.rgb, material.values[30].yzw)) : map.a);
    if (material.values[18].y > 0.5) {
        alpha *= input.alpha;
        if (material.values[25].z > 0.5) {
            alpha *= asfloat(pick_asset.id.y);
        }
    }
    return alpha;
}

// A decal is picked where it shows, at a quarter or more; what it lies on elsewhere.
uint4 fs_world_pick_decal(PickOutput input) : SV_Target0
{
    uint4 hit = picked(input.position, input.source, input.offset);
    if (gta_decal_coverage(input) < 0.25) {
        discard;
    }
    return hit;
}

// A model of decals alone is outlined where they show, as they're picked.
float4 fs_world_mask_decal(PickOutput input) : SV_Target0
{
    if (gta_decal_coverage(input) < 0.25) {
        discard;
    }
    return float4(1.0, 0.0, 0.0, 1.0);
}
