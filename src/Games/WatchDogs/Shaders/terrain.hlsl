// The world descriptor selects the projection axis and repeat rate for each painted layer.
float2 terrain_uv(float3 pointPos, float4 layer)
{
    float u = (layer.z == 0.0 ? pointPos.y : pointPos.x);
    float v = (layer.z == 2.0 ? pointPos.y : pointPos.z);
    return float2(u, -v) * layer.xy;
}

// Project the normal map's slopes onto the same world axes as its diffuse layer.
float3 terrain_slope(float4 sampled, float4 layer)
{
    float3 n = wd_uncompress_normal_map(sampled);
    float2 slope = n.xy * layer.w / max(n.z, 0.25);
    float3 side = (layer.z == 1.0 ? float3(slope.x, 0.0, -slope.y) : float3(0.0, slope.x, -slope.y));
    return (layer.z == 2.0 ? float3(slope.x, -slope.y, 0.0) : side);
}

float4 wd_shade(WdVaryings input, bool front)
{
    float3 pointPos = input.relative + scene.origin.xyz;
    float2 uv = input.uvs.xy;
    // Colour expands through a different range per patch. Do not filter in the next patch's values.
    float2 lo = min(floor(uv * 4.0), (float2)3.0) * 0.25;
    float2 inset = 0.5 / (float2)(dimensions(wd_t1));
    float2 local = clamp(uv, lo + inset, lo + 0.25 - inset);
    float3 colour = wd_t1.SampleLevel(wd_sampler, local, 0.0).rgb;
    float3 paint = 2.0 * (wd.v[0].rgb + colour * wd.v[1].rgb);
    // The first layer covers the remainder. Additional layers fill blue, green and red in order.
    float count = wd.v[0].w;
    float3 mask = wd_t2.SampleLevel(wd_sampler, local, 0.0).bgr;
    float3 weights = select((float3)count > float3(1.0, 2.0, 3.0), mask, (float3)0.0);
    float sum = dot(weights, (float3)1.0);
    float3 detail = wd_t3.Sample(wd_sampler, terrain_uv(pointPos, wd.v[2])).rgb * max(0.0, 1.0 - sum)
        + wd_t4.Sample(wd_sampler, terrain_uv(pointPos, wd.v[3])).rgb * weights.x
        + wd_t5.Sample(wd_sampler, terrain_uv(pointPos, wd.v[4])).rgb * weights.y
        + wd_t6.Sample(wd_sampler, terrain_uv(pointPos, wd.v[5])).rgb * weights.z;
    float2 border = 0.5 / (float2)(dimensions(wd_t0));
    float3 coarse = wd_t0.Sample(wd_sampler, clamp(uv, border, 1.0 - border)).rgb;
    float distance = length(pointPos - scene.eye.xyz);
    float fade = smoothstep(110.0, 210.0, distance);
    float3 albedo = lerp(detail * paint / max(1.0, sum), coarse, fade);
    float3 slope = terrain_slope(wd_t7.Sample(wd_sampler, terrain_uv(pointPos, wd.v[6])), wd.v[6]) * max(0.0, 1.0 - sum)
        + terrain_slope(wd_t8.Sample(wd_sampler, terrain_uv(pointPos, wd.v[7])), wd.v[7]) * weights.x
        + terrain_slope(wd_t9.Sample(wd_sampler, terrain_uv(pointPos, wd.v[8])), wd.v[8]) * weights.y
        + terrain_slope(wd_t10.Sample(wd_sampler, terrain_uv(pointPos, wd.v[9])), wd.v[9]) * weights.z;
    float3 surface = normalize(input.normal);
    float3 normal = normalize(surface + (slope - surface * dot(surface, slope)) * (1.0 - fade));
    float sun = max(dot(normal, light.sun_direction.xyz), 0.0) * wd_sun_shadow(input.relative, surface);
    float3 ambient = wd_ambient(normal, wd_to_camera(input.relative), input.relative);
    float3 lamps = wd_local_light(normal, wd_to_camera(input.relative), albedo, (float3)0.0, 1.0, 0.0);
    return float4((albedo * (ambient + sun * wd_light.sun_front.rgb) + lamps) * wd_light.parameters.x, 1.0);
}
