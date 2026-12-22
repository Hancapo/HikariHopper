// The world descriptor selects the projection axis and repeat rate for each painted layer.
fn terrain_uv(point: vec3f, layer: vec4f) -> vec2f {
    let u = select(point.x, point.y, layer.z == 0.0);
    let v = select(point.z, point.y, layer.z == 2.0);
    return vec2f(u, -v) * layer.xy;
}

// Project the normal map's slopes onto the same world axes as its diffuse layer.
fn terrain_slope(sampled: vec4f, layer: vec4f) -> vec3f {
    let n = wd_uncompress_normal_map(sampled);
    let slope = n.xy * layer.w / max(n.z, 0.25);
    let side = select(vec3f(0.0, slope.x, -slope.y), vec3f(slope.x, 0.0, -slope.y), layer.z == 1.0);
    return select(side, vec3f(slope.x, -slope.y, 0.0), layer.z == 2.0);
}

fn wd_shade(input: WdVaryings, front: bool) -> vec4f {
    let point = input.relative + scene.origin.xyz;
    let uv = input.uvs.xy;
    // Colour expands through a different range per patch. Do not filter in the next patch's values.
    let lo = min(floor(uv * 4.0), vec2f(3.0)) * 0.25;
    let inset = 0.5 / vec2f(textureDimensions(wd_t1));
    let local = clamp(uv, lo + inset, lo + 0.25 - inset);
    let colour = textureSampleLevel(wd_t1, wd_sampler, local, 0.0).rgb;
    let paint = 2.0 * (wd.v[0].rgb + colour * wd.v[1].rgb);
    // The first layer covers the remainder. Additional layers fill blue, green and red in order.
    let count = wd.v[0].w;
    let mask = textureSampleLevel(wd_t2, wd_sampler, local, 0.0).bgr;
    let weights = select(vec3f(0.0), mask, vec3f(count) > vec3f(1.0, 2.0, 3.0));
    let sum = dot(weights, vec3f(1.0));
    let detail = textureSample(wd_t3, wd_sampler, terrain_uv(point, wd.v[2])).rgb * max(0.0, 1.0 - sum)
        + textureSample(wd_t4, wd_sampler, terrain_uv(point, wd.v[3])).rgb * weights.x
        + textureSample(wd_t5, wd_sampler, terrain_uv(point, wd.v[4])).rgb * weights.y
        + textureSample(wd_t6, wd_sampler, terrain_uv(point, wd.v[5])).rgb * weights.z;
    let border = 0.5 / vec2f(textureDimensions(wd_t0));
    let coarse = textureSample(wd_t0, wd_sampler, clamp(uv, border, 1.0 - border)).rgb;
    let distance = length(point - scene.eye.xyz);
    let fade = smoothstep(110.0, 210.0, distance);
    let albedo = mix(detail * paint / max(1.0, sum), coarse, fade);
    let slope = terrain_slope(textureSample(wd_t7, wd_sampler, terrain_uv(point, wd.v[6])), wd.v[6]) * max(0.0, 1.0 - sum)
        + terrain_slope(textureSample(wd_t8, wd_sampler, terrain_uv(point, wd.v[7])), wd.v[7]) * weights.x
        + terrain_slope(textureSample(wd_t9, wd_sampler, terrain_uv(point, wd.v[8])), wd.v[8]) * weights.y
        + terrain_slope(textureSample(wd_t10, wd_sampler, terrain_uv(point, wd.v[9])), wd.v[9]) * weights.z;
    let surface = normalize(input.normal);
    let normal = normalize(surface + (slope - surface * dot(surface, slope)) * (1.0 - fade));
    let sun = max(dot(normal, light.sun_direction.xyz), 0.0) * wd_sun_shadow(input.relative, surface);
    let ambient = wd_ambient_sky_light(normal, wd_light.ambient_sky.rgb, wd_light.ambient_ground.rgb);
    let lamps = wd_local_light(normal, wd_to_camera(input.relative), albedo, vec3f(0.0), 1.0, 0.0);
    return vec4f((albedo * (ambient + sun * wd_light.sun_front.rgb) + lamps) * wd_light.parameters.x, 1.0);
}
