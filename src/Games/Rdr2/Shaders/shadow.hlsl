// The key light's shadow of Red Dead Redemption 2's cut-out surfaces, as Gta5/shadow_masked.hlsl casts GTA V's: their depth where
// the game's cascades keep them (Rdr2/cutout.hlsl's rdr2_cutout_casts). Put after Rdr2/cutout.hlsl: the shadow's view,
// and the start of RDR2's material group.

struct ShadowView {
    float4x4 transformMatrix;
};

ConstantBuffer<ShadowView> shadow_view : register(b0, space1);

// The start of Rdr2/material.hlsl's MaterialUniforms: base_colour_factor, surface, emission_alpha_layers, decal_opacity,
// flags.
struct Rdr2ShadowMaterial {
    float4 base_colour_factor;
    float4 surface;
    float4 emission_alpha_layers;
    float4 decal_opacity;
    uint4 flags;
};

ConstantBuffer<Rdr2ShadowMaterial> material : register(b0, space2);
static const SamplerState material_sampler = samplers[samplerIndices1[1]];
Texture2D<float4> base_texture : register(t2, space2);

struct MaskedOutput {
    float4 position : SV_Position;
    float2 uv : LOC0;
    float alpha : LOC1;
};

MaskedOutput vs_rdr2_shadow(float3 position : LOC0, float2 uv : LOC3, float4 colour : LOC5)
{
    MaskedOutput output = (MaskedOutput)0;
    output.position = mul(float4(position, 1.0), shadow_view.transformMatrix);
    output.uv = uv;
    output.alpha = colour.a;
    return output;
}

void fs_rdr2_shadow(MaskedOutput input)
{
    float alpha = base_texture.Sample(material_sampler, input.uv).a * material.base_colour_factor.a;
    if (((material.flags.w >> 3u) & 3u) == 2u) {
        alpha *= input.alpha;
    }
    if (!rdr2_cutout_casts(alpha, material.flags.w, material.emission_alpha_layers.y)) {
        discard;
    }
}
