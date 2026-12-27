// The game's light at the viewer's hour (WatchDogsEnvironment.cs): LightFrontColor, AmbientSkyColor, AmbientGroundColor,
// then ExposureScale and the sun shadow's LightShadowFactor (shadow * y + z), and the seconds since the view began.
struct WdLight {
    float4 sun_front;
    float4 ambient_sky;
    float4 ambient_ground;
    float4 parameters;
    float4 sun_hour;
    float4 moon_night;
    // The fog's lower and upper layers: their densities and height falloffs; their base heights, the most fog there is
    // and its gamma; and what tints the sky it takes its colour from.
    float4 fog_density;
    float4 fog_height;
    float4 fog_colour;
    float4 sprites;
    // The clouds' ambient, lower and upper subsurface and border colours, with the dome's and the ring's intensity and
    // subsurface power; each shape's lower and upper tiling and speed; its vertical scale and offset; and the horizon fade.
    float4 cloud_ambient;
    float4 cloud_lower;
    float4 cloud_upper;
    float4 cloud_border;
    float4 cloud_dome;
    float4 cloud_ring;
    float4 cloud_shape;
    float4 cloud_fade;
    // The sky from the horizon up, towards the sun and away from it.
    float4 sky_sun[16];
    float4 sky_opposite[16];
    float4 city_lights;
};

#ifdef HH_INDIRECT
ConstantBuffer<WdLight> wd_lightHeap[] : register(b0, space111);
#define wd_light wd_lightHeap[materialBase + 14]
#else
ConstantBuffer<WdLight> wd_light : register(b13, space2);
#endif

// ElectricPowerHelpers staggers the switches across 128 blocks. The grid size is approximate.
float wd_switched_on(float3 placement, float4 selector)
{
    float2 block = floor(placement.xy / 32.0);
    float delay = frac(abs(dot(block, float2(17.123, 23.456)) * 0.2));
    return step(0.5, dot(wd_light.city_lights, selector) * 128.0 - delay * 127.0);
}

// Fog.inc.fx's angle from the sun's side (one) round to the opposite one (nought).
float wd_sun_side(float3 ray)
{
    float2 sun = wd_light.sun_hour.xy;
    float c = clamp(dot(ray.xy, sun) / max(length(ray.xy) * length(sun), 0.0001), -1.0, 1.0);
    return 0.5 + c * (0.2777778 + 0.2222222 * c * c);
}

// Fog.inc.fx's ComputeVolumetricFog: how much fog lies between the camera and what is along this ray, a layer that thins
// upwards from the ground and one that thins downwards from the sky, the thicker of them.
float wd_fog_factor(float3 ray)
{
    float2 density = wd_light.fog_density.xy;
    float2 falloff = wd_light.fog_density.zw;
    float4 height = wd_light.fog_height;
    float2 rise = float2(1.0, -1.0);
    float2 at_viewer = exp(clamp(-falloff * rise * (scene.eye.z - height.xy), (float2)-40.0, (float2)10.0));
    float2 amount = length(ray) * at_viewer;
    if (abs(ray.z) > 0.01) {
        float2 t = clamp(falloff * rise * ray.z, (float2)-40.0, (float2)40.0);
        amount *= select(abs(t) < (float2)0.0001, (float2)1.0, (1.0 - exp(-t)) / t);
    }
    float2 layers = 1.0 - exp(-density * amount);
    return min(pow(max(layers.x, layers.y), height.w), height.z);
}

// The dome's colour in a direction, exposed: its two gradients by the angle from straight up, blended by the sun's side.
float3 wd_sky_colour(float3 ray)
{
    float elevation = asin(clamp(ray.z, -1.0, 1.0)) * 0.63661977;
    float h = sqrt(saturate(elevation)) * 15.0;
    uint i = min(uint(h), 14u);
    float t = h - float(i);
    float3 sun = lerp(wd_light.sky_sun[i].rgb, wd_light.sky_sun[i+1u].rgb, t);
    float3 opposite = lerp(wd_light.sky_opposite[i].rgb, wd_light.sky_opposite[i+1u].rgb, t);
    float side = lerp(wd_sun_side(ray), 0.5, saturate((elevation - 0.5) * 2.0));
    return lerp(opposite, sun, side) * saturate(2.0 * elevation + 1.0);
}
