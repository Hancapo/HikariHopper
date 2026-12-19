// The game's light at the viewer's hour (WatchDogsEnvironment.cs): LightFrontColor, AmbientSkyColor, AmbientGroundColor,
// then ExposureScale and the sun shadow's LightShadowFactor (shadow * y + z).
struct WdLight {
    sun_front: vec4f,
    ambient_sky: vec4f,
    ambient_ground: vec4f,
    parameters: vec4f,
};

@group(1) @binding(12) var<uniform> wd_light: WdLight;

// Approximate clear-weather aerial perspective from the same light and exposure as the surfaces.
fn wd_horizon() -> vec3f {
    return (wd_light.ambient_sky.rgb * 1.55 + wd_light.sun_front.rgb * 0.14) * wd_light.parameters.x;
}
