// GTA V's grass in its world (Gta5/grass.hlsl): a batch's plants, each with its colour, its occlusion and the distances it goes
// between, shrinking and thinning out. Put after Gta5/grass.hlsl and World/world_instances.hlsl.

GrassOutput vs_grass_world(SurfaceInput input, uint source_index : LOC8)
{
    WorldInstance instance = load_instance(source_index);
    float fade = grass_fade_from(instance, scene.origin.xyz);
    float2 place = instance.m3.xy;
    float gust = gust_at(place);
    // Its model's axes, as long as its scale, its upright leant over by the wind.
    float3 up = instance.m2.xyz;
    float tall = length(up);
    float3 leant = normalize(up / max(tall, 1e-6) + float3(grass_lean(scene.wind.xy * gust), 0.0)) * tall;
    float3 local = (input.position + grass_sway(input.colour0, place, gust)) * fade;
    GrassOutput output = (GrassOutput)0;
    output.place = instance.m3.xyz - scene.origin.xyz + local.x * instance.m0.xyz + local.y * instance.m1.xyz
        + min(local.z, 0.0) * up + max(local.z, 0.0) * leant;
    output.normal = normalize((mul(float4(input.normal, 0.0), instance_normal_matrix(instance))).xyz);
    output.uv = input.uv0;
    output.tint = float4(1.0, 1.0, 1.0, fade);
    output.ambient = 1.0;
    // A placement of a plant's model on its own has no colour of its own.
    if (is_grass(instance)) {
        output.tint.rgb = grass_tint(float3(instance.n0.w, instance.n1.w, instance.n2.w), input.colour1);
        output.ambient = instance.n3.w;
    }
    output.hemisphere = 1.0;
    output.position = mul(float4(output.place, 1.0), scene.view_projection);
    return output;
}
