// GTA V's fog over its world, as its shaders read it (GtaLighting.WorldFog.cs): the fog's constants (Gta5/fog.hlsl)
// and the fog rays', through Scene/light.hlsl's group; and the fog rays' map, how much of each pixel's ray
// through the fog the sun reaches (Gta5/world_fog_pass.hlsl), which darkens the fog's colour where it doesn't. With no
// world's sky, no fog; with no sun's shadow, no rays.
// Put after Scene/scene.hlsl, Scene/light.hlsl and Gta5/fog.hlsl.

struct WorldFog {
    GtaFog fog;
    // The fog rays: fogray_intensity, then fogray_nearfade and fogray_farfade (over the last cascade's reach).
    float4 rays;
};

ConstantBuffer<WorldFog> world_fog : register(b9, space3);
// How much of each ray the sun reaches, and its depth along the view: half the frame's size.
Texture2D<float4> fog_ray_map : register(t10, space3);

// globalFogRayIntensity: none without the sun's shadow.
float gta_fog_ray_strength()
{
    return (light.shadow_parameters.w > 0.5 ? world_fog.rays.x : 0.0);
}

// The fog rays' intensity: what the fog's colour is taken by at a pixel, from the map as it is (filtered).
float gta_fog_ray_intensity(float2 pixel)
{
    float strength = gta_fog_ray_strength();
    if (strength <= 0.0) {
        return 1.0;
    }
    float2 uv = pixel / ((float2)(dimensions(fog_ray_map)) * 2.0);
    float ray = fog_ray_map.SampleLevel(reflection_sampler, uv, 0.0).x;
    return saturate(lerp(1.0, ray, strength));
}

// The depth effects (with the fog rays in the forward pass): a forward-drawn surface of the world taken through the world's fog, by
// its place relative to the scene's origin (the camera, in the world) and its pixel.
float4 gta_world_fogged(float4 colour, float3 place, float2 pixel)
{
    float4 fog = gta_fog(world_fog.fog, place - (scene.eye.xyz - scene.origin.xyz), 1.0);
    fog = float4(fog.rgb * gta_fog_ray_intensity(pixel), fog.a);
    return float4(lerp(colour.rgb, fog.rgb, fog.a), colour.a);
}
