// GTA V's world: each streamed asset's vertices drawn once per placement (Rdr2/world.hlsl's way), shaded by
// Gta5/surface.hlsl as the model viewer shades them, a tree's moved first by its vertex shader's work (Gta5/trees.hlsl). A
// placement's matrices are read per instance; positions go relative to the scene's origin, the camera, so the world's
// large coordinates stay precise. An entity's tint picks its row of a _tnt shader's palette, as the game's tint
// palette selector. Put after Scene/scene.hlsl, Scene/light.hlsl, Gta5/trees.hlsl, Gta5/surface.hlsl, World/world_instances.hlsl, Gta5/fog.hlsl and
// Gta5/world_fog.hlsl.

// A placement's vertex: in the world, then relative to the scene's origin. A plant shrinks away with distance.
SurfaceInput place_surface(SurfaceInput input, WorldInstance instance)
{
    float4x4 model = instance_model(instance);
    SurfaceInput placed = input;
    placed.position = (mul(float4(input.position * grass_fade_from(instance, scene.origin.xyz), 1.0), model)).xyz - scene.origin.xyz;
    placed.normal = (mul(float4(input.normal, 0.0), instance_normal_matrix(instance))).xyz;
    placed.tangent = float4((mul(float4(input.tangent.xyz, 0.0), model)).xyz, input.tangent.w * instance_handedness(instance));
    return placed;
}

SurfaceOutput vs_surface_world(SurfaceInput original, uint source_index : LOC8)
{
    WorldInstance instance = load_instance(source_index);
    // A tree's vertex shader works in its model's space, before the placement's matrix; a billboard's normal is the
    // world's as it leaves it.
    SurfaceInput input = tree_input(original, float3x3(instance.m0.xyz, instance.m1.xyz, instance.m2.xyz));
    SurfaceInput placed = place_surface(input, instance);
    if (material.tree.x > 2.5) {
        placed.normal = input.normal;
    }
    SurfaceOutput output = surface_vertex(placed);
    int row = instance_tint_row_of(instance);
    if (material.extra.y > 0.5 && row > 0) {
        float rows = float(dimensions(tint_palette).y);
        float4 tint = tint_palette.SampleLevel(palette_sampler, float2(tint_column(placed), (float(row) + 0.5) / rows), 0.0);
        output.tint = tint.rgb;
        output.tint_alpha = tint.a;
    }
    // The stones strewn among the grass (normal_spec_batch): a batch's colour over their diffuse as far as the second
    // vertex colour's red goes, and its occlusion as their natural ambient.
    if (is_grass(instance)) {
        output.tint = lerp((float3)1.0, float3(instance.n0.w, instance.n1.w, instance.n2.w), original.colour1.r);
        output.colour0 = float4(instance.n3.w, 0.0, 0.0, 1.0);
    }
    output.room = instance_room(instance);
    output.ambient_cut = (float2)1.0 - instance_ambient_scales(instance);
    output.lod_fade = instance_lod_fade(instance);
    output.position = mul(float4(placed.position, 1.0), scene.view_projection) * day_night_vertex_scale();
    return output;
}

// A blended surface of the world, drawn after the world's fog pass: it takes the fog itself, as the game's forward
// pass does (Gta5/world_fog.hlsl).
float4 fs_surface_world_fogged(SurfaceOutput input, bool front : SV_IsFrontFace) : SV_Target0
{
    use_local_lights(input.position.xy, input.place);
    use_room(input.room);
    // Left out after shading, which needs uniform control flow.
    float4 colour = shade_surface(input, front, false);
    if (!lod_fade_keeps(input.position.xy, input.lod_fade)) {
        discard;
    }
    return gta_world_fogged(colour, input.place, input.position.xy);
}
