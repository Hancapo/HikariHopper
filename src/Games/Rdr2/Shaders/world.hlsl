// Red Dead Redemption 2's world: each streamed asset's vertices drawn once per placement, as RedFury's vs_world does.
// A placement's world matrix and its inverse transpose stay on the GPU for as long as it's covered; each frame only the
// four-byte indexes of the placements in view move, read per instance. Positions go relative to the scene's origin, the
// camera, so the world's large coordinates stay precise. Grass shrinks away with distance and carries its colour and
// occlusion. Put after Scene/scene.hlsl, Scene/light.hlsl, Rdr2/light.hlsl,
// Rdr2/terrain_blending.hlsl, Rdr2/material.hlsl, Rdr2/vertex.hlsl and World/world_instances.hlsl.

// A plant shrinks to nothing between its fade's start and end, from the camera.
float grass_fade(WorldInstance instance)
{
    return grass_fade_from(instance, scene.origin.xyz);
}

MaterialVertexInput place_instance(MaterialVertexInput input, WorldInstance instance)
{
    float4x4 model = instance_model(instance);
    MaterialVertexInput placed = input;
    placed.position = (mul(float4(input.position * grass_fade(instance), 1.0), model)).xyz;
    placed.normal = (mul(float4(input.normal, 0.0), instance_normal_matrix(instance))).xyz;
    placed.tangent = float4((mul(float4(input.tangent.xyz, 0.0), model)).xyz, input.tangent.w * instance_handedness(instance));
    return placed;
}

MaterialVertexOutput vs_rdr2_world(Rdr2Vertex vertex, uint source_index : LOC8)
{
    WorldInstance instance = load_instance(source_index);
    // In the world, then relative to the scene's origin (the camera), where the material and the view work.
    MaterialVertexInput placed = place_instance(rdr2_input(vertex), instance);
    placed.position -= scene.origin.xyz;
    instance_tint_row = instance_tint_row_of(instance);
    MaterialVertexOutput output = material_vertex(placed);
    output.relative_position = placed.position;
    if (is_grass(instance)) {
        output.grass_colour_ao = float4(instance.n0.w, instance.n1.w, instance.n2.w, instance.n3.w);
    }
    output.lod_fade = instance_lod_fade(instance);
    output.room = instance_room(instance).w;
    output.position = mul(float4(placed.position, 1.0), scene.view_projection);
    return output;
}

// What the world's surfaces write: the colour, then what its ambient occlusion takes back out (Scene/light.hlsl's occludable).
struct Rdr2WorldTargets {
    float4 colour : SV_Target0;
    float4 ambient : SV_Target2;
    float4 normal : SV_Target3;
};

Rdr2WorldTargets MakeRdr2WorldTargets(float4 colour, float4 ambient, float4 normal)
{
    Rdr2WorldTargets value = { colour, ambient, normal };
    return value;
}

Rdr2WorldTargets fs_rdr2_world(MaterialVertexOutput input, bool front : SV_IsFrontFace)
{
    use_local_lights(input.position.xy, input.relative_position);
    shaded_room = float4(1.0, 1.0, 0.0, input.room);
    sub_sampled_view = true;
    // Left out after shading, which needs uniform control flow.
    float4 colour = shade_material(input, front);
    if (!lod_fade_keeps(input.position.xy, input.lod_fade)) {
        discard;
    }
    return MakeRdr2WorldTargets(colour, occludable_ambient, occludable_normal);
}
