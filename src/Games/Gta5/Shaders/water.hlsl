// GTA V's water, as its water shaders' single-pass programs shade it (the same arithmetic in Enhanced's programs as in
// Legacy's, whose constants are named): the ocean, lakes and pools of water.xml (water.fx), and the water shaders'
// drawables, each placement drawn as the world draws its assets (World/world_instances.hlsl). They differ in their
// ripples, where their colour comes from and what their vertices hold (GtaWaterKind):
//   - The ocean: the wave bump tiled over the map with the static bumps; its corners' alpha, its clarity.
//   - Rivers (water_river, water_riverlod, water_shallow): ripples flowing along the flow map on their UVs, two phases
//     a second apart faded into each other; their fog texture on their UVs; their vertices' red, how bumpy, and green,
//     how clear.
//   - A river's mouth (water_riverocean): the river's ripples blending into the ocean's by its vertices' blue, and with
//     them its bumpiness, highlight and the sunlight back out; flat.
//   - Shallows into the ocean (water_rivershallow): shallow flowing ripples blending into the ocean's.
//   - Fountains and pools (water_fountain, water_poolenv): still ripples, flat, and a colour and clarity of their own
//     (FogColor), squared before the water takes it.
//   - A river's foam (water_riverfoam): its own foam texture scrolling along the river, lit, blended over the water.
//   - The shore's foam (water_terrainfoam): white where the waves' wet map has wet the shore, over the water.
//   - Light: the water's ambient colour (the natural ambient's down light and its base), and its directional colour by
//     the sun's height and the shadow, through the fog colour squared: the colour the water scatters.
//   - Bump: graphics.ytd's wave bump, tiled by the ripples' scale, each tile offset by the noise map to hide the
//     tiling, then two static bumps drifting with time; together they bend the normal by the ripples' bumpiness.
//   - The scene behind (the copy, Scene/light.hlsl's water_background and water_depth): seen through the water's depth,
//     exp(-20e a^2 d) and, along the view, exp(-60e a^2 d |v.z|), with a the water's alpha, tinted by the fog colour
//     (not squared); sunlight scattered back through the refracted view, by the fog colour too.
//   - Foam over the shallows, then what it reflects, the sky and the clouds (as the game's planar reflection would
//     have them, without the world), by the water's fresnel, and the sun's highlight by the specular falloff, all
//     faded in over the first metre of depth.
//   - Then the world's fog along the view to the surface: the game draws its water before its fog pass, which fogs the
//     water by its depth; here the fog pass goes first and the water, which covers what's behind it, fogs itself.
// The game's directional water colour is taken as the timecycle's sun colour. Its BlendSampler, a table of the fresnel
// and foam curves the game draws each frame, is worked out here as the table holds it. Its foam over the waves comes
// from its wet map (Gta5/water_wet.hlsl).
// Put after Scene/scene.hlsl, Scene/light.hlsl, World/water_common.hlsl, World/world_instances.hlsl, Gta5/fog.hlsl
// and Gta5/world_fog.hlsl.

struct Water {
    // FogMin and FogMax: the fog map's corners on the map, for the ocean.
    float4 fog_region;
    // The ripples' bumpiness, SpecularIntensity, SpecularFalloff and OceanFoamScale.
    float4 scales;
    // Whether the fog map is read by world position, the ripples' scale (RippleScale), the static bump's strength
    // (OceanBumpiness) and the sunlight scattered back out (FogPierceIntensity) (GtaWater).
    float4 options;
    // Which water it is (GtaWaterKind: 0 the ocean, 1 a river, 2 a river's mouth, 3 shallows into the ocean, 4 a
    // fountain or pool), how fast a river's ripples flow (RippleSpeed), and the ocean's static bumpiness.
    float4 extra;
    // What a river's mouth blends towards: the ocean's bumpiness, ripples' scale, specular falloff and fog pierce.
    float4 ocean;
    // A fountain's or pool's colour and clarity (FogColor); a shore's foam's WaterHeight, HeightOpacity, WaveOffset and
    // WaveMovement.
    float4 fountain;
};

#ifdef HH_INDIRECT
ConstantBuffer<Water> waterHeap[] : register(b0, space110);
#define water waterHeap[materialBase + 1]
#else
ConstantBuffer<Water> water : register(b0, space2);
#endif
static const SamplerState water_sampler = samplers[samplerIndices1[1]];
MATERIAL_TEXTURE(fog_map, 2);
MATERIAL_TEXTURE(static_bump, 3);
MATERIAL_TEXTURE(wave_bump, 4);
MATERIAL_TEXTURE(noise_map, 5);
MATERIAL_TEXTURE(foam_map, 6);
MATERIAL_TEXTURE(flow_map, 7);
// The shore's foam's sampler, as the game's: wrapping across the shore, clamped along it.
static const SamplerState shore_foam_sampler = samplers[samplerIndices1[8]];

struct WaterInput {
    float3 position : LOC0;
    float3 normal : LOC1;
    float4 tangent : LOC2;
    float2 uv0 : LOC3;
    float2 uv1 : LOC4;
    float4 colour0 : LOC5;
    float4 colour1 : LOC6;
    float2 uv2 : LOC7;
};

struct WaterOutput {
    float4 position : SV_Position;
    // Relative to the scene's origin.
    float3 place : LOC0;
    float3 normal : LOC1;
    float2 uv : LOC2;
    // The vertices' colour: the ocean's alpha (water.xml's corners'), how fast it fogs; a river's red, how bumpy, its
    // green, how clear, and a river's mouth's blue, how much of the ocean.
    float4 colour : LOC3;
};

WaterOutput vs_gta_water(WaterInput input, uint source_index : LOC8)
{
    WorldInstance instance = load_instance(source_index);
    float4x4 model = instance_model(instance);
    WaterOutput output = (WaterOutput)0;
    output.place = (mul(float4(input.position, 1.0), model)).xyz - scene.origin.xyz;
    output.normal = normalize((mul(float4(input.normal, 0.0), instance_normal_matrix(instance))).xyz);
    output.uv = input.uv0;
    output.colour = input.colour0;
    output.position = mul(float4(output.place, 1.0), scene.view_projection);
    return output;
}

static const int WATER_OCEAN = 0;
static const int WATER_RIVER = 1;
static const int WATER_RIVER_OCEAN = 2;
static const int WATER_RIVER_SHALLOW = 3;
static const int WATER_FOUNTAIN = 4;
static const int WATER_RIVER_FOAM = 5;
static const int WATER_TERRAIN_FOAM = 6;

// A river's foam, as water_riverfoam.fxc draws it over the river: its foam texture scrolling along it at its ripples'
// speed, a tenth of a second at a time; lit by the ambient for its normal and the sun on it, shadowed; as opaque as
// its vertices' green times the texture's alpha, squared.
float4 water_river_foam(WaterOutput input, bool front)
{
    float3 normal = input.normal * (front ? 1.0 : -1.0);
    float2 uv = input.uv + float2(light.clock.x * 0.1 * water.extra.y, 0.0);
    float4 foam = foam_map.Sample(water_sampler, uv);
    float3 sun = normalize(light.sun_direction.xyz);
    float shadowed = sun_shadow(input.place, normal);
    float shadow = min(shadowed * shadowed, 1.0);
    float3 colour = timecycle_ambient(normal) + saturate(dot(normal, sun)) * light.sun_colour.rgb * shadow;
    float alpha = pow(input.colour.g * foam.a, 2.0);
    return gta_world_fogged(float4(colour, alpha), input.place, input.position.xy);
}

// The game's SampleBump: the ripple bump's two channels, its ripples as simulated this frame (Gta5/water_ripples.hlsl).
float2 water_ripples(float2 uv)
{
    return water_ripple_map.Sample(water_sampler, uv).xy;
}

// gFlowParams, as the game's CalcFlowParams makes it of its elapsed seconds times two: two phases of the flow a second
// apart, each running from -1 to 1 over two seconds, and how much each counts, most half-way through it.
float4 water_flow_params()
{
    float s = light.clock.x * 2.0;
    float2 t = float2(s, s + 1.0) % (float2)2.0 - 1.0;
    float2 c = 1.0 - abs(t);
    return float4(t, c / length(c));
}

// The ocean's ripples and their strength: the wave bump's tiles, offset by the noise map and blended across their
// edges (or, in detail, the wave bump over a finer copy of itself), then the two drifting static bumps.
float3 water_ocean_bump(float2 world, float scale, float static_strength, float bumpiness, bool detail)
{
    // Another weather's than the one the material is made for.
    float2 weather = gta_water_light().zw;
    if (weather.x > 0.0) {
        bumpiness = weather.x;
        static_strength = weather.y;
    }
    float2 wave_uv = world * scale;
    float2 bump = (float2)0;
    if (detail) {
        bump = water_ripples(wave_uv) * 2.0 - 1.0 + water_ripples(wave_uv * 3.7) * 2.0 - 1.0;
    } else {
        // The noise read at each tile's corner, point sampled as the game samples it.
        int2 noise_size = (int2)(dimensions(noise_map));
        int2 noise_texel = (int2)(floor(floor(wave_uv) / 256.0 * (float2)noise_size)) % noise_size;
        float4 noise = noise_map.Load(int3((noise_texel + noise_size) % noise_size, 0));
        float2 shifted = water_ripples(noise.wy * 100.0 + wave_uv) * 2.0 - 1.0;
        float2 plain = water_ripples(wave_uv) * 2.0 - 1.0;
        float2 cell = abs(0.5 - frac(wave_uv)) * 2.0;
        bump = lerp(shifted, plain, pow(max(cell.x, cell.y), 32.0));
    }
    // A tenth of the game's scaled time, a hundredth of a second.
    float drift = light.clock.x * 0.01;
    float2 static0 = static_bump.Sample(water_sampler, world * 0.001953 - drift).wy * 2.0 - 1.0;
    float2 static1 = static_bump.Sample(water_sampler, world.yx * 0.002232 + drift).yw * 2.0 - 1.0;
    bump += (-static0 - static1) * static_strength;
    return float3(bump, bumpiness);
}

// A river's ripples: its two phases' ripples drifting back along the flow (or, in detail, finer, with the plain ripple
// bump over them as fast as the flow is), each counting as much as its phase does.
float3 water_river_bump(float2 world, float2 flow, bool detail)
{
    float4 f = water_flow_params();
    float4 uv = (world.xyxy - flow.xyxy * f.xxyy) * water.options.y;
    uv = float4(uv.xy, uv.zw + 0.5);
    float4 bump = (float4)0;
    if (detail) {
        bump = float4(water_ripples(uv.xy * 2.3), water_ripples(uv.zw * 2.3));
        bump = lerp(bump + 0.5, bump + bump, saturate(length(flow))) * 2.0 - 2.0;
    } else {
        bump = float4(water_ripples(uv.xy), water_ripples(uv.zw)) * 2.0 - 1.0;
    }
    bump *= f.zzww;
    return float3(bump.xy + bump.zw, water.scales.x);
}

// Shallow water's ripples: a coarse and a fine copy flowing as fast as the flow, each phase as much as it counts.
float3 water_shallow_bump(float2 world, float2 flow)
{
    float4 f = water_flow_params();
    float4 uv = world.xyxy + water.extra.y * length(flow) * float4(1.0, 0.0, 1.0, 0.0) * f.xxyy;
    uv = float4(uv.xy, uv.zw + 0.5);
    float4 bump = float4(water_ripples(uv.xy * 4.0), water_ripples(uv.zw * 4.0)) + float4(water_ripples(uv.xy), water_ripples(uv.zw));
    bump = (bump * 2.0 - 2.0) * f.zzww;
    return float3(bump.xy + bump.zw, water.scales.x);
}

// BlendSampler: the game's 128 texels, each at its centre u, filtered between them and clamped at the ends.
float water_blend_u(float value)
{
    return clamp(value, 0.5 / 128.0, 127.5 / 128.0);
}

// BlendSampler's red: light reflected off water (n 1.33) polarised across the plane of incidence, at the cosine u.
// The game reads it at mix(N.-V, 1, 0.3), so it never reaches grazing: at most about 0.26.
float water_fresnel(float ndotv)
{
    float c = water_blend_u(lerp(ndotv, 1.0, 0.3)) + 0.0001;
    float s = sqrt(max(1.0 - c * c, 0.0)) / 1.33;
    float t = 1.33 * sqrt(max(1.0 - s * s, 0.0));
    float r = (c - t) / (c + t);
    return r * r;
}

// BlendSampler's green: the foam kept of a value.
float water_foam(float value)
{
    return smoothstep(0.5, 0.7, water_blend_u(value));
}

// A cell of the open water's fine grid near the camera (GtaLighting.WaterWaves.cs): a patch of a water.xml quad
// over the waves' square, clipped to it, in cells of two metres.
struct WaterPatch {
    // The patch on the map (min x, min y, max x, max y), and the quad's, which its corners' alphas are spread over.
    float4 rectangle;
    float4 quad;
    // The quad's corners' alphas: south-west, south-east, north-east, north-west.
    float4 alphas;
    // The quad's height, and the patch's cells across and down.
    float4 cells;
    // A triangle's diagonal (y = slope x + offset) and the side of it it keeps: 1 the west, 2 the east; nought for a
    // rectangle.
    float4 tri;
};

ByteAddressBuffer water_patches : register(t1, space4);

// The waves' height at a cell of their field, nought outside it.
float water_wave_height(int2 cell)
{
    if (any(cell < (int2)0) || any(cell >= (int2)256)) {
        return 0.0;
    }
    return water_wave_heights.Load(int3(cell, 0)).r;
}

// The open water near the camera as the game's tessellated water draws it (water.fxc's VSWaterCommon with its height
// map): each corner raised by the waves' height there, faded out over the last ten metres of their square, pushed
// sideways by the slope (the waves' chop) and lit by it, its normal turned up with the distance across the square.
WaterOutput vs_gta_water_grid(uint index : SV_VertexID, uint patch_index : SV_InstanceID)
{
    index += firstVertex;
    patch_index += firstInstance;
    WaterPatch piece = water_patches.Load<WaterPatch>(patch_index * sizeof(WaterPatch));
    float2 corners[6] = { float2(0.0, 0.0), float2(1.0, 0.0), float2(1.0, 1.0), float2(0.0, 0.0), float2(1.0, 1.0), float2(0.0, 1.0) };
    uint cells_across = uint(piece.cells.y);
    float2 cell = float2(float((index / 6u) % cells_across), float((index / 6u) / cells_across));
    float2 corner_xy = min(piece.rectangle.xy + (cell + corners[index % 6u]) * 2.0, piece.rectangle.zw);
    // A triangle's rows end at its diagonal, as the game's do: the cells past it fold onto it.
    if (piece.tri.z > 0.5) {
        float diagonal = (corner_xy.y - piece.tri.y) / piece.tri.x;
        corner_xy.x = clamp((piece.tri.z < 1.5 ? min(corner_xy.x, diagonal) : max(corner_xy.x, diagonal)),
            piece.rectangle.x, piece.rectangle.z);
    }
    float3 world = float3(corner_xy, piece.cells.x);
    float2 base = gta_water_window().xy;
    float extent = 512.0;
    float2 clamp_xy = saturate((extent * 0.5 - abs(base + extent * 0.5 - world.xy)) / 10.0);
    float scale = min(clamp_xy.x, clamp_xy.y);
    int2 field = (int2)(floor((world.xy - base) / 2.0));
    float height = water_wave_height(field) * scale;
    world.z += height;
    float4 heights = float4(water_wave_height(field + int2(-1, 0)), water_wave_height(field + int2(1, 0)),
        water_wave_height(field + int2(0, -1)), water_wave_height(field + int2(0, 1))) * scale + height;
    float3 normal = normalize(float3(heights.xz - heights.yw, 1.0));
    float2 chop = -normalize(normal.xy + 0.00001) * (sqrt(4.0 * length(normal.xy + 0.00001) + 1.0) - 1.0);
    world = float3(world.xy + chop * gta_water_window().z, world.z);
    float f = saturate(distance(world, scene.eye.xyz) / (extent * 0.5));
    normal = normalize(lerp(normal, float3(0.0, 0.0, 1.0), f * f));
    // The corners' alphas spread over the quad.
    float2 across = saturate((world.xy - piece.quad.xy) / max(piece.quad.zw - piece.quad.xy, (float2)1.0));
    float2 south_north = lerp(float2(piece.alphas.x, piece.alphas.w), float2(piece.alphas.y, piece.alphas.z), across.x);
    WaterOutput output = (WaterOutput)0;
    output.place = world - scene.origin.xyz;
    output.normal = normal;
    output.uv = world.xy;
    output.colour = float4(1.0, 1.0, 1.0, lerp(south_north.x, south_north.y, across.y));
    output.position = mul(float4(output.place, 1.0), scene.view_projection);
    return output;
}

float4 water_shaded(WaterOutput input, bool front);

float4 fs_gta_water(WaterOutput input, bool front : SV_IsFrontFace) : SV_Target0
{
    // An open water quad leaves the waves' square to its fine grid, as the game draws it there.
    float3 place = input.place + scene.origin.xyz;
    if (water.extra.w > 0.5 && gta_water_window().w > 0.5
        && all(place.xy >= gta_water_window().xy) && all(place.xy < gta_water_window().xy + 512.0)) {
        discard;
    }
    return water_shaded(input, front);
}

float4 fs_gta_water_grid(WaterOutput input, bool front : SV_IsFrontFace) : SV_Target0
{
    return water_shaded(input, front);
}

// The shore's foam, as water_terrainfoam.fxc draws it over the terrain: white, lit as the shore is, where the waves
// foam (the foam the water reads, which the game gives the shore as its wet texture); its foam texture moved by that
// and offset, its opacity that times the ripples, its height above the water under it, its vertices' alpha and the foam.
float4 water_terrain_foam(WaterOutput input, bool front)
{
    float3 world = input.place + scene.origin.xyz;
    float2 wet_uv = (world.xy - gta_water_window().xy) / 512.0;
    float wetness = water_wave_foam.SampleLevel(water_sampler, wet_uv, 0.0).r;
    if (gta_water_window().w < 0.5 || any(wet_uv < (float2)0.0) || any(wet_uv > (float2)1.0)) {
        wetness = 0.0;
    }
    float4 local = water.fountain;
    float moved = wetness * 2.0 * local.w;
    float2 foam_uv = input.uv - float2(0.0, moved) + local.z;
    float intensity = max(world.z - local.x, 0.0) * local.y;
    // One band, clamped along the shore, which the foam slides up and down the beach, not the texture over again.
    float foam = foam_map.Sample(shore_foam_sampler, foam_uv).g;
    float ripples = water_ripple_map.Sample(water_sampler, input.uv + foam_uv).r;
    float alpha = saturate(foam * ripples * intensity * input.colour.a * wetness);
    float3 normal = input.normal * (front ? 1.0 : -1.0);
    float3 sun = normalize(light.sun_direction.xyz);
    float shadowed = sun_shadow(input.place, normal);
    float shadow = min(shadowed * shadowed, 1.0);
    float3 colour = timecycle_ambient(normal) + saturate(dot(normal, sun)) * light.sun_colour.rgb * shadow;
    // Drawn with the ground, before the world's fog, which fogs it with the ground under it.
    return float4(colour, alpha);
}

float4 water_shaded(WaterOutput input, bool front)
{
    if (int(water.extra.x + 0.5) == WATER_RIVER_FOAM) {
        return water_river_foam(input, front);
    }
    if (int(water.extra.x + 0.5) == WATER_TERRAIN_FOAM) {
        return water_terrain_foam(input, front);
    }
    float3 world = input.place + scene.origin.xyz;
    float3 from_eye = input.place - (scene.eye.xyz - scene.origin.xyz);
    float3 view = normalize(from_eye);
    float depth = dot(from_eye, scene.forward.xyz);
    float3 sun = normalize(light.sun_direction.xyz);
    float3 ambient = light.natural_down.rgb + light.natural_up.rgb;
    float3 directional = light.sun_colour.rgb;
    int kind = int(water.extra.x + 0.5);
    // A river's mouth and a fountain lie flat whatever their vertices say.
    bool flat_kind = kind == WATER_RIVER_OCEAN || kind == WATER_FOUNTAIN;
    float3 geometric = (flat_kind ? float3(0.0, 0.0, 1.0) : input.normal * (front ? 1.0 : -1.0));
    // How much of the ocean a river's mouth or shallows are, eased.
    float blend = (kind == WATER_RIVER_OCEAN || kind == WATER_RIVER_SHALLOW ? smoothstep(0.0, 1.0, input.colour.b) : 0.0);

    // The sun's shadow, squared as the game takes it.
    float shadowed = sun_shadow(input.place, geometric);
    float shadow = min(shadowed * shadowed, 1.0);
    float3 lighting = ambient + directional * max(sun.z, 0.0) * shadow;

    float2 fog_uv = input.uv;
    if (water.options.x > 0.5) {
        fog_uv = float2((world.x - water.fog_region.x) / (water.fog_region.z - water.fog_region.x),
            (water.fog_region.w - world.y) / (water.fog_region.w - water.fog_region.y));
    }
    // Squared for the colour the water scatters; as it is for the tint of what's seen through it. A fountain's own
    // colour is squared before that, and so is its clarity.
    float3 tint = fog_map.Sample(water_sampler, fog_uv).rgb;
    float clarity = (kind == WATER_OCEAN ? input.colour.a : input.colour.g);
    if (kind == WATER_FOUNTAIN) {
        tint = water.fountain.rgb * water.fountain.rgb;
        clarity = water.fountain.a;
    }
    float3 fog = tint * tint;
    float3 colour = lighting * fog;

    // The ripples, and how strongly they bend the surface: a river's by its vertices' red (all of it at a river's mouth
    // as far as it's the ocean's).
    float2 flow = (flow_map.Sample(water_sampler, input.uv).xy * 2.0 - 1.0) * water.extra.y;
    float3 flat_normal = (float3)0;
    float bump_intensity = 1.0;
    switch (kind) {
        case WATER_RIVER: {
            flat_normal = water_river_bump(world.xy, flow, false);
            bump_intensity = input.colour.r;
            break;
        }
        case WATER_RIVER_OCEAN: {
            flat_normal = lerp(water_river_bump(world.xy, (float2)0.0, true),
                water_ocean_bump(world.xy, water.ocean.y, water.extra.z, water.ocean.x, true), blend);
            bump_intensity = lerp(input.colour.r, 1.0, input.colour.b);
            break;
        }
        case WATER_RIVER_SHALLOW: {
            flat_normal = lerp(water_shallow_bump(world.xy, flow),
                water_ocean_bump(world.xy, water.ocean.y, water.extra.z, water.ocean.x, false), blend);
            bump_intensity = input.colour.r;
            break;
        }
        case WATER_FOUNTAIN: {
            flat_normal = float3(water_ripples(world.xy * water.options.y) * 2.0 - 1.0, water.scales.x);
            break;
        }
        default: {
            flat_normal = water_ocean_bump(world.xy, water.options.y, water.options.z, water.scales.x, false);
        }
    }
    float2 bump = flat_normal.xy;
    float3 n = normalize(float3(bump * flat_normal.z * bump_intensity + geometric.xy, geometric.z));
    // The ocean's highlight is the timecycle's; a river's mouth's blends towards it, as its falloff and the sunlight
    // back out blend towards the ocean's.
    float specular_intensity = (kind == WATER_OCEAN ? gta_water_light().x : lerp(water.scales.y, gta_water_light().x, blend));
    float specular_falloff = lerp(water.scales.z, water.ocean.z, blend);
    float fog_pierce = lerp(water.options.w, water.ocean.w, blend);
    float foam_factor = length(bump) * 0.27 + 0.44;

    // The view refracted into the water (eta 2/3), half-way between the bumped and the plain normal.
    float3 refract_normal = normalize((n + geometric) * 0.5);
    float cosine = dot(view, refract_normal);
    float k = 1.0 - (1.0 - cosine * cosine) * 0.444444;
    float3 refracted = (float3)0.0;
    if (k >= 0.0) {
        refracted = view * 0.666667 - refract_normal * (cosine * 0.666667 + sqrt(k));
    }
    float sun_through = saturate(dot(refracted, sun));
    sun_through *= sun_through;

    // The scene behind, and how much water it's seen through.
    int2 pixel = (int2)input.position.xy;
    float scene_depth = water_depth_at(pixel);
    // Nothing behind: deep water over the sky the view meets (the copy holds no sky, which the tone map adds later).
    float thickness = (scene_depth == 0.0 ? 100.0 : max(water_view_distance(scene_depth) - depth, 0.0));
    sun_through *= min(thickness * 0.1, 1.0);
    sun_through = sun_through * sun_through * fog_pierce;
    colour = colour * gta_water_light().y + tint * directional * sun_through;
    float3 behind = water_background_at(pixel);
    if (scene_depth == 0.0) {
        behind = reflection_map.SampleLevel(reflection_sampler, paraboloid_uv(refracted), 0.0).rgb;
    }
    float3 fogged = tint * behind * 2.0;
    float a2 = clarity * clarity;
    float through = exp(-54.365637 * a2 * thickness);
    float along = exp(-163.096910 * a2 * thickness * abs(view.z));
    colour = lerp(colour, along * (behind - fogged) + fogged, through);
    float shore = min(thickness, 1.0);

    // Foam over the shallows, lit as the surface is.
    float3 foam_light = saturate(dot(n, sun) * 0.7 + 0.3) * directional * shadow + ambient;
    // The foam the waves raise over their square (its wet map's, a 0.65 share), fading out over 512 metres of depth,
    // over the static foam (a 0.35 share); a fountain or pool has none. None outside the square: the sampler repeats,
    // which would bring the foam near the camera back further out.
    float2 wet_uv = (world.xy - gta_water_window().xy) / 512.0 + 0.5 / 256.0;
    bool in_square = all(wet_uv >= (float2)0.0) && all(wet_uv <= (float2)1.0);
    float wet_foam = water_wave_foam.Sample(water_sampler, wet_uv).r * 0.65 * saturate((512.0 - depth) / 512.0)
        * (gta_water_window().w > 0.5 && in_square ? 1.0 : 0.0);
    float foam = (kind == WATER_FOUNTAIN ? 0.0 : water_foam(foam_map.Sample(water_sampler, world.xy * water.scales.w).y * 0.35 * foam_factor + wet_foam));
    colour += foam_light * shore * foam;

    // What it reflects (the sky and the clouds: World/water_common.hlsl's water_reflected), by the normal turned most of
    // the way up, kept from dipping below the view's own mirror, as the game's planar reflection is read; and the
    // fresnel.
    float3 reflect_normal = normalize(lerp(n, float3(0.0, 0.0, 1.0), 0.833333));
    float3 reflected = reflect(view, reflect_normal);
    reflected.z = -view.z + abs(-view.z - reflected.z);
    float3 environment = water_reflected(reflected);
    float fresnel = water_fresnel(dot(-view, n));
    float3 surface = lerp(colour, environment, fresnel);

    // The sun's highlight.
    float3 half_vector = normalize(-view + sun);
    float highlight = pow(saturate(dot(half_vector, n)), specular_falloff) * specular_intensity * shadow;
    surface += directional * highlight;
    // The world's fog at the water's surface, as the game's fog pass takes the water (Gta5/world_fog.hlsl).
    return gta_world_fogged(float4(lerp(colour, surface, shore), 1.0), input.place, input.position.xy);
}
