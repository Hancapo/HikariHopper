// GTA V's world's terrain: Gta5/world.hlsl's placement, shaded by Gta5/terrain.hlsl. Put after Scene/scene.hlsl, Scene/light.hlsl,
// Gta5/terrain.hlsl, World/world_instances.hlsl, Gta5/fog.hlsl and Gta5/world_fog.hlsl.

TerrainOutput vs_terrain_world(TerrainInput input, uint source_index : LOC8)
{
    WorldInstance instance = load_instance(source_index);
    float4x4 model = instance_model(instance);
    TerrainInput placed = input;
    placed.position = (mul(float4(input.position, 1.0), model)).xyz - scene.origin.xyz;
    placed.normal = (mul(float4(input.normal, 0.0), instance_normal_matrix(instance))).xyz;
    placed.tangent = float4((mul(float4(input.tangent.xyz, 0.0), model)).xyz, input.tangent.w * instance_handedness(instance));
    TerrainOutput output = terrain_vertex(placed);
    int row = instance_tint_row_of(instance);
    if (terrain.options.z > 0.5 && row > 0) {
        float rows = float(dimensions(tint_palette).y);
        output.tint = tint_palette.SampleLevel(palette_sampler, float2(placed.colour0.b, (float(row) + 0.5) / rows), 0.0).rgb;
    }
    output.room = instance_room(instance);
    output.lod_fade = instance_lod_fade(instance);
    output.position = mul(float4(placed.position, 1.0), scene.view_projection);
    return output;
}

// A blended piece of terrain, drawn after the world's fog pass: it takes the fog itself (Gta5/world.hlsl's
// fs_surface_world_fogged).
float4 fs_terrain_world_fogged(TerrainOutput input) : SV_Target0
{
    use_local_lights(input.position.xy, input.place);
    use_room(input.room);
    // Left out after shading, which needs uniform control flow.
    float4 colour = shade_terrain(input);
    if (!lod_fade_keeps(input.position.xy, input.lod_fade)) {
        discard;
    }
    return gta_world_fogged(colour, input.place, input.position.xy);
}
