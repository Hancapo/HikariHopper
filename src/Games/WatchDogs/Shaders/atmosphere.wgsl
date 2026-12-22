// The game's light at the viewer's hour (WatchDogsEnvironment.cs): LightFrontColor, AmbientSkyColor, AmbientGroundColor,
// then ExposureScale and the sun shadow's LightShadowFactor (shadow * y + z).
struct WdLight {
    sun_front: vec4f,
    ambient_sky: vec4f,
    ambient_ground: vec4f,
    parameters: vec4f,
    sun_hour: vec4f,
    moon_night: vec4f,
    fog_distance: vec4f,
    fog_height: vec4f,
    fog_sun: vec4f,
    fog_side: vec4f,
    fog_opposite: vec4f,
    sprites: vec4f,
    cloud_ambient: vec4f,
    cloud_border: vec4f,
    sky_sun: array<vec4f, 8>,
    sky_opposite: array<vec4f, 8>,
    city_lights: vec4f,
};

@group(1) @binding(13) var<uniform> wd_light: WdLight;

// ElectricPowerHelpers staggers the switches across 128 blocks. The grid size is approximate.
fn wd_switched_on(placement: vec3f, selector: vec4f) -> f32 {
    let block = floor(placement.xy / 32.0);
    let delay = fract(abs(dot(block, vec2f(17.123, 23.456)) * 0.2));
    return step(0.5, dot(wd_light.city_lights, selector) * 128.0 - delay * 127.0);
}

// Approximate clear-weather aerial perspective from the same light and exposure as the surfaces.
fn wd_horizon() -> vec3f {
    return (wd_light.ambient_sky.rgb * 1.55 + wd_light.sun_front.rgb * 0.14) * wd_light.parameters.x;
}

// Fog.inc.fx interpolates from sun to side to opposite by the horizontal angle.
fn wd_sun_side(ray: vec3f) -> f32 {
    let sun = wd_light.sun_hour.xy;
    let c = clamp(dot(ray.xy, sun) / max(length(ray.xy) * length(sun), 0.0001), -1.0, 1.0);
    return 0.5 + c * (0.2777778 + 0.2222222 * c * c);
}

fn wd_fog_colour(ray: vec3f) -> vec3f {
    if (wd_light.fog_distance.y <= wd_light.fog_distance.x) { return wd_horizon(); }
    let side = 2.0 * wd_sun_side(ray) - 1.0;
    let end = select(wd_light.fog_opposite.rgb, wd_light.fog_sun.rgb, side > 0.0);
    let scatter = mix(wd_light.fog_side.rgb, end, abs(side));
    let horizon = mix(wd_light.sky_opposite[0].rgb, wd_light.sky_sun[0].rgb, 0.5 + 0.5 * side);
    return mix(scatter, horizon, 0.55) + wd_light.ambient_sky.rgb * wd_light.parameters.x * 0.34;
}

fn wd_fog_factor(distance: f32, height: f32) -> f32 {
    let d = wd_light.fog_distance;
    let h = wd_light.fog_height;
    if (d.y <= d.x || h.y <= h.x) { return 1.0 - exp(-0.00024 * max(distance - 50.0, 0.0)); }
    let distance_fog = mix(d.z, d.w, saturate((distance - d.x) / (d.y - d.x)));
    let height_fog = mix(h.z, h.w, sqrt(saturate((height - h.x) / (h.y - h.x))));
    return saturate(distance_fog * height_fog);
}

fn wd_sky_colour(ray: vec3f) -> vec3f {
    if (wd_light.sky_sun[0].w == 0.0) {
        return mix(wd_horizon(), wd_light.ambient_sky.rgb * wd_light.parameters.x, saturate(ray.z));
    }
    let h = sqrt(saturate(ray.z)) * 7.0;
    let i = min(u32(h), 6u);
    let t = h - f32(i);
    let sun = mix(wd_light.sky_sun[i].rgb, wd_light.sky_sun[i+1u].rgb, t);
    let opposite = mix(wd_light.sky_opposite[i].rgb, wd_light.sky_opposite[i+1u].rgb, t);
    let night = wd_light.ambient_sky.rgb * wd_light.parameters.x * wd_light.moon_night.w;
    return mix(opposite, sun, mix(wd_sun_side(ray), 0.5, smoothstep(0.5, 1.0, ray.z))) + night * 0.36;
}
