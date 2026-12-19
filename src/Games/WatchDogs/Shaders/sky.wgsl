struct SkyVertex {
    @builtin(position) position: vec4f,
    @location(0) ray: vec3f,
};

@vertex
fn vs_sky(@builtin(vertex_index) index: u32) -> SkyVertex {
    let p = vec2f(f32((index << 1u) & 2u), f32(index & 2u)) * 2.0 - 1.0;
    let ray = scene.forward.xyz + (scene.right.xyz * p.x * scene.projection.x + scene.up.xyz * p.y) * scene.projection.y;
    return SkyVertex(vec4f(p, 0.0, 1.0), ray);
}

@fragment
fn fs_sky(input: SkyVertex) -> @location(0) vec4f {
    let altitude = normalize(input.ray).z;
    let zenith = wd_light.ambient_sky.rgb * vec3f(0.35, 0.85, 1.7) * wd_light.parameters.x;
    let colour = mix(wd_horizon(), zenith, 1.0 - exp(-3.5 * max(altitude, 0.0)));
    return vec4f(colour, 1.0);
}

// InfiniteWaterSystem.fWaterLevel in windy_city.game.xml. Draw before the city so the banks, piers
// and bridges occlude the plane. The open water colour is a clear-weather approximation.
@vertex
fn vs_water(@builtin(vertex_index) index: u32) -> SkyVertex {
    let corners = array<vec2f, 6>(vec2f(-1, -1), vec2f(1, -1), vec2f(1, 1),
        vec2f(-1, -1), vec2f(1, 1), vec2f(-1, 1));
    let point = vec3f(scene.eye.xy + corners[index] * 12000.0, 59.0);
    return SkyVertex(scene.view_projection * vec4f(point - scene.origin.xyz, 1.0), point - scene.eye.xyz);
}

@fragment
fn fs_water(input: SkyVertex) -> @location(0) vec4f {
    if (input.ray.z >= 0.0) { discard; }
    let xy = input.ray.xy + scene.eye.xy;
    let ripple = sin(dot(xy, vec2f(0.9, 2.5))) * sin(dot(xy, vec2f(1.4, -1.7)));
    let view = max(0.0, -normalize(input.ray).z + ripple * 0.03);
    let reflection = pow(1.0 - min(view, 1.0), 5.0);
    let water = wd_light.ambient_sky.rgb * vec3f(0.12, 0.38, 0.43) * wd_light.parameters.x;
    let horizon = wd_horizon();
    let colour = mix(water, horizon, 0.45 * reflection);
    return vec4f(mix(horizon, colour, exp(-0.00024 * length(input.ray))), 1.0);
}
