// DriverVegetation samples the plant's colour using its placement and the green vertex channel.
// The mesh stays in its rest pose. Obstacle displacement and the wind colour boost are omitted.
//
// Constants (wd.v): 0-7 DiffuseColors (the eight random diffuse colours), 8 DiffuseUVTiling1 (its xy on the first UV
// set, as the program reads it), 9 NormalUVTiling1, 10 DiffuseColor1 and NormalIntensity, 11 DIFFUSE_MAP_BASE and
// NORMALMAP.
// Textures: t0 DiffuseTexture1, t1 NormalTexture1.

// The program's own ALPHA_REF: it clips by the diffuse's alpha whatever ALPHA_TEST says.
static const float WD_DRIVERVEGETATION_ALPHA_REF = 0.5;

WdGBuffer wd_drivervegetation_gbuffer(WdVaryings input)
{
    bool diffuse_map_base = on(wd.v[11].x);
    bool normal_map = on(wd.v[11].y);

    // What the vertex stage passes on.
    float2 albedo_uv = input.uvs.xy * wd.v[8].xy;
    float2 normal_uv = switch_group_and_tiling(input.uvs, wd.v[9]);
    float per_plant_random_value = input.placement.x + input.placement.y + 2.0 * input.colour.g;
    int random_color_index = clamp(int(floor(frac(per_plant_random_value) * 8.0)), 0, 7);
    // Random diffuse color; without wind (windStrength 0) the wind animation's boost leaves it as it is.
    float3 diffuse_color = wd.v[10].rgb * wd.v[random_color_index].xyz;

    // Sample before branching so the texture gradients are defined.
    float4 diffuse_sample = wd_t0.Sample(wd_sampler, albedo_uv);
    float3 normal_sample = wd_uncompress_normal_map(wd_t1.Sample(wd_sampler, normal_uv));

    float4 diffuse_texture = (float4)1.0;
    if (diffuse_map_base) {
        diffuse_texture = diffuse_sample;
    }

    // Alpha test
    if (diffuse_texture.a < WD_DRIVERVEGETATION_ALPHA_REF) {
        discard;
    }

    // Drawn from both sides, the normal as it is on either.
    float3 vertex_normal = normalize(input.normal);
    float3 normal = vertex_normal;
    if (normal_map) {
        float3 normal_ts = normal_sample;
        normal_ts = float3(normal_ts.xy * wd.v[10].w, normal_ts.z);
        normal = wd_tangent_to_world(input, normal_ts);
    }

    WdGBuffer g = wd_gbuffer();
    g.albedo = diffuse_color * diffuse_texture.rgb;
    g.normal = normal;
    return g;
}

float4 wd_shade(WdVaryings input, bool front)
{
    WdGBuffer g = wd_drivervegetation_gbuffer(input);
    return wd_output(wd_deferred_light(g, input.relative), 1.0);
}
