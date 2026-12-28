// Red Dead Redemption 2's ambient map, built as its ambient_map effect builds it (checked against the game's compiled
// programs), from the sky and from its maps of the ground: tiles of 512 m round the camera and one of the whole world, each
// the ground's height, its albedo and the way it's most open to the sky, with how wide.
//   - The sky (cs_rdr2_ambient_sky, the game's CS_AmbientMapSky16): from each of 64 by 64 places over the world, 16 ways over
//     the upper half of the sky, those the ground leaves open there; then blurred (CS_AmbientMapSkyBlur).
//   - The light map (CS_LightMapCascade0FirstBounce, CS_LightMapCascade0AddAmbient, CS_LightMapCascade1): what the ground
//     sends back up of the key light, where it isn't in the ground's own shadow, and of the ambient on it; over 512 m
//     round the camera and over the world; then its mips.
//   - The ambient (CS_AmbientMapCascade0, CS_AmbientMapCascade1): the sky by how open the place is, and what bounces in from
//     the light map: from below, and from eight ways round, each as far off as the nearest thing that way.
//   - What a surface reflects (the game's reflection probe, filtered by its prefilter_env_map): the sky and its clouds, over the
//     ground's light, by how rough the surface is. The game draws the world round the camera into its probe too.
// The light map takes in the ambient the ambient's worked out from: each is built twice over. The lamps the
// game adds to its light map and its clouds' shadows are left out. It's built when the light changes, and as the clouds move.
// Put after Rdr2/sky.hlsl and Rdr2/ambient.hlsl.

ConstantBuffer<Rdr2AmbientMaps> ambient_maps : register(b0, space3);
static const SamplerState ambient_wrap = samplers[samplerIndices2[1]];
static const SamplerState ambient_clamp = samplers[samplerIndices2[2]];
Texture2D<float4> tile_bent : register(t3, space3);
Texture2D<float4> tile_albedo : register(t4, space3);
Texture2D<float4> tile_height : register(t5, space3);
Texture2D<float4> world_bent : register(t6, space3);
Texture2D<float4> world_albedo : register(t7, space3);
Texture2D<float4> world_height : register(t8, space3);
// How far the nearest thing is to the east, west, north and south, over a kilometre, its fourth root.
Texture2D<float4> tile_reach : register(t9, space3);

Texture2DArray<float4> light_in : register(t0, space4);
Texture2D<float4> map_in : register(t1, space4);
// The clouds all round (Rdr2/clouds.hlsl's cs_rdr2_clouds_round), and how much of the sky they cover.
Texture2D<float4> clouds_round : register(t4, space4);
RWTexture2DArray<float4> light_out : register(u2, space4);
RWTexture2D<float4> map_out : register(u3, space4);

static const float AMBIENT_NEAR = 256.0;

float2 world_uv(float2 place)
{
    return (place - ambient_maps.world.xy) * ambient_maps.world.z;
}

// The game's own maps' coordinates, which run south: the world's, and the tiles' atlas's.
float2 world_ground_uv(float2 place)
{
    float2 uv = world_uv(place);
    return float2(uv.x, 1.0 - uv.y);
}

float2 tile_uv(float2 place)
{
    return world_ground_uv(place) / (ambient_maps.world.z * RDR2_ATLAS_METRES);
}

float ground_height(float2 place, bool held)
{
    float value = (held ? tile_height.SampleLevel(ambient_wrap, tile_uv(place), 0.0).r
        : world_height.SampleLevel(ambient_clamp, world_ground_uv(place), 0.0).r);
    return value * 786.0 - 57.0;
}

// The way the ground's most open to the sky, and how open (one less the cosine of the cone's half angle).
float4 ground_open(float3 bent)
{
    float2 across = bent.xy * 2.0 - 1.0;
    return float4(normalize(float3(across, 1.0 - length(across))), bent.z);
}

// The sky's light from a way at or over the horizon, with its clouds, as fine as a mip of theirs.
float3 clouded_sky(float3 way, float height, float mip)
{
    float4 clouds = clouds_round.SampleLevel(ambient_clamp, rdr2_reflection_uv(way), mip);
    return rdr2_sky_radiance(way, height) * (1.0 - saturate(clouds.a)) + clouds.rgb * RDR2_AMBIENT_SCALE;
}

// The light from a way as a reflection meets it: the sky, without its sun and moon, and below the horizon the ground
// round the camera, as the light map has it on the whole.
float3 reflected_light(float3 way, float height, float3 ground, float mip)
{
    float3 sky = clouded_sky(normalize(float3(way.xy, max(way.z, 0.0))), height, mip);
    return lerp(ground, sky, smoothstep(-0.05, 0.05, way.z));
}

void sky_reflection(uint2 id, uint level)
{
    float size = float(uint(RDR2_REFLECTION_TEXELS) >> level);
    float3 n = rdr2_reflection_way((float2(id) + 0.5) / size);
    float height = abs(dome.atmosphere.heights.w - ambient_maps.middle.z);
    // The light map holds a third of what the ground sends back.
    float3 ground = map_in.SampleLevel(ambient_clamp, (float2)0.5, 4.0).rgb * (RDR2_AMBIENT_SCALE / 0.3);
    float roughness = float(level) / (RDR2_REFLECTION_MIPS - 1.0);
    float alpha = roughness * roughness;
    float3 side = normalize(abs(n.z) < 0.99 ? cross(n, float3(0.0, 0.0, 1.0)) : cross(n, float3(1.0, 0.0, 0.0)));
    float3 other = cross(n, side);
    float3 sum = (float3)0.0;
    float weight = 0.0;
    uint count = (level == 0u ? 1u : 64u);
    for (uint i = 0u; i < count; i++) {
        // Ways round GGX's half vectors, for a surface seen straight on.
        float across = (float(i) + (level == 0u ? 0.0 : 0.5)) / float(count);
        float bearing = rdr2_radical_inverse(i) * 6.2831853;
        float up = sqrt((1.0 - across) / (1.0 + (alpha * alpha - 1.0) * across));
        float out_there = sqrt(max(1.0 - up * up, 0.0));
        float3 h = side * (out_there * cos(bearing)) + other * (out_there * sin(bearing)) + n * up;
        float3 way = reflect(-n, h);
        float facing = dot(way, n);
        if (facing > 0.0) {
            sum += reflected_light(way, height, ground, float(level)) * facing;
            weight += facing;
        }
    }
    map_out[id] = float4(sum / (weight * RDR2_AMBIENT_SCALE), 1.0);
}

[numthreads(8, 8, 1)]
void cs_rdr2_reflection_0(uint3 id : SV_DispatchThreadID) { sky_reflection(id.xy, 0u); }

[numthreads(8, 8, 1)]
void cs_rdr2_reflection_1(uint3 id : SV_DispatchThreadID) { sky_reflection(id.xy, 1u); }

[numthreads(8, 8, 1)]
void cs_rdr2_reflection_2(uint3 id : SV_DispatchThreadID) { sky_reflection(id.xy, 2u); }

[numthreads(8, 8, 1)]
void cs_rdr2_reflection_3(uint3 id : SV_DispatchThreadID) { sky_reflection(id.xy, 3u); }

[numthreads(8, 8, 1)]
void cs_rdr2_reflection_4(uint3 id : SV_DispatchThreadID) { sky_reflection(id.xy, 4u); }

float3 key_way()
{
    return dome.night.key_way.xyz;
}

[numthreads(8, 8, 1)]
void cs_rdr2_ambient_sky(uint3 id : SV_DispatchThreadID)
{
    float2 uv = (float2(id.xy) + 0.5) / 64.0;
    float2 place = ambient_maps.world.xy + uv / ambient_maps.world.z;
    float4 open = ground_open(world_bent.SampleLevel(ambient_clamp, float2(uv.x, 1.0 - uv.y), 0.0).rgb);
    float height = abs(dome.atmosphere.heights.w - ambient_maps.middle.z);
    // Further from the camera the sky's light fades, as the game has its haze take it.
    float3 falloff = ambient_maps.sky_falloff.xyz;
    float near = 1.0 - length((place - ambient_maps.middle.xy) * ambient_maps.world.z);
    float fade = lerp(falloff.z, 1.0, saturate((near - falloff.x) / (falloff.y - falloff.x)));
    Rdr2Harmonics light = rdr2_no_light();
    for (uint i = 0u; i < 16u; i++) {
        float up = 1.0 - (float(i) + 0.5) / 16.0;
        float across = sqrt(1.0 - up * up);
        float bearing = rdr2_radical_inverse(i) * 6.2831853;
        float3 way = float3(across * cos(bearing), across * sin(bearing), up);
        if (dot(open.xyz, way) < 1.0 - open.w) {
            continue;
        }
        float3 colour = clouded_sky(way, height, 4.0) * saturate(up / ambient_maps.sky.w) * ambient_maps.sky.rgb;
        rdr2_add_light(light, way, colour * (fade * 6.2831853 / 16.0 / RDR2_AMBIENT_SCALE));
    }
    for (uint layer = 0u; layer < RDR2_HARMONIC_LAYERS; layer++) {
        light_out[uint3(id.xy, layer)] = rdr2_harmonic_layer(light, layer);
    }
}

[numthreads(8, 8, 1)]
void cs_rdr2_ambient_sky_blur(uint3 id : SV_DispatchThreadID)
{
    for (uint layer = 0u; layer < RDR2_HARMONIC_LAYERS; layer++) {
        float4 sum = (float4)0.0;
        for (int y = -1; y <= 1; y++) {
            for (int x = -1; x <= 1; x++) {
                int2 at = clamp(int2(id.xy) + int2(x, y), (int2)0, (int2)63);
                sum += light_in.Load(int4(at, layer, 0)) * ((x == 0 ? 0.5 : 0.25) * (y == 0 ? 0.5 : 0.25));
            }
        }
        light_out[uint3(id.xy, layer)] = sum;
    }
}

// What the ground at a place sends back up: a third of its albedo (the game's), of the key light where the ground doesn't
// shade itself from it, and of an ambient. Metres between the heights its normal's from.
float3 ground_light(float2 place, bool held, float step, float3 albedo, float3 bent, Rdr2Harmonics ambient)
{
    float height = ground_height(place, held);
    float3 n = normalize(cross(float3(step, 0.0, ground_height(place + float2(step, 0.0), held) - height),
        float3(0.0, step, ground_height(place + float2(0.0, step), held) - height)));
    float3 key = key_way();
    float lit = saturate((dot(key, ground_open(bent).xyz) - 0.3) * 5.0);
    lit = lit * lit * (3.0 - 2.0 * lit);
    // The key light by its multiplier once, and the light round it by the tint, as the game has them here.
    float4 round_it = sky_light.Load<float4>(7 * 16);
    float3 direct = (asfloat(sky_light.Load3(0)) / max(round_it.w, 0.0001) + round_it.rgb * dome.night.key_light.rgb) * (saturate(dot(n, key)) * lit / (3.14159265 * RDR2_AMBIENT_SCALE));
    return albedo * (0.3 * direct + 0.095493 * ambient_maps.world.w * rdr2_irradiance(ambient, n));
}

void world_light(uint2 id, bool first)
{
    float2 uv = (float2(id) + 0.5) / 128.0;
    float2 ground = float2(uv.x, 1.0 - uv.y);
    float3 bent = world_bent.SampleLevel(ambient_clamp, ground, 0.0).rgb;
    Rdr2Harmonics ambient = rdr2_read_light(light_in, ambient_clamp, uv);
    if (first) {
        // Before there's an ambient: the sky, by how open the ground is.
        for (int i = 0; i < 9; i++) {
            ambient.c[i] *= bent.z;
        }
    }
    float3 albedo = world_albedo.SampleLevel(ambient_clamp, ground, 0.0).rgb;
    map_out[id] = float4(ground_light(ambient_maps.world.xy + uv / ambient_maps.world.z, false, 48.0, albedo, bent, ambient), 1.0);
}

[numthreads(8, 8, 1)]
void cs_rdr2_light_world_first(uint3 id : SV_DispatchThreadID)
{
    world_light(id.xy, true);
}

[numthreads(8, 8, 1)]
void cs_rdr2_light_world(uint3 id : SV_DispatchThreadID)
{
    world_light(id.xy, false);
}

// How far into the world's map a place is taken from: nought near the camera, one at the near map's edge.
float outwards(float2 place)
{
    return saturate((length(place - ambient_maps.middle.xy) - 0.375 * AMBIENT_NEAR) / (0.125 * AMBIENT_NEAR));
}

void near_light(uint2 id, bool first)
{
    float2 place = ambient_maps.near_light.xy + (float2(id) + 0.5) / (256.0 * ambient_maps.near_light.z);
    float2 whole = world_uv(place);
    float out_there = outwards(place);
    // The ambient of the last pass: the world's at first, then the near map's.
    Rdr2Harmonics ambient = rdr2_read_light(light_in, ambient_clamp,
        (first ? whole : (place - ambient_maps.near.xy) * ambient_maps.near.z));
    bool held = rdr2_tile_held(ambient_maps, place);
    float3 bent = (held ? tile_bent.SampleLevel(ambient_wrap, tile_uv(place), 0.0).rgb
        : world_bent.SampleLevel(ambient_clamp, world_ground_uv(place), 0.0).rgb);
    float3 albedo = (held ? tile_albedo.SampleLevel(ambient_wrap, tile_uv(place), 0.0).rgb
        : world_albedo.SampleLevel(ambient_clamp, world_ground_uv(place), 0.0).rgb);
    float3 near = ground_light(place, held, (held ? 2.0 : 48.0), albedo, bent, ambient);
    map_out[id] = float4(lerp(near, map_in.SampleLevel(ambient_clamp, whole, 0.0).rgb, out_there), 1.0);
}

[numthreads(8, 8, 1)]
void cs_rdr2_light_near_first(uint3 id : SV_DispatchThreadID)
{
    near_light(id.xy, true);
}

[numthreads(8, 8, 1)]
void cs_rdr2_light_near(uint3 id : SV_DispatchThreadID)
{
    near_light(id.xy, false);
}

// A light map's mip from the one above it.
[numthreads(8, 8, 1)]
void cs_rdr2_light_mip(uint3 id : SV_DispatchThreadID)
{
    int2 at = int2(id.xy) * 2;
    map_out[id.xy] = 0.25 * (map_in.Load(int3(at, 0)) + map_in.Load(int3(at + int2(1, 0), 0)) + map_in.Load(int3(at + int2(0, 1), 0))
        + map_in.Load(int3(at + int2(1, 1), 0)));
}

// The light bouncing in from a way round, off what stands a way off there: the light map that far out, over as wide a
// cone, and less from far off.
void add_bounce(inout Rdr2Harmonics light, float2 uv, float3 way, float2 across, float metres, float most, float size, float texels)
{
    float off = min(metres, most) / size;
    float level = min(log2(1.0 + off * ambient_maps.bounce.y * texels), 4.0);
    float3 colour = map_in.SampleLevel(ambient_clamp, uv + across * off, level).rgb;
    float weight = (1.0 - 0.5 * saturate((metres - 10.0) * 0.00101)) * ambient_maps.bounce.x * 0.523599;
    rdr2_add_light(light, way, colour * weight);
}

void ambient_at(uint2 id, float2 whole, float open, float2 uv, float4 reach, float most, float size, float texels)
{
    Rdr2Harmonics light = rdr2_read_light(light_in, ambient_clamp, whole);
    for (int i = 0; i < 9; i++) {
        light.c[i] *= open;
    }
    // From below, a third of the sphere; then from the four sides and between them, a twelfth each.
    rdr2_add_light(light, float3(0.0, 0.0, -1.0), map_in.SampleLevel(ambient_clamp, uv, 0.0).rgb * (ambient_maps.bounce.x * 2.094395));
    static const float HALF = 0.70710678;
    add_bounce(light, uv, float3(1.0, 0.0, 0.0), float2(1.0, 0.0), reach.x, most, size, texels);
    add_bounce(light, uv, float3(-1.0, 0.0, 0.0), float2(-1.0, 0.0), reach.y, most, size, texels);
    add_bounce(light, uv, float3(0.0, 1.0, 0.0), float2(0.0, 1.0), reach.z, most, size, texels);
    add_bounce(light, uv, float3(0.0, -1.0, 0.0), float2(0.0, -1.0), reach.w, most, size, texels);
    add_bounce(light, uv, float3(HALF, -HALF, 0.0), float2(1.0, -1.0), 0.5 * (reach.w + reach.x), most, size, texels);
    add_bounce(light, uv, float3(-HALF, HALF, 0.0), float2(-1.0, 1.0), 0.5 * (reach.z + reach.y), most, size, texels);
    add_bounce(light, uv, float3(HALF, HALF, 0.0), float2(1.0, 1.0), 0.5 * (reach.z + reach.x), most, size, texels);
    add_bounce(light, uv, float3(-HALF, -HALF, 0.0), float2(-1.0, -1.0), 0.5 * (reach.w + reach.y), most, size, texels);
    for (uint layer = 0u; layer < RDR2_HARMONIC_LAYERS; layer++) {
        light_out[uint3(id, layer)] = rdr2_harmonic_layer(light, layer);
    }
}

// How far things are where no tile tells: as far as the middle of what the tiles tell.
static const float FAR_OFF = 60.0;

[numthreads(8, 8, 1)]
void cs_rdr2_ambient_near(uint3 id : SV_DispatchThreadID)
{
    float2 place = ambient_maps.near.xy + (float2(id.xy) + 0.5) / (128.0 * ambient_maps.near.z);
    float open = world_bent.SampleLevel(ambient_clamp, world_ground_uv(place), 0.0).b;
    if (rdr2_tile_held(ambient_maps, place)) {
        open = lerp(tile_bent.SampleLevel(ambient_wrap, tile_uv(place), 0.0).b, open, outwards(place));
    }
    float4 reach = (float4)FAR_OFF;
    if (rdr2_volume_held(ambient_maps, place)) {
        // The volumes' tiles run north, as this map does.
        reach = tile_reach.SampleLevel(ambient_wrap, (place - ambient_maps.world.xy) / RDR2_ATLAS_METRES, 0.0);
        reach *= reach;
        reach *= reach * 1000.0;
    }
    ambient_at(id.xy, world_uv(place), open, (place - ambient_maps.near_light.xy) * ambient_maps.near_light.z, reach, 128.0, 512.0, 256.0);
}

[numthreads(8, 8, 1)]
void cs_rdr2_ambient_world(uint3 id : SV_DispatchThreadID)
{
    float2 uv = (float2(id.xy) + 0.5) / 128.0;
    float open = world_bent.SampleLevel(ambient_clamp, float2(uv.x, 1.0 - uv.y), 0.0).b;
    ambient_at(id.xy, uv, open, uv, (float4)FAR_OFF, 1.0e6, 1.0 / ambient_maps.world.z, 128.0);
}
