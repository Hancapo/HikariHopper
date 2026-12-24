// The colour Watch Dogs' fog takes. Put after light.wgsl and atmosphere.wgsl.

// The fog's colour along a ray, exposed: the sky's, blurred to a few texels, in the ray's
// direction near the horizon and from straight up away from it.
fn wd_fog_colour(ray: vec3f) -> vec3f {
    let up = normalize(vec3f(ray.xy, max(ray.z, 0.0)) + vec3f(0.0, 0.0, 0.0001));
    let mip = max(light.reflection.x - 4.0, 0.0);
    // Clear of the map's other half, which holds the ground.
    var side = paraboloid_uv(up);
    side.x = max(side.x, 0.5625);
    let along = textureSampleLevel(reflection_map, reflection_sampler, side, mip).rgb;
    let above = textureSampleLevel(reflection_map, reflection_sampler, vec2f(0.75, 0.5), mip).rgb;
    return mix(along, above, abs(normalize(ray).z)) * wd_light.fog_colour.rgb * wd_light.parameters.x;
}
