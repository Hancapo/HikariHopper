// GTA V's cables in its world: Gta5/cable.hlsl's wire, each placement's moved by its matrix first, lit in its room
// when it's in one, and faded in and out with its level of detail as the world's other placements are; then taken
// through the world's fog as VS_Cable and PS_Cable take it: fainter by how much fog is in front of it (before the alpha
// test, which the game does in its vertex shader, here at the pixel), and its colour fogged.
// Put after Scene/scene.hlsl, Scene/light.hlsl, Gta5/cable.hlsl, World/world_instances.hlsl, Gta5/fog.hlsl and
// Gta5/world_fog.hlsl.

CableOutput vs_cable_world(CableInput input, uint source_index : LOC8)
{
    WorldInstance instance = load_instance(source_index);
    float4x4 model = instance_model(instance);
    float3 p = (mul(float4(input.position, 1.0), model)).xyz - scene.origin.xyz;
    float3 direction = (mul(float4(input.normal, 0.0), model)).xyz;
    CableOutput output = cable_vertex(p, direction, input.uv0, input.colour0);
    output.room = instance_room(instance);
    output.lod_fade = instance_lod_fade(instance);
    return output;
}

float4 fs_cable_world(CableOutput original) : SV_Target0
{
    CableOutput input = original;
    use_room(input.room);
    if (!lod_fade_keeps(input.position.xy, input.lod_fade)) {
        discard;
    }
    float3 eye = scene.eye.xyz - scene.origin.xyz;
    input.colour.a *= 1.0 - gta_fog(world_fog.fog, input.place - eye, 1.0).a;
    return gta_world_fogged(cable_colour(input), input.place, input.position.xy);
}
