// A world's placements, as each streamed asset's storage holds them (ViewportRenderer.World.cs), for every game's world
// shaders: each placement's world matrix, from the asset's own space, then its inverse transpose. An ordinary
// placement's n3.x carries its tint palette row (0 keeps the material's), and n0.w and n1.w its level of detail fade
// (Scene/light.hlsl's lod_fade_keeps); a plant's n3 its fade's start and end, 1, and its occlusion, and the w of n0 to n2 its
// colour.

struct WorldInstance {
    float4 m0; float4 m1; float4 m2; float4 m3;
    float4 n0; float4 n1; float4 n2; float4 n3;
};

ByteAddressBuffer world_instances : register(t0, space4);

WorldInstance load_instance(uint index)
{
    return world_instances.Load<WorldInstance>(index * sizeof(WorldInstance));
}

float4x4 instance_model(WorldInstance instance)
{
    return float4x4(instance.m0, instance.m1, instance.m2, instance.m3);
}

float4x4 instance_normal_matrix(WorldInstance instance)
{
    return float4x4(instance.n0, instance.n1, instance.n2, float4(0.0, 0.0, 0.0, 1.0));
}

// -1 when the placement mirrors its asset, which flips its tangents' handedness.
float instance_handedness(WorldInstance instance)
{
    return sign(determinant(float3x3(instance.m0.xyz, instance.m1.xyz, instance.m2.xyz)));
}

bool is_grass(WorldInstance instance)
{
    return instance.n3.z > 0.5;
}

// Apply the placement's two shape weights before the model transform in every pass.
float3 instance_position(WorldInstance instance, float3 position, float2 uv2)
{
    if (instance.n2.w < 0.0 && !is_grass(instance)) {
        return position + float3(dot(uv2, instance.n3.yw), 0.0, 0.0);
    }
    return position;
}

// An ordinary placement's level of detail fade: when it began (the fades' clock, Scene/light.hlsl) and which way, 1 in, -1
// out, 0 none.
float2 instance_lod_fade(WorldInstance instance)
{
    if (is_grass(instance)) {
        return (float2)0.0;
    }
    return float2(instance.n0.w, instance.n1.w);
}

// A plant shrinks to nothing between its fade's start and end, from the camera at origin: each its own, so a field thins
// out with distance rather than ending.
float grass_fade_from(WorldInstance instance, float3 origin)
{
    if (!is_grass(instance)) {
        return 1.0;
    }
    float distance = length(instance.m3.xyz - origin);
    return saturate((instance.n3.y - distance) / max(instance.n3.y - instance.n3.x, 0.01));
}

float2 instance_ambient_scales(WorldInstance instance);

// Whether a placement is in an interior (WorldCullSet's lanes): its ambient scales, natural and artificial, and one in
// w; nought outside.
float4 instance_room(WorldInstance instance)
{
    if (is_grass(instance) || instance.n3.z > -0.5) {
        return (float4)0.0;
    }
    return float4(instance_ambient_scales(instance), 0.0, 1.0);
}

// An ordinary placement's ambient scales, natural and artificial, as its game sets each entity's (GameWorld), in an
// interior or not: one each for a plant.
float2 instance_ambient_scales(WorldInstance instance)
{
    if (is_grass(instance) || instance.n2.w < 0.0) {
        return (float2)1.0;
    }
    return (float2)1.0 - float2(instance.n3.y, instance.n3.w);
}

// An ordinary placement's tint palette row; 0 keeps the material's.
int instance_tint_row_of(WorldInstance instance)
{
    if (is_grass(instance)) {
        return 0;
    }
    return int(round(instance.n3.x));
}
