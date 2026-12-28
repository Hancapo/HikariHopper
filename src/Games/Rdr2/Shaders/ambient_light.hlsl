// The light a surface of Red Dead Redemption 2's world takes from around it, as its deferred lighting reads it
// (tiled_lighting's CS_TiledLighting_directional): the irradiance of the ambient map round the camera, or of the world's
// past it (Rdr2/ambient_build.hlsl), by how open the ambient volumes have the place to the side it faces.
// Put after Rdr2/light.hlsl and Rdr2/ambient.hlsl.

ConstantBuffer<Rdr2AmbientMaps> ambient_maps : register(b32, space3);
static const SamplerState ambient_wrap = samplers[samplerIndices2[33]];
static const SamplerState ambient_clamp = samplers[samplerIndices2[34]];
Texture2DArray<float4> ambient_near : register(t35, space3);
Texture2DArray<float4> ambient_world : register(t36, space3);
// The ambient volumes: the height each starts at, then how open a place is to the east, west, north and south, and up and
// down.
Texture2D<float4> volume_base : register(t37, space3);
Texture3D<float4> volume_sides : register(t38, space3);
Texture3D<float4> volume_ends : register(t39, space3);

Texture2D<float4> sky_reflection : register(t40, space3);

// The clouds' shadow over the ground (Rdr2/clouds.hlsl): how much of the key light they take, and where its map is: its
// corner at sea level and one over its span, then how far towards the light a metre up goes.
struct Rdr2CloudShadow {
    float4 map;
    float4 way;
};

ConstantBuffer<Rdr2CloudShadow> cloud_shadow : register(b41, space3);
Texture2D<float4> cloud_shadow_map : register(t42, space3);

// How much of the key light the clouds let through to a place.
float rdr2_cloud_light(float3 world_position)
{
    float3 place = world_position + scene.origin.xyz;
    float2 uv = (place.xy - cloud_shadow.way.xy * place.z - cloud_shadow.map.xy) * cloud_shadow.map.z;
    // Nothing's taken past the map's edge, nor without one.
    return 1.0 - cloud_shadow_map.SampleLevel(ambient_clamp, uv, 0.0).r;
}

// Whether the world has its ambient maps.
bool rdr2_ambient_mapped()
{
    return rdr2_sky_lit() && ambient_maps.near.w > 0.5;
}

// The sky and ground along a reflection, by how rough the surface is.
float3 rdr2_reflected_sky(float3 direction, float roughness)
{
    return sky_reflection.SampleLevel(ambient_clamp, rdr2_reflection_uv(direction),
        saturate(roughness) * (RDR2_REFLECTION_MIPS - 1.0)).rgb * RDR2_AMBIENT_SCALE;
}

// How much of a reflection is kept for the ambient on the same surface (its irradiance over pi), as the game limits it: the
// reflection map knows nothing of what stands between a place and the sky, the ambient does.
float rdr2_reflection_kept(float3 reflection, float3 ambient, float ndotv, float roughness)
{
    static const float3 LUMINANCE = float3(0.2125, 0.7154, 0.0721);
    // The game's probe has seven mips.
    float level = saturate(roughness) * 6.0 + 0.0001;
    float room = max(max(9.13681 * exp2(6.85741 - 2.0 * level), 9.70809 * exp2(7.085 - level - 0.403181 * level * level)) * ndotv, 1.26816);
    float most = dot(ambient, LUMINANCE) / 3.14159265 * room;
    return most / max(most + dot(reflection, LUMINANCE), 0.0001);
}

// How open a place is to the side a surface faces: across, then up or down.
float rdr2_openness(float4 sides, float2 ends, float3 n)
{
    float open = sides.x * saturate(n.x) + sides.y * saturate(-n.x);
    open = lerp(open, sides.z, saturate(n.y));
    open = lerp(open, sides.w, saturate(-n.y));
    open = lerp(open, ends.x, saturate(n.z));
    return lerp(open, ends.y, saturate(-n.z));
}

// What the volumes have in the open, where none is held.
static const float4 OPEN_SIDES = float4(0.62, 0.62, 0.62, 0.62);
static const float2 OPEN_ENDS = float2(0.95, 0.07);

float rdr2_volume_openness(float3 place, float3 n)
{
    float open = rdr2_openness(OPEN_SIDES, OPEN_ENDS, n);
    if (!rdr2_volume_held(ambient_maps, place.xy)) {
        return open;
    }
    // At the place, and a texel's half out from it, as what stands there shades the texel it's in.
    float held = 0.0;
    for (int i = 0; i < 2; i++) {
        float3 at = place + n * (2.0 * float(i));
        float2 uv = (at.xy - ambient_maps.world.xy) / RDR2_ATLAS_METRES;
        float up = (at.z - volume_base.SampleLevel(ambient_wrap, uv, 0.0).r) / RDR2_VOLUME_HEIGHT;
        up = clamp(up, 0.0625, 0.9375);
        held = max(held, rdr2_openness(volume_sides.SampleLevel(ambient_wrap, float3(uv, up), 0.0),
            volume_ends.SampleLevel(ambient_wrap, float3(uv, up), 0.0).rg, n));
    }
    // The volumes are held out to 768 m at least.
    return lerp(held, open, saturate((length(place.xy - ambient_maps.middle.xy) - 640.0) / 100.0));
}

// The light coming from the key light's way: its own, and that of the sky round it, each less where a place isn't open.
float3 rdr2_open_sun(float open)
{
    return rdr2_sky_sun().rgb * lerp(1.0, open, ambient_maps.direct.x) + rdr2_sky_round().rgb * lerp(1.0, open, ambient_maps.direct.y);
}

// How much of a reflection a place's openness leaves: near the camera, more than that.
float rdr2_open_reflection(float open, float away)
{
    return lerp(saturate(open * ambient_maps.reflected.x + ambient_maps.reflected.y), open, saturate((away - ambient_maps.reflected.z) * ambient_maps.reflected.w));
}

// What an interior's lamps are taken to fill it with, on a surface facing a way.
float3 rdr2_room_ambient(float3 n)
{
    return ambient_maps.room_down.rgb * saturate(n.z) + ambient_maps.room_up.rgb;
}

// The irradiance over pi on a surface at a place (relative to the scene's origin) facing a way, as open as it is that way.
float3 rdr2_ambient_light(float3 world_position, float3 n, float open)
{
    float3 place = world_position + scene.origin.xyz;
    float2 uv = (place.xy - ambient_maps.near.xy) * ambient_maps.near.z;
    float2 out_there = abs(uv - 0.5);
    float edge = saturate((max(out_there.x, out_there.y) - 0.42) / 0.07);
    float3 light = (float3)0.0;
    if (edge < 1.0) {
        light = rdr2_irradiance(rdr2_read_light(ambient_near, ambient_clamp, uv), n) * (1.0 - edge);
    }
    if (edge > 0.0) {
        light += rdr2_irradiance(rdr2_read_light(ambient_world, ambient_clamp,
            (place.xy - ambient_maps.world.xy) * ambient_maps.world.z), n) * edge;
    }
    return light * (ambient_maps.world.w * open * RDR2_AMBIENT_SCALE / 3.14159265);
}
