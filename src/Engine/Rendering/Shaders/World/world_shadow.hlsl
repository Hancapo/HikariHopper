// The sun's shadow of a game's world (after RedFury's vs_world_shadow): each streamed asset's casters drawn once per
// placement into a cascade, their depth alone; cut-outs through their game's alpha test (each
// game's, put after this). Standalone: the cascade's view, and the asset's placements
// (World/world_instances.hlsl, put before this).

struct ShadowView {
    // From the world to the cascade's clip space: the cascade's view, after the move to the camera it was fitted for.
    float4x4 transformMatrix;
    // That camera, where a plant's fade is measured from.
    float4 origin;
};

ConstantBuffer<ShadowView> shadow_view : register(b0, space1);

float4 caster_position(float3 position, uint source_index)
{
    WorldInstance instance = load_instance(source_index);
    float fade = grass_fade_from(instance, shadow_view.origin.xyz);
    return mul((mul(float4(position * fade, 1.0), instance_model(instance))), shadow_view.transformMatrix);
}

// Solid casters: depth alone, no fragment stage.
float4 vs_world_shadow(float3 position : LOC0, float2 uv2 : LOC7, uint source_index : LOC8) : SV_Position
{
    return caster_position(instance_position(load_instance(source_index), position, uv2), source_index);
}

struct MaskedOutput {
    float4 position : SV_Position;
    float2 uv : LOC0;
    float alpha : LOC1;
};

MaskedOutput vs_world_shadow_masked(float3 position : LOC0, float2 uv : LOC3, float4 colour : LOC5, uint source_index : LOC8)
{
    MaskedOutput output = (MaskedOutput)0;
    output.position = caster_position(position, source_index);
    output.uv = uv;
    output.alpha = colour.a;
    return output;
}
