// GTA V's cut-out (masked) surfaces into the key light's shadow map (Scene/shadow.hlsl's view): they read their diffuse
// map and cast only where the game's shadow pass keeps them. A tree's cut-outs are moved first as the game's tree shaders
// move them into the cascades. Put after Gta5/trees.hlsl and Scene/shadow.hlsl.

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

ConstantBuffer<ShadowMaterial> material : register(b0, space2);
static const SamplerState surface_sampler = samplers[samplerIndices1[1]];
Texture2D<float4> diffuse_map : register(t2, space2);

struct MaskedOutput {
    float4 position : SV_Position;
    float2 uv : LOC0;
};

MaskedOutput vs_shadow_masked(float3 position : LOC0, float4 tangent : LOC2, float2 uv : LOC3, float2 uv1 : LOC4, float2 uv2 : LOC7)
{
    MaskedOutput output = (MaskedOutput)0;
    float3 place = position;
    output.uv = uv;
    if (material.tree.x > 0.5) {
        TreeSettings settings = MakeTreeSettings(material.tree, material.tree_shade, material.tree_size, material.tree_normal);
        float3x3 unplaced = float3x3(float3(1.0, 0.0, 0.0), float3(0.0, 1.0, 0.0), float3(0.0, 0.0, 1.0));
        TreeVertex caster = tree_caster(settings, position, tangent, uv, uv1, uv2, unplaced, tree_shadow_view(shadow_view.transformMatrix));
        place = caster.position;
        output.uv = caster.uv;
    }
    output.position = mul(float4(place, 1.0), shadow_view.transformMatrix);
    return output;
}

// A cut-out casts by the cascades' test for cut-outs, hair as the rest; a tree by their own test for trees.
void fs_shadow_masked(MaskedOutput input)
{
    float alpha = diffuse_map.Sample(surface_sampler, input.uv).a;
    bool tree = material.tree.x > 0.5;
    if ((tree ? !tree_casts(alpha) : !cut_out_casts(alpha))) {
        discard;
    }
}
