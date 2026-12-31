// Red Dead Redemption 2's grass in its world (Rdr2/grass.hlsl): a batch's plants, each with its colour and the distances it goes
// between, shrinking and thinning out. Put after Rdr2/grass.hlsl and World/world_instances.hlsl.

MaterialVertexOutput vs_rdr2_grass_world(Rdr2Vertex vertex, uint source_index : LOC8)
{
    WorldInstance instance = load_instance(source_index);
    float3x3 axes = float3x3(instance.m0.xyz, instance.m1.xyz, instance.m2.xyz);
    float tall = length(axes[2]);
    float3 up = axes[2] / max(tall, 1e-6);
    float3 x = normalize(axes[0]);
    MaterialVertexInput input = rdr2_input(vertex);
    float height = input.position.z * tall;
    float3 from_root = mul(input.position * grass_fade_from(instance, scene.origin.xyz), axes);
    input.position = grass_blown(from_root, x, up, height, input.colour, instance.m3.xyz) + instance.m3.xyz - scene.origin.xyz;
    input.normal = normalize(lerp(normalize(mul(float4(input.normal, 0.0), instance_normal_matrix(instance)).xyz), up, grass_bend.w));
    input.tangent = float4(mul(input.tangent.xyz, axes), input.tangent.w);
    MaterialVertexOutput output = material_vertex_geometry(input);
    output.relative_position = input.position;
    // A placement of a plant's model on its own has no colour of its own.
    if (is_grass(instance)) {
        output.grass_colour_ao = float4(instance.n0.w, instance.n1.w, instance.n2.w, 1.0);
    }
    output.layers.x = input.layers.x;
    output.position = mul(float4(input.position, 1.0), scene.view_projection);
    return output;
}

// Its colour, that it sways, for the temporal anti-aliasing, and what the world's ambient occlusion takes back out.
struct Rdr2GrassTargets {
    float4 colour : SV_Target0;
    float moving : SV_Target1;
    float4 ambient : SV_Target2;
    float4 normal : SV_Target3;
};

Rdr2GrassTargets fs_rdr2_grass_world(MaterialVertexOutput input)
{
    use_local_lights(input.position.xy, input.relative_position);
    shaded_room = float4(1.0, 1.0, 0.0, 0.0);
    sub_sampled_view = true;
    Rdr2GrassTargets output;
    output.colour = shade_grass(input, input.layers.x);
    output.moving = 0.4;
    output.ambient = occludable_ambient;
    output.normal = occludable_normal;
    return output;
}
