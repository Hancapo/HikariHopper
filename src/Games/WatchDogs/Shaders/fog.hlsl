// The colour Watch Dogs' fog takes. Put after light.hlsl and atmosphere.hlsl.

// The fog's colour along a ray, exposed: the sky's, blurred to a few texels, in the ray's
// direction near the horizon and from straight up away from it.
float3 wd_fog_colour(float3 ray)
{
    float3 up = normalize(float3(ray.xy, max(ray.z, 0.0)) + float3(0.0, 0.0, 0.0001));
    float mip = max(light.reflection.x - 4.0, 0.0);
    // Clear of the map's other half, which holds the ground.
    float2 side = paraboloid_uv(up);
    side.x = max(side.x, 0.5625);
    float3 along = reflection_map.SampleLevel(reflection_sampler, side, mip).rgb;
    float3 above = reflection_map.SampleLevel(reflection_sampler, float2(0.75, 0.5), mip).rgb;
    return lerp(along, above, abs(normalize(ray).z)) * wd_light.fog_colour.rgb * wd_light.parameters.x;
}
