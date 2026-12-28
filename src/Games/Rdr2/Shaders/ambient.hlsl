// The light Red Dead Redemption 2's world takes from around it rather than from the key light, as its ambient_map effect
// works it out (Rdr2/ambient_build.hlsl) and its deferred lighting reads it (Rdr2/ambient_light.hlsl): spherical harmonics
// of the light arriving at each place of two maps seen from above, one round the camera and one of the whole world, and
// the ambient volumes (its amvg- tiles), how open the ground is to each side at 4 m steps.
// What both share: the constants (Rdr2AmbientMap.cs), and the harmonics. The maps' v runs north, as the volumes' does; the
// game's tiles of heights, albedo and bent normals run south.

struct Rdr2AmbientMaps {
    // The map round the camera: its south-west corner, one over its size in metres, and one where there are maps.
    float4 near;
    // The light map round it, the same: twice as far, for what bounces in from outside.
    float4 near_light;
    // The world's corner and one over its size; then how much of all this light is taken (indirect_light_multiplier).
    float4 world;
    // The middle the maps round the camera are made about, then the camera's height for the sky.
    float4 middle;
    // The sky's tint by its intensity, then how far up from the horizon it's faded in.
    float4 sky;
    // How the sky's light fades with the distance from the camera (from, to, least).
    float4 sky_falloff;
    // How much light bounces, and how wide the cone it's gathered in is.
    float4 bounce;
    // How much of the key light, and of the light of the sky round it, goes by how open a place is; how much rougher its
    // highlight is than the surface.
    float4 direct;
    // How a reflection goes by how open the place is, near the camera: times and plus; from how far off it goes by it as it
    // is, and one over how much farther till it does.
    float4 reflected;
    // The light its lamps are taken to fill an interior with: on what faces up, and on every side.
    float4 room_down;
    float4 room_up;
    // The tiles held of the heights, albedo and bent normals, by their place in the atlas (4 by 4): the tile's number, or -1.
    int4 tiles[4];
    // The ambient volumes' (8 by 8).
    int4 volumes[16];
};

// The maps hold a sixteenth of the light: a sky by day, times all it is multiplied by, nears what half floats hold.
static const float RDR2_AMBIENT_SCALE = 16.0;

// The atlases: 4 by 4 tiles of 512 m, and 8 by 8 volumes of 256 m, each repeating every 2048 m.
static const float RDR2_ATLAS_METRES = 2048.0;
static const float RDR2_TILE_METRES = 512.0;
static const int RDR2_TILES = 24;
static const float RDR2_VOLUME_METRES = 256.0;
static const int RDR2_VOLUMES = 48;
static const float RDR2_VOLUME_HEIGHT = 32.0;

// Whether the tile a place is in is held: tiles count from the west, then from the north.
bool rdr2_tile_held(Rdr2AmbientMaps maps, float2 place)
{
    int2 tile = int2(floor(float2(place.x - maps.world.x, maps.world.y + 1.0 / maps.world.z - place.y) / RDR2_TILE_METRES));
    if (any(tile < 0) || any(tile >= RDR2_TILES)) {
        return false;
    }
    return maps.tiles[tile.y & 3][tile.x & 3] == tile.x + tile.y * RDR2_TILES;
}

// And the volume.
bool rdr2_volume_held(Rdr2AmbientMaps maps, float2 place)
{
    int2 tile = int2(floor(float2(place.x - maps.world.x, maps.world.y + 1.0 / maps.world.z - place.y) / RDR2_VOLUME_METRES));
    if (any(tile < 0) || any(tile >= RDR2_VOLUMES)) {
        return false;
    }
    int slot = (tile.y & 7) * 8 + (tile.x & 7);
    return maps.volumes[slot >> 2][slot & 3] == tile.x + tile.y * RDR2_VOLUMES;
}

// The sky as it's reflected: every way round on a square (an octahedron unfolded, its upper half in the middle), with how
// rough a surface is up its mips.
static const float RDR2_REFLECTION_MIPS = 5.0;
static const float RDR2_REFLECTION_TEXELS = 256.0;

float2 rdr2_reflection_uv(float3 way)
{
    float2 flat = way.xy / (abs(way.x) + abs(way.y) + abs(way.z));
    if (way.z < 0.0) {
        flat = (1.0 - abs(flat.yx)) * select(flat >= 0.0, (float2)1.0, (float2)-1.0);
    }
    return flat * 0.5 + 0.5;
}

float3 rdr2_reflection_way(float2 uv)
{
    float2 flat = uv * 2.0 - 1.0;
    float3 way = float3(flat, 1.0 - abs(flat.x) - abs(flat.y));
    if (way.z < 0.0) {
        way.xy = (1.0 - abs(way.yx)) * select(way.xy >= 0.0, (float2)1.0, (float2)-1.0);
    }
    return normalize(way);
}

// Light from every way, to the second order: the constant, then by y, z, x, then xy, yz, z squared, xz, x squared less y
// squared.
struct Rdr2Harmonics {
    float3 c[9];
};

Rdr2Harmonics rdr2_no_light()
{
    Rdr2Harmonics light = (Rdr2Harmonics)0;
    return light;
}

// Light from a way (over its solid angle) added in, by the harmonics' constants times the game's own 16 pi / 17.
void rdr2_add_light(inout Rdr2Harmonics light, float3 way, float3 colour)
{
    light.c[0] += 0.834096 * colour;
    light.c[1] += 1.444698 * way.y * colour;
    light.c[2] += 1.444698 * way.z * colour;
    light.c[3] += 1.444698 * way.x * colour;
    light.c[4] += 3.230438 * way.x * way.y * colour;
    light.c[5] += 3.230438 * way.y * way.z * colour;
    light.c[6] += 0.932549 * (3.0 * way.z * way.z - 1.0) * colour;
    light.c[7] += 3.230438 * way.x * way.z * colour;
    light.c[8] += 1.615219 * (way.x * way.x - way.y * way.y) * colour;
}

// The harmonics as a map's seven layers hold them: the first seven, with the eighth's colours in the alphas of the middle
// three layers and the ninth's in the first three's.
static const uint RDR2_HARMONIC_LAYERS = 7u;

float4 rdr2_harmonic_layer(Rdr2Harmonics light, uint layer)
{
    float rest = 0.0;
    if (layer < 3u) {
        rest = light.c[8][layer];
    } else if (layer < 6u) {
        rest = light.c[7][layer - 3u];
    }
    return float4(light.c[layer], rest);
}

Rdr2Harmonics rdr2_read_light(Texture2DArray<float4> map, SamplerState filtering, float2 uv)
{
    Rdr2Harmonics light = (Rdr2Harmonics)0;
    for (uint layer = 0u; layer < RDR2_HARMONIC_LAYERS; layer++) {
        float4 texel = map.SampleLevel(filtering, float3(uv, float(layer)), 0.0);
        light.c[layer] = texel.rgb;
        if (layer < 3u) {
            light.c[8][layer] = texel.a;
        } else if (layer < 6u) {
            light.c[7][layer - 3u] = texel.a;
        }
    }
    return light;
}

// The irradiance on a surface facing a way.
float3 rdr2_irradiance(Rdr2Harmonics light, float3 n)
{
    float3 sum = 0.886228 * light.c[0] + 1.023328 * (n.y * light.c[1] + n.z * light.c[2] + n.x * light.c[3])
        + 0.785398 * (1.092548 * (n.x * n.y * light.c[4] + n.y * n.z * light.c[5] + n.x * n.z * light.c[7])
            + (0.946176 * n.z * n.z - 0.315392) * light.c[6] + 0.546274 * (n.x * n.x - n.y * n.y) * light.c[8]);
    return max(sum, (float3)0.0);
}
