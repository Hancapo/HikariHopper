uint pack_normal(float2 n)
{
    uint2 bits = asuint((int2)(round(clamp(n, -1, 1) * 32767.0)));
    return (bits.x & 0xffffu) | (bits.y << 16);
}

// What's under the pointer in a game's world, and the outline of what's picked: each placement drawn into an id target
// (its asset's number and its own), nearest first, cut-outs where their game's alpha test keeps them
// (each game's, put after this); and one placement's shape into Scene/outline.hlsl's mask. Put
// after Scene/scene.hlsl and World/world_instances.hlsl.

// The asset being drawn: its number, from 1 (0 is nothing).
struct PickAsset {
    uint4 id;
};

ConstantBuffer<PickAsset> pick_asset : register(b0, space3);

// A placement's vertex relative to the camera; grass isn't picked, so it's drawn as nothing.
float4 placed(float3 position, uint source_index)
{
    WorldInstance instance = load_instance(source_index);
    if (is_grass(instance)) {
        return float4(0.0, 0.0, 0.0, 1.0);
    }
    float3 world = (mul(float4(position, 1.0), instance_model(instance))).xyz - scene.origin.xyz;
    return mul(float4(world, 1.0), scene.view_projection);
}

struct PickOutput {
    float4 position : SV_Position;
    float2 uv : LOC0;
    float alpha : LOC1;
    nointerpolation uint source : LOC2;
    float3 offset : LOC3;
};

PickOutput vs_world_pick(float3 position : LOC0, float2 uv : LOC3, float4 colour : LOC5, float2 uv2 : LOC7, uint source_index : LOC8)
{
    PickOutput output = (PickOutput)0;
    WorldInstance instance = load_instance(source_index);
    float3 local = instance_position(instance, position, uv2);
    output.position = placed(local, source_index);
    // Leave out the translation so even a small face far from the world's origin has precise derivatives.
    output.offset = (mul(float4(local, 0.0), instance_model(instance))).xyz;
    output.uv = uv;
    output.alpha = colour.a;
    output.source = source_index;
    return output;
}

// The fourth word holds the face normal, not the smoothed lighting normal. Project the hemisphere with
// positive Z onto a disc. WorldSurface faces it toward the ray's starting point when it reads it back.
uint4 picked(float4 position, uint source, float3 offset)
{
    float3 n = normalize(cross(ddx(offset), ddy(offset)));
    float3 upper = (n.z < 0.0 ? -n : n);
    return uint4(pick_asset.id.x, source, asuint(position.z), pack_normal(upper.xy / (1.0 + upper.z)));
}

uint4 fs_world_pick(PickOutput input) : SV_Target0
{
    return picked(input.position, input.source, input.offset);
}

// The picked placement's shape, all of it, into the outline's mask.
float4 vs_world_mask(float3 position : LOC0, float2 uv2 : LOC7, uint source_index : LOC8) : SV_Position
{
    return placed(instance_position(load_instance(source_index), position, uv2), source_index);
}

float4 fs_world_mask() : SV_Target0
{
    return float4(1.0, 0.0, 0.0, 1.0);
}
