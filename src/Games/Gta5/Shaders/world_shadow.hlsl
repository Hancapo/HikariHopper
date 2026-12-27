// GTA V's cut-outs into the sun's shadow, where their diffuse alpha passes the cascades' test, as Scene/shadow.hlsl's
// fs_shadow_masked has them; a tree's moved first as the game's tree shaders move them into the cascades, and cut by
// their test. Put after World/world_shadow.hlsl and Gta5/trees.hlsl.

// Gta5/surface.hlsl's Material, what of it is read: the trees' settings.
struct ShadowMaterial {
    float4 specular;
    float4 mask;
    float4 options;
    float4 extra;
    float4 between[22];
    float4 tree;
    float4 tree_shade;
    float4 tree_size;
    float4 tree_normal;
};

#ifdef HH_INDIRECT
ConstantBuffer<ShadowMaterial> materialHeap[] : register(b0, space110);
#define material materialHeap[materialBase + 1]
#else
ConstantBuffer<ShadowMaterial> material : register(b0, space2);
#endif
static const SamplerState surface_sampler = samplers[samplerIndices1[1]];
MATERIAL_TEXTURE(diffuse_map, 2);

// A placement's cut-out caster: a tree's vertex moved in its model's space, across the cascade's view, then placed.
MaskedOutput vs_gta_world_shadow_masked(float3 position : LOC0, float4 tangent : LOC2, float2 uv : LOC3, float2 uv1 : LOC4, float4 colour : LOC5, float2 uv2 : LOC7, uint source_index : LOC8)
{
    MaskedOutput output = (MaskedOutput)0;
    float3 place = position;
    output.uv = uv;
    output.alpha = colour.a;
    if (material.tree.x > 0.5) {
        WorldInstance instance = load_instance(source_index);
        TreeSettings settings = MakeTreeSettings(material.tree, material.tree_shade, material.tree_size, material.tree_normal);
        float3x3 axes = float3x3(instance.m0.xyz, instance.m1.xyz, instance.m2.xyz);
        TreeVertex caster = tree_caster(settings, position, tangent, uv, uv1, uv2, axes, tree_shadow_view(shadow_view.transformMatrix));
        place = caster.position;
        output.uv = caster.uv;
    }
    output.position = caster_position(place, source_index);
    return output;
}

void fs_world_shadow_masked(MaskedOutput input)
{
    float alpha = diffuse_map.Sample(surface_sampler, input.uv).a;
    bool tree = material.tree.x > 0.5;
    if ((tree ? !tree_casts(alpha) : !cut_out_casts(alpha))) {
        discard;
    }
}
