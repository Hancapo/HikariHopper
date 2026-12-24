// The game's light at the viewer's hour (WatchDogsEnvironment.cs): LightFrontColor, AmbientSkyColor, AmbientGroundColor,
// then ExposureScale and the sun shadow's LightShadowFactor (shadow * y + z), and the seconds since the view began.
struct WdLight {
    sun_front: vec4f,
    ambient_sky: vec4f,
    ambient_ground: vec4f,
    parameters: vec4f,
    sun_hour: vec4f,
    moon_night: vec4f,
    // The fog's lower and upper layers: their densities and height falloffs; their base heights, the most fog there is
    // and its gamma; and what tints the sky it takes its colour from.
    fog_density: vec4f,
    fog_height: vec4f,
    fog_colour: vec4f,
    sprites: vec4f,
    // The clouds' ambient, lower and upper subsurface and border colours, with the dome's and the ring's intensity and
    // subsurface power; each shape's lower and upper tiling and speed; its vertical scale and offset; and the horizon fade.
    cloud_ambient: vec4f,
    cloud_lower: vec4f,
    cloud_upper: vec4f,
    cloud_border: vec4f,
    cloud_dome: vec4f,
    cloud_ring: vec4f,
    cloud_shape: vec4f,
    cloud_fade: vec4f,
    // The sky from the horizon up, towards the sun and away from it.
    sky_sun: array<vec4f, 16>,
    sky_opposite: array<vec4f, 16>,
    city_lights: vec4f,
};

@group(1) @binding(13) var<uniform> wd_light: WdLight;

// ElectricPowerHelpers staggers the switches across 128 blocks. The grid size is approximate.
fn wd_switched_on(placement: vec3f, selector: vec4f) -> f32 {
    let block = floor(placement.xy / 32.0);
    let delay = fract(abs(dot(block, vec2f(17.123, 23.456)) * 0.2));
    return step(0.5, dot(wd_light.city_lights, selector) * 128.0 - delay * 127.0);
}

// Fog.inc.fx's angle from the sun's side (one) round to the opposite one (nought).
fn wd_sun_side(ray: vec3f) -> f32 {
    let sun = wd_light.sun_hour.xy;
    let c = clamp(dot(ray.xy, sun) / max(length(ray.xy) * length(sun), 0.0001), -1.0, 1.0);
    return 0.5 + c * (0.2777778 + 0.2222222 * c * c);
}

// Fog.inc.fx's ComputeVolumetricFog: how much fog lies between the camera and what is along this ray, a layer that thins
// upwards from the ground and one that thins downwards from the sky, the thicker of them.
fn wd_fog_factor(ray: vec3f) -> f32 {
    let density = wd_light.fog_density.xy;
    let falloff = wd_light.fog_density.zw;
    let height = wd_light.fog_height;
    let rise = vec2f(1.0, -1.0);
    let at_viewer = exp(clamp(-falloff * rise * (scene.eye.z - height.xy), vec2f(-40.0), vec2f(10.0)));
    var amount = length(ray) * at_viewer;
    if (abs(ray.z) > 0.01) {
        let t = clamp(falloff * rise * ray.z, vec2f(-40.0), vec2f(40.0));
        amount *= select((1.0 - exp(-t)) / t, vec2f(1.0), abs(t) < vec2f(0.0001));
    }
    let layers = 1.0 - exp(-density * amount);
    return min(pow(max(layers.x, layers.y), height.w), height.z);
}

// The dome's colour in a direction, exposed: its two gradients by the angle from straight up, blended by the sun's side.
fn wd_sky_colour(ray: vec3f) -> vec3f {
    let elevation = asin(clamp(ray.z, -1.0, 1.0)) * 0.63661977;
    let h = sqrt(saturate(elevation)) * 15.0;
    let i = min(u32(h), 14u);
    let t = h - f32(i);
    let sun = mix(wd_light.sky_sun[i].rgb, wd_light.sky_sun[i+1u].rgb, t);
    let opposite = mix(wd_light.sky_opposite[i].rgb, wd_light.sky_opposite[i+1u].rgb, t);
    let side = mix(wd_sun_side(ray), 0.5, saturate((elevation - 0.5) * 2.0));
    return mix(opposite, sun, side) * saturate(2.0 * elevation + 1.0);
}
