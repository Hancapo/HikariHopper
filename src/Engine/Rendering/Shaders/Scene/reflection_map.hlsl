// The reflection map drawables reflect, laid out as GTA V's is: a dual paraboloid, the upper hemisphere on the right
// half and the lower on the left, which PS_directional_ambient samples at a mip chosen by gloss (a game's material
// lighting does the same). The game renders its world and sky into it; the viewer has only the sky (Scene/sky_system.hlsl,
// brightened as the game's reflection pass is) and, below the horizon, a stand-in ground in the sky map and the
// backdrop's floor (its colour and grid, from the camera) in the map drawables reflect. Each mip is the one above it
// averaged two by two.
// Put after Scene/sky_system.hlsl.

ConstantBuffer<SkySystem> sky : register(b0, space1);
Texture2D<float4> source : register(t0, space2);
static const SamplerState source_sampler = samplers[samplerIndices1[1]];

// The whole map, with where each texel is across it: the map is as large as the reflection setting makes it.
struct MapVarying {
    float4 position : SV_Position;
    float2 uv : LOC0;
};

MapVarying vs_reflection_map(uint index : SV_VertexID)
{
    index += firstVertex;
    float2 corner = float2(float((index << 1u) & 2u), float(index & 2u));
    MapVarying result = (MapVarying)0;
    result.position = float4(corner * 2.0 - 1.0, 0.0, 1.0);
    result.uv = float2(corner.x, 1.0 - corner.y);
    return result;
}

// The direction a texel of the map holds: the inverse of Scene/light.hlsl's paraboloid_uv. Texels outside a hemisphere's
// disc take its rim, so filtering and mips near the rim stay clean.
float3 paraboloid_direction(float2 uv)
{
    bool upper = uv.x >= 0.5;
    float2 p = float2((upper ? (uv.x - 0.75) * 4.0 : (0.25 - uv.x) * 4.0), (0.5 - uv.y) * 2.0);
    float r2 = dot(p, p);
    if (r2 > 1.0) {
        p = p / sqrt(r2);
    }
    float q = dot(p, p);
    float z = (1.0 - q) / (1.0 + q);
    return normalize(float3(2.0 * p / (1.0 + q), (upper ? z : -z)));
}

float4 fs_reflection_map(MapVarying inputData) : SV_Target0
{
    float3 d = paraboloid_direction(inputData.uv);
    // Below the horizon the game reflects its world; the viewer fades to its ground there.
    float ground = smoothstep(0.0, -0.04, d.z);
    return float4(lerp(sky_system(sky, d), sky.ground.rgb, ground), 1.0);
}

// The backdrop's floor as the scene map reflects it, from the camera as the backdrop draws it (Scene/backdrop.hlsl).
struct ReflectionFloor {
    // The camera and the floor's height, in the world, so the grid lies where the backdrop's does.
    float4 eye;
    // The grid's minor spacing; how bright the scene's light makes an albedo of one, the timecycle's ground radiance
    // over a grey card's 0.18.
    float4 grid;
    // The backdrop's colours, linear: below the horizon, and the minor and major lines with their opacity.
    float4 void_colour;
    float4 minor;
    float4 major;
};

ConstantBuffer<ReflectionFloor> reflection_floor : register(b0, space2);

// Coverage of the nearest line of a unit grid, about one texel wide, as Scene/backdrop.hlsl's.
float floor_line(float2 coordinate, float2 derivative)
{
    float2 distance_to_line = abs(frac(coordinate - 0.5) - 0.5) / max(derivative, (float2)0.00001);
    return 1.0 - clamp(min(distance_to_line.x, distance_to_line.y), 0.0, 1.0);
}

// The floor below the horizon, blended over the sky the scene map starts as: the backdrop's colours taken as albedos
// under the scene's light, so what the view shows under a model is what its paint and glass mirror.
float4 fs_reflection_floor(MapVarying inputData) : SV_Target0
{
    float3 d = paraboloid_direction(inputData.uv);
    ReflectionFloor f = reflection_floor;
    // Where the direction meets the floor; derivatives need uniform control flow, so this runs for every texel.
    float toward = (abs(d.z) < 1e-6 ? -1e-6 : d.z);
    float distance = (f.eye.w - f.eye.z) / toward;
    float3 pointPos = f.eye.xyz + d * distance;
    float2 cell = pointPos.xy / f.grid.x;
    float minor = floor_line(cell, fwidth(cell));
    float major = floor_line(cell * 0.1, fwidth(cell * 0.1));
    float3 colour = f.void_colour.rgb;
    if (distance > 0.0) {
        // Faded with distance and at grazing angles, as the backdrop's grid is.
        float fade = exp(-distance / (f.grid.x * 400.0)) * smoothstep(0.0, 0.08, abs(d.z));
        colour = lerp(colour, f.minor.rgb, minor * f.minor.a * fade);
        colour = lerp(colour, f.major.rgb, major * f.major.a * fade);
    }
    return float4(colour * f.grid.y, smoothstep(0.0, -0.01, d.z));
}

float4 fs_reflection_downsample(float4 frag : SV_Position) : SV_Target0
{
    // Halfway between four texels of the mip above: one bilinear tap is their average.
    float2 size = (float2)(dimensions(source));
    return source.SampleLevel(source_sampler, frag.xy * 2.0 / size, 0.0);
}
