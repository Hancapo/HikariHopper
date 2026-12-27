// GTA V's vertex-lit map glass in its world: Gta5/glass_pv.hlsl's, each placement's moved by its matrix first, lit in
// the interior room it's in, blended after the world's fog pass and taking the fog itself, as the game's forward pass
// does. Put after Gta5/glass_pv.hlsl, World/world_instances.hlsl, Gta5/fog.hlsl and Gta5/world_fog.hlsl.

GlassPvOutput vs_glass_pv_world(SurfaceInput input, uint source_index : LOC8)
{
    WorldInstance instance = load_instance(source_index);
    float4x4 model = instance_model(instance);
    float3 place = (mul(float4(input.position, 1.0), model)).xyz - scene.origin.xyz;
    float3 normal = (mul(float4(input.normal, 0.0), instance_normal_matrix(instance))).xyz;
    GlassPvOutput output = glass_pv_vertex(place, normal, input.uv0, input.colour0, instance_room(instance));
    output.lod_fade = instance_lod_fade(instance);
    output.position = mul(float4(place, 1.0), scene.view_projection);
    return output;
}

float4 fs_glass_pv_world(GlassPvOutput input) : SV_Target0
{
    use_local_lights(input.position.xy, input.place);
    // Left out after shading, which needs uniform control flow.
    float4 colour = shade_glass_pv(input);
    if (!lod_fade_keeps(input.position.xy, input.lod_fade)) {
        discard;
    }
    return gta_world_fogged(colour, input.place, input.position.xy);
}
