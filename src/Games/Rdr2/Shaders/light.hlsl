// What Red Dead Redemption 2's material (Rdr2/material.hlsl, RedFury's viewer_material.hlsl) reads of its light, from
// the viewer's (Scene/light.hlsl), in RedFury's units. RedFury's diffuse is divided by pi and lit by the sun's illuminance; the
// viewer's light, GTA's, has no pi in its lighting, so the sun's illuminance is its colour times pi. The ambient is
// irradiance over pi in both, and the reflection map holds radiance, as RedFury's sky does. Put after Scene/light.hlsl.

// The camera, relative to the scene's origin, where the material's positions are.
float3 rdr2_eye()
{
    return scene.eye.xyz - scene.origin.xyz;
}

// RDR2's block of the light's game vectors (Scene/light.hlsl's light.game, Rdr2Lighting.LightBlock), from its start: its
// sky's light on its world, in its own units, written each frame on the GPU (Rdr2/sky.hlsl's cs_rdr2_sky_light): the key
// light's illuminance, with one in w where it's given (none outside an RDR2 world with its sky); then its ambient cube
// (+x, -x, +z, +y, -y, -z), the irradiance over pi on what faces each; then the light of the sky round the key light, which
// is taken to come from its way too.
static const uint RDR2_LIGHT = 11u;

float4 rdr2_sky_sun()
{
    return light.game[RDR2_LIGHT];
}

float3 rdr2_sky_ambient(uint face)
{
    return light.game[RDR2_LIGHT + 1u + face].rgb;
}

float4 rdr2_sky_round()
{
    return light.game[RDR2_LIGHT + 7u];
}

// Whether the world is lit by RDR2's own sky, in its own units (Rdr2WorldPasses.cs).
bool rdr2_sky_lit()
{
    return rdr2_sky_sun().w > 0.5;
}

// The key light's illuminance, as RedFury's sun_colour_intensity.xyz * w: RDR2's sky's with the light round it, or the
// viewer's.
float3 rdr2_sun()
{
    return (rdr2_sky_lit() ? rdr2_sky_sun().rgb + rdr2_sky_round().rgb : light.sun_colour.rgb * 3.14159265359);
}

// RDR2's sky's ambient cube for a unit normal, as the game reads its ambient cube: each axis's face it faces, by the
// square of the normal along it.
float3 rdr2_ambient_cube(float3 n)
{
    float3 x = (n.x < 0.0 ? rdr2_sky_ambient(1u) : rdr2_sky_ambient(0u));
    float3 y = (n.y < 0.0 ? rdr2_sky_ambient(4u) : rdr2_sky_ambient(3u));
    float3 z = (n.z < 0.0 ? rdr2_sky_ambient(5u) : rdr2_sky_ambient(2u));
    return n.x * n.x * x + n.y * n.y * y + n.z * n.z * z;
}

// Irradiance over pi for a unit normal: RedFury's sky harmonics; RDR2's sky's ambient cube, or the viewer's ambient
// hemisphere.
float3 sky_irradiance(float3 n)
{
    return (rdr2_sky_lit() ? rdr2_ambient_cube(n) : timecycle_ambient(n));
}

// Rdr2/ambient_light.hlsl's.
bool rdr2_ambient_mapped();
float3 rdr2_reflected_sky(float3 direction, float roughness);

// The sky along a reflection: RedFury's sky-view LUT; with RDR2's sky, its own reflection map, or its ambient cube that way
// without the game's maps, else the reflection map (sky and the drawable itself), at a mip as rough as the surface.
float3 rdr2_sky(float3 direction, float roughness)
{
    if (rdr2_ambient_mapped()) {
        return rdr2_reflected_sky(normalize(direction), roughness);
    }
    float level = clamp(roughness, 0.0, 1.0) * max(light.reflection.x - 1.0, 0.0);
    float3 mapped = reflection_map.SampleLevel(reflection_sampler, paraboloid_uv(direction), level).rgb;
    return (rdr2_sky_lit() ? rdr2_ambient_cube(normalize(direction)) : mapped);
}

// No atmosphere between the camera and a drawable in the viewer.
float3 apply_aerial_perspective(float3 colour, float3 world_position, float2 pixel)
{
    return colour;
}
