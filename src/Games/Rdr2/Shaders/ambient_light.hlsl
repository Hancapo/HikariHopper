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

// Whether the world has its ambient maps.
bool rdr2_ambient_mapped()
{
    return rdr2_sky_lit() && ambient_maps.near.w > 0.5;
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

// The irradiance over pi on a surface at a place (relative to the scene's origin) facing a way.
float3 rdr2_ambient_light(float3 world_position, float3 n)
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
    return light * (ambient_maps.world.w * rdr2_volume_openness(place, n) * RDR2_AMBIENT_SCALE / 3.14159265);
}
