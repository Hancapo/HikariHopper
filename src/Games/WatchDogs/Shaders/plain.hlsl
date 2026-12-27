// Diffuse fallback for world surfaces and models without a matching material program.
float4 wd_shade(WdVaryings input, bool front)
{
    float4 texel = wd_t0.Sample(wd_sampler, input.uvs.xy);
    float3 albedo = texel.rgb;
    // The atlas reserves its highest alpha values for elements with baked colours.
    if (input.building_tint.w > 0.5 && texel.a * 255.0 < 246.5) {
        float mask = saturate((texel.a * 255.0 - 16.0) / 222.0);
        albedo *= lerp(input.colour.rgb * 2.0, input.building_tint.rgb, mask);
    }
    float3 normal = normalize(input.normal);
    float sun = max(dot(normal, light.sun_direction.xyz), 0.0) * wd_sun_shadow(input.relative, normal);
    float3 ambient = wd_ambient(normal, wd_to_camera(input.relative), input.relative);
    float3 local = wd_local_light(normal, wd_to_camera(input.relative), albedo, (float3)0.0, 1.0, 0.0);
    return float4((albedo * (ambient + sun * wd_light.sun_front.rgb) + local) * wd_light.parameters.x, 1.0);
}
