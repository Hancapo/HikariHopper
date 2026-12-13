// GTA V's water, as its water shaders' single-pass programs shade it (the same arithmetic in Enhanced's programs as in
// Legacy's, whose constants are named): the ocean, lakes and pools of water.xml (water.fx), and the water shaders'
// drawables, each placement drawn as the world draws its assets (World/world_instances.wgsl). They differ in their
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
//   - The scene behind (the copy, Scene/light.wgsl's water_background and water_depth): seen through the water's depth,
//     exp(-20e a^2 d) and, along the view, exp(-60e a^2 d |v.z|), with a the water's alpha, tinted by the fog colour
//     (not squared); sunlight scattered back through the refracted view, by the fog colour too.
//   - Foam over the shallows, then what it reflects, the sky and the clouds (as the game's planar reflection would
//     have them, without the world), by the water's fresnel, and the sun's highlight by the specular falloff, all
//     faded in over the first metre of depth.
//   - Then the world's fog along the view to the surface: the game draws its water before its fog pass, which fogs the
//     water by its depth; here the fog pass goes first and the water, which covers what's behind it, fogs itself.
// The game's directional water colour is taken as the timecycle's sun colour. Its BlendSampler, a table of the fresnel
// and foam curves the game draws each frame, is worked out here as the table holds it. Its foam over the waves comes
// from its wet map (Gta5/water_wet.wgsl).
// Put after Scene/scene.wgsl, Scene/light.wgsl, World/water_common.wgsl, World/world_instances.wgsl, Gta5/fog.wgsl
// and Gta5/world_fog.wgsl.

struct Water {
    // FogMin and FogMax: the fog map's corners on the map, for the ocean.
    fog_region: vec4f,
    // The ripples' bumpiness, SpecularIntensity, SpecularFalloff and OceanFoamScale.
    scales: vec4f,
    // Whether the fog map is read by world position, the ripples' scale (RippleScale), the static bump's strength
    // (OceanBumpiness) and the sunlight scattered back out (FogPierceIntensity) (GtaWater).
    options: vec4f,
    // Which water it is (GtaWaterKind: 0 the ocean, 1 a river, 2 a river's mouth, 3 shallows into the ocean, 4 a
    // fountain or pool), how fast a river's ripples flow (RippleSpeed), and the ocean's static bumpiness.
    extra: vec4f,
    // What a river's mouth blends towards: the ocean's bumpiness, ripples' scale, specular falloff and fog pierce.
    ocean: vec4f,
    // A fountain's or pool's colour and clarity (FogColor); a shore's foam's WaterHeight, HeightOpacity, WaveOffset and
    // WaveMovement.
    fountain: vec4f,
};

@group(1) @binding(0) var<uniform> water: Water;
@group(1) @binding(1) var water_sampler: sampler;
@group(1) @binding(2) var fog_map: texture_2d<f32>;
@group(1) @binding(3) var static_bump: texture_2d<f32>;
@group(1) @binding(4) var wave_bump: texture_2d<f32>;
@group(1) @binding(5) var noise_map: texture_2d<f32>;
@group(1) @binding(6) var foam_map: texture_2d<f32>;
@group(1) @binding(7) var flow_map: texture_2d<f32>;
// The shore's foam's sampler, as the game's: wrapping across the shore, clamped along it.
@group(1) @binding(8) var shore_foam_sampler: sampler;

struct WaterInput {
    @location(0) position: vec3f,
    @location(1) normal: vec3f,
    @location(2) tangent: vec4f,
    @location(3) uv0: vec2f,
    @location(4) uv1: vec2f,
    @location(5) colour0: vec4f,
    @location(6) colour1: vec4f,
    @location(7) uv2: vec2f,
};

struct WaterOutput {
    @builtin(position) position: vec4f,
    // Relative to the scene's origin.
    @location(0) place: vec3f,
    @location(1) normal: vec3f,
    @location(2) uv: vec2f,
    // The vertices' colour: the ocean's alpha (water.xml's corners'), how fast it fogs; a river's red, how bumpy, its
    // green, how clear, and a river's mouth's blue, how much of the ocean.
    @location(3) colour: vec4f,
};

@vertex
fn vs_gta_water(input: WaterInput, @location(8) source_index: u32) -> WaterOutput {
    let instance = world_instances[source_index];
    let model = instance_model(instance);
    var output: WaterOutput;
    output.place = (model * vec4f(input.position, 1.0)).xyz - scene.origin.xyz;
    output.normal = normalize((instance_normal_matrix(instance) * vec4f(input.normal, 0.0)).xyz);
    output.uv = input.uv0;
    output.colour = input.colour0;
    output.position = scene.view_projection * vec4f(output.place, 1.0);
    return output;
}

const WATER_OCEAN: i32 = 0;
const WATER_RIVER: i32 = 1;
const WATER_RIVER_OCEAN: i32 = 2;
const WATER_RIVER_SHALLOW: i32 = 3;
const WATER_FOUNTAIN: i32 = 4;
const WATER_RIVER_FOAM: i32 = 5;
const WATER_TERRAIN_FOAM: i32 = 6;

// A river's foam, as water_riverfoam.fxc draws it over the river: its foam texture scrolling along it at its ripples'
// speed, a tenth of a second at a time; lit by the ambient for its normal and the sun on it, shadowed; as opaque as
// its vertices' green times the texture's alpha, squared.
fn water_river_foam(input: WaterOutput, front: bool) -> vec4f {
    let normal = input.normal * select(-1.0, 1.0, front);
    let uv = input.uv + vec2f(light.clock.x * 0.1 * water.extra.y, 0.0);
    let foam = textureSample(foam_map, water_sampler, uv);
    let sun = normalize(light.sun_direction.xyz);
    let shadowed = sun_shadow(input.place, normal);
    let shadow = min(shadowed * shadowed, 1.0);
    let colour = timecycle_ambient(normal) + saturate(dot(normal, sun)) * light.sun_colour.rgb * shadow;
    let alpha = pow(input.colour.g * foam.a, 2.0);
    return gta_world_fogged(vec4f(colour, alpha), input.place, input.position.xy);
}

// The game's SampleBump: the ripple bump's two channels, its ripples as simulated this frame (Gta5/water_ripples.wgsl).
fn water_ripples(uv: vec2f) -> vec2f {
    return textureSample(water_ripple_map, water_sampler, uv).xy;
}

// gFlowParams, as the game's CalcFlowParams makes it of its elapsed seconds times two: two phases of the flow a second
// apart, each running from -1 to 1 over two seconds, and how much each counts, most half-way through it.
fn water_flow_params() -> vec4f {
    let s = light.clock.x * 2.0;
    let t = vec2f(s, s + 1.0) % vec2f(2.0) - 1.0;
    let c = 1.0 - abs(t);
    return vec4f(t, c / length(c));
}

// The ocean's ripples and their strength: the wave bump's tiles, offset by the noise map and blended across their
// edges (or, in detail, the wave bump over a finer copy of itself), then the two drifting static bumps.
fn water_ocean_bump(world: vec2f, scale: f32, static_strength: f32, bumpiness: f32, detail: bool) -> vec3f {
    let wave_uv = world * scale;
    var bump: vec2f;
    if (detail) {
        bump = water_ripples(wave_uv) * 2.0 - 1.0 + water_ripples(wave_uv * 3.7) * 2.0 - 1.0;
    } else {
        // The noise read at each tile's corner, point sampled as the game samples it.
        let noise_size = vec2i(textureDimensions(noise_map));
        let noise_texel = vec2i(floor(floor(wave_uv) / 256.0 * vec2f(noise_size))) % noise_size;
        let noise = textureLoad(noise_map, (noise_texel + noise_size) % noise_size, 0);
        let shifted = water_ripples(noise.wy * 100.0 + wave_uv) * 2.0 - 1.0;
        let plain = water_ripples(wave_uv) * 2.0 - 1.0;
        let cell = abs(0.5 - fract(wave_uv)) * 2.0;
        bump = mix(shifted, plain, pow(max(cell.x, cell.y), 32.0));
    }
    // A tenth of the game's scaled time, a hundredth of a second.
    let drift = light.clock.x * 0.01;
    let static0 = textureSample(static_bump, water_sampler, world * 0.001953 - drift).wy * 2.0 - 1.0;
    let static1 = textureSample(static_bump, water_sampler, world.yx * 0.002232 + drift).yw * 2.0 - 1.0;
    bump += (-static0 - static1) * static_strength;
    return vec3f(bump, bumpiness);
}

// A river's ripples: its two phases' ripples drifting back along the flow (or, in detail, finer, with the plain ripple
// bump over them as fast as the flow is), each counting as much as its phase does.
fn water_river_bump(world: vec2f, flow: vec2f, detail: bool) -> vec3f {
    let f = water_flow_params();
    var uv = (world.xyxy - flow.xyxy * f.xxyy) * water.options.y;
    uv = vec4f(uv.xy, uv.zw + 0.5);
    var bump: vec4f;
    if (detail) {
        bump = vec4f(water_ripples(uv.xy * 2.3), water_ripples(uv.zw * 2.3));
        bump = mix(bump + 0.5, bump + bump, saturate(length(flow))) * 2.0 - 2.0;
    } else {
        bump = vec4f(water_ripples(uv.xy), water_ripples(uv.zw)) * 2.0 - 1.0;
    }
    bump *= f.zzww;
    return vec3f(bump.xy + bump.zw, water.scales.x);
}

// Shallow water's ripples: a coarse and a fine copy flowing as fast as the flow, each phase as much as it counts.
fn water_shallow_bump(world: vec2f, flow: vec2f) -> vec3f {
    let f = water_flow_params();
    var uv = world.xyxy + water.extra.y * length(flow) * vec4f(1.0, 0.0, 1.0, 0.0) * f.xxyy;
    uv = vec4f(uv.xy, uv.zw + 0.5);
    var bump = vec4f(water_ripples(uv.xy * 4.0), water_ripples(uv.zw * 4.0)) + vec4f(water_ripples(uv.xy), water_ripples(uv.zw));
    bump = (bump * 2.0 - 2.0) * f.zzww;
    return vec3f(bump.xy + bump.zw, water.scales.x);
}

// BlendSampler: the game's 128 texels, each at its centre u, filtered between them and clamped at the ends.
fn water_blend_u(value: f32) -> f32 {
    return clamp(value, 0.5 / 128.0, 127.5 / 128.0);
}

// BlendSampler's red: light reflected off water (n 1.33) polarised across the plane of incidence, at the cosine u.
// The game reads it at mix(N.-V, 1, 0.3), so it never reaches grazing: at most about 0.26.
fn water_fresnel(ndotv: f32) -> f32 {
    let c = water_blend_u(mix(ndotv, 1.0, 0.3)) + 0.0001;
    let s = sqrt(max(1.0 - c * c, 0.0)) / 1.33;
    let t = 1.33 * sqrt(max(1.0 - s * s, 0.0));
    let r = (c - t) / (c + t);
    return r * r;
}

// BlendSampler's green: the foam kept of a value.
fn water_foam(value: f32) -> f32 {
    return smoothstep(0.5, 0.7, water_blend_u(value));
}

// A cell of the open water's fine grid near the camera (GtaLighting.WaterWaves.cs): a patch of a water.xml quad
// over the waves' square, clipped to it, in cells of two metres.
struct WaterPatch {
    // The patch on the map (min x, min y, max x, max y), and the quad's, which its corners' alphas are spread over.
    rectangle: vec4f,
    quad: vec4f,
    // The quad's corners' alphas: south-west, south-east, north-east, north-west.
    alphas: vec4f,
    // The quad's height, and the patch's cells across and down.
    cells: vec4f,
    // A triangle's diagonal (y = slope x + offset) and the side of it it keeps: 1 the west, 2 the east; nought for a
    // rectangle.
    triangle: vec4f,
};

@group(3) @binding(1) var<storage, read> water_patches: array<WaterPatch>;

// The waves' height at a cell of their field, nought outside it.
fn water_wave_height(cell: vec2i) -> f32 {
    if (any(cell < vec2i(0)) || any(cell >= vec2i(256))) {
        return 0.0;
    }
    return textureLoad(water_wave_heights, cell, 0).r;
}

// The open water near the camera as the game's tessellated water draws it (water.fxc's VSWaterCommon with its height
// map): each corner raised by the waves' height there, faded out over the last ten metres of their square, pushed
// sideways by the slope (the waves' chop) and lit by it, its normal turned up with the distance across the square.
@vertex
fn vs_gta_water_grid(@builtin(vertex_index) index: u32, @builtin(instance_index) patch_index: u32) -> WaterOutput {
    let piece = water_patches[patch_index];
    let corners = array<vec2f, 6>(vec2f(0.0, 0.0), vec2f(1.0, 0.0), vec2f(1.0, 1.0), vec2f(0.0, 0.0), vec2f(1.0, 1.0), vec2f(0.0, 1.0));
    let cells_across = u32(piece.cells.y);
    let cell = vec2f(f32((index / 6u) % cells_across), f32((index / 6u) / cells_across));
    var corner_xy = min(piece.rectangle.xy + (cell + corners[index % 6u]) * 2.0, piece.rectangle.zw);
    // A triangle's rows end at its diagonal, as the game's do: the cells past it fold onto it.
    if (piece.triangle.z > 0.5) {
        let diagonal = (corner_xy.y - piece.triangle.y) / piece.triangle.x;
        corner_xy.x = clamp(select(max(corner_xy.x, diagonal), min(corner_xy.x, diagonal), piece.triangle.z < 1.5),
            piece.rectangle.x, piece.rectangle.z);
    }
    var world = vec3f(corner_xy, piece.cells.x);
    let base = gta_water_window().xy;
    let extent = 512.0;
    let clamp_xy = saturate((extent * 0.5 - abs(base + extent * 0.5 - world.xy)) / 10.0);
    let scale = min(clamp_xy.x, clamp_xy.y);
    let field = vec2i(floor((world.xy - base) / 2.0));
    let height = water_wave_height(field) * scale;
    world.z += height;
    let heights = vec4f(water_wave_height(field + vec2i(-1, 0)), water_wave_height(field + vec2i(1, 0)),
        water_wave_height(field + vec2i(0, -1)), water_wave_height(field + vec2i(0, 1))) * scale + height;
    var normal = normalize(vec3f(heights.xz - heights.yw, 1.0));
    let chop = -normalize(normal.xy + 0.00001) * (sqrt(4.0 * length(normal.xy + 0.00001) + 1.0) - 1.0);
    world = vec3f(world.xy + chop * gta_water_window().z, world.z);
    let f = saturate(distance(world, scene.eye.xyz) / (extent * 0.5));
    normal = normalize(mix(normal, vec3f(0.0, 0.0, 1.0), f * f));
    // The corners' alphas spread over the quad.
    let across = saturate((world.xy - piece.quad.xy) / max(piece.quad.zw - piece.quad.xy, vec2f(1.0)));
    let south_north = mix(vec2f(piece.alphas.x, piece.alphas.w), vec2f(piece.alphas.y, piece.alphas.z), across.x);
    var output: WaterOutput;
    output.place = world - scene.origin.xyz;
    output.normal = normal;
    output.uv = world.xy;
    output.colour = vec4f(1.0, 1.0, 1.0, mix(south_north.x, south_north.y, across.y));
    output.position = scene.view_projection * vec4f(output.place, 1.0);
    return output;
}

@fragment
fn fs_gta_water(input: WaterOutput, @builtin(front_facing) front: bool) -> @location(0) vec4f {
    // An open water quad leaves the waves' square to its fine grid, as the game draws it there.
    let place = input.place + scene.origin.xyz;
    if (water.extra.w > 0.5 && gta_water_window().w > 0.5
        && all(place.xy >= gta_water_window().xy) && all(place.xy < gta_water_window().xy + 512.0)) {
        discard;
    }
    return water_shaded(input, front);
}

@fragment
fn fs_gta_water_grid(input: WaterOutput, @builtin(front_facing) front: bool) -> @location(0) vec4f {
    return water_shaded(input, front);
}

// The shore's foam, as water_terrainfoam.fxc draws it over the terrain: white, lit as the shore is, where the waves
// foam (the foam the water reads, which the game gives the shore as its wet texture); its foam texture moved by that
// and offset, its opacity that times the ripples, its height above the water under it, its vertices' alpha and the foam.
fn water_terrain_foam(input: WaterOutput, front: bool) -> vec4f {
    let world = input.place + scene.origin.xyz;
    let wet_uv = (world.xy - gta_water_window().xy) / 512.0;
    var wetness = textureSampleLevel(water_wave_foam, water_sampler, wet_uv, 0.0).r;
    if (gta_water_window().w < 0.5 || any(wet_uv < vec2f(0.0)) || any(wet_uv > vec2f(1.0))) {
        wetness = 0.0;
    }
    let local = water.fountain;
    let moved = wetness * 2.0 * local.w;
    let foam_uv = input.uv - vec2f(0.0, moved) + local.z;
    let intensity = max(world.z - local.x, 0.0) * local.y;
    // One band, clamped along the shore, which the foam slides up and down the beach, not the texture over again.
    let foam = textureSample(foam_map, shore_foam_sampler, foam_uv).g;
    let ripples = textureSample(water_ripple_map, water_sampler, input.uv + foam_uv).r;
    let alpha = saturate(foam * ripples * intensity * input.colour.a * wetness);
    let normal = input.normal * select(-1.0, 1.0, front);
    let sun = normalize(light.sun_direction.xyz);
    let shadowed = sun_shadow(input.place, normal);
    let shadow = min(shadowed * shadowed, 1.0);
    let colour = timecycle_ambient(normal) + saturate(dot(normal, sun)) * light.sun_colour.rgb * shadow;
    // Drawn with the ground, before the world's fog, which fogs it with the ground under it.
    return vec4f(colour, alpha);
}

fn water_shaded(input: WaterOutput, front: bool) -> vec4f {
    if (i32(water.extra.x + 0.5) == WATER_RIVER_FOAM) {
        return water_river_foam(input, front);
    }
    if (i32(water.extra.x + 0.5) == WATER_TERRAIN_FOAM) {
        return water_terrain_foam(input, front);
    }
    let world = input.place + scene.origin.xyz;
    let from_eye = input.place - (scene.eye.xyz - scene.origin.xyz);
    let view = normalize(from_eye);
    let depth = dot(from_eye, scene.forward.xyz);
    let sun = normalize(light.sun_direction.xyz);
    let ambient = light.natural_down.rgb + light.natural_up.rgb;
    let directional = light.sun_colour.rgb;
    let kind = i32(water.extra.x + 0.5);
    // A river's mouth and a fountain lie flat whatever their vertices say.
    let flat_kind = kind == WATER_RIVER_OCEAN || kind == WATER_FOUNTAIN;
    let geometric = select(input.normal * select(-1.0, 1.0, front), vec3f(0.0, 0.0, 1.0), flat_kind);
    // How much of the ocean a river's mouth or shallows are, eased.
    let blend = select(0.0, smoothstep(0.0, 1.0, input.colour.b), kind == WATER_RIVER_OCEAN || kind == WATER_RIVER_SHALLOW);

    // The sun's shadow, squared as the game takes it.
    let shadowed = sun_shadow(input.place, geometric);
    let shadow = min(shadowed * shadowed, 1.0);
    let lighting = ambient + directional * max(sun.z, 0.0) * shadow;

    var fog_uv = input.uv;
    if (water.options.x > 0.5) {
        fog_uv = vec2f((world.x - water.fog_region.x) / (water.fog_region.z - water.fog_region.x),
            (water.fog_region.w - world.y) / (water.fog_region.w - water.fog_region.y));
    }
    // Squared for the colour the water scatters; as it is for the tint of what's seen through it. A fountain's own
    // colour is squared before that, and so is its clarity.
    var tint = textureSample(fog_map, water_sampler, fog_uv).rgb;
    var clarity = select(input.colour.g, input.colour.a, kind == WATER_OCEAN);
    if (kind == WATER_FOUNTAIN) {
        tint = water.fountain.rgb * water.fountain.rgb;
        clarity = water.fountain.a;
    }
    let fog = tint * tint;
    var colour = lighting * fog;

    // The ripples, and how strongly they bend the surface: a river's by its vertices' red (all of it at a river's mouth
    // as far as it's the ocean's).
    let flow = (textureSample(flow_map, water_sampler, input.uv).xy * 2.0 - 1.0) * water.extra.y;
    var flat_normal: vec3f;
    var bump_intensity = 1.0;
    switch kind {
        case WATER_RIVER: {
            flat_normal = water_river_bump(world.xy, flow, false);
            bump_intensity = input.colour.r;
        }
        case WATER_RIVER_OCEAN: {
            flat_normal = mix(water_river_bump(world.xy, vec2f(0.0), true),
                water_ocean_bump(world.xy, water.ocean.y, water.extra.z, water.ocean.x, true), blend);
            bump_intensity = mix(input.colour.r, 1.0, input.colour.b);
        }
        case WATER_RIVER_SHALLOW: {
            flat_normal = mix(water_shallow_bump(world.xy, flow),
                water_ocean_bump(world.xy, water.ocean.y, water.extra.z, water.ocean.x, false), blend);
            bump_intensity = input.colour.r;
        }
        case WATER_FOUNTAIN: {
            flat_normal = vec3f(water_ripples(world.xy * water.options.y) * 2.0 - 1.0, water.scales.x);
        }
        default: {
            flat_normal = water_ocean_bump(world.xy, water.options.y, water.options.z, water.scales.x, false);
        }
    }
    let bump = flat_normal.xy;
    let n = normalize(vec3f(bump * flat_normal.z * bump_intensity + geometric.xy, geometric.z));
    // The ocean's highlight is the timecycle's; a river's mouth's blends towards it, as its falloff and the sunlight
    // back out blend towards the ocean's.
    let specular_intensity = select(mix(water.scales.y, gta_water_light().x, blend), gta_water_light().x, kind == WATER_OCEAN);
    let specular_falloff = mix(water.scales.z, water.ocean.z, blend);
    let fog_pierce = mix(water.options.w, water.ocean.w, blend);
    let foam_factor = length(bump) * 0.27 + 0.44;

    // The view refracted into the water (eta 2/3), half-way between the bumped and the plain normal.
    let refract_normal = normalize((n + geometric) * 0.5);
    let cosine = dot(view, refract_normal);
    let k = 1.0 - (1.0 - cosine * cosine) * 0.444444;
    var refracted = vec3f(0.0);
    if (k >= 0.0) {
        refracted = view * 0.666667 - refract_normal * (cosine * 0.666667 + sqrt(k));
    }
    var sun_through = saturate(dot(refracted, sun));
    sun_through *= sun_through;

    // The scene behind, and how much water it's seen through.
    let pixel = vec2i(input.position.xy);
    let scene_depth = water_depth_at(pixel);
    // Nothing behind: deep water over the sky the view meets (the copy holds no sky, which the tone map adds later).
    let thickness = select(max(water_view_distance(scene_depth) - depth, 0.0), 100.0, scene_depth == 0.0);
    sun_through *= min(thickness * 0.1, 1.0);
    sun_through = sun_through * sun_through * fog_pierce;
    colour = colour * gta_water_light().y + tint * directional * sun_through;
    var behind = water_background_at(pixel);
    if (scene_depth == 0.0) {
        behind = textureSampleLevel(reflection_map, reflection_sampler, paraboloid_uv(refracted), 0.0).rgb;
    }
    let fogged = tint * behind * 2.0;
    let a2 = clarity * clarity;
    let through = exp(-54.365637 * a2 * thickness);
    let along = exp(-163.096910 * a2 * thickness * abs(view.z));
    colour = mix(colour, along * (behind - fogged) + fogged, through);
    let shore = min(thickness, 1.0);

    // Foam over the shallows, lit as the surface is.
    let foam_light = saturate(dot(n, sun) * 0.7 + 0.3) * directional * shadow + ambient;
    // The foam the waves raise over their square (its wet map's, a 0.65 share), fading out over 512 metres of depth,
    // over the static foam (a 0.35 share); a fountain or pool has none. None outside the square: the sampler repeats,
    // which would bring the foam near the camera back further out.
    let wet_uv = (world.xy - gta_water_window().xy) / 512.0 + 0.5 / 256.0;
    let in_square = all(wet_uv >= vec2f(0.0)) && all(wet_uv <= vec2f(1.0));
    let wet_foam = textureSample(water_wave_foam, water_sampler, wet_uv).r * 0.65 * saturate((512.0 - depth) / 512.0)
        * select(0.0, 1.0, gta_water_window().w > 0.5 && in_square);
    let foam = select(water_foam(textureSample(foam_map, water_sampler, world.xy * water.scales.w).y * 0.35 * foam_factor + wet_foam), 0.0,
        kind == WATER_FOUNTAIN);
    colour += foam_light * shore * foam;

    // What it reflects (the sky and the clouds: World/water_common.wgsl's water_reflected), by the normal turned most of
    // the way up, kept from dipping below the view's own mirror, as the game's planar reflection is read; and the
    // fresnel.
    let reflect_normal = normalize(mix(n, vec3f(0.0, 0.0, 1.0), 0.833333));
    var reflected = reflect(view, reflect_normal);
    reflected.z = -view.z + abs(-view.z - reflected.z);
    let environment = water_reflected(reflected);
    let fresnel = water_fresnel(dot(-view, n));
    var surface = mix(colour, environment, fresnel);

    // The sun's highlight.
    let half_vector = normalize(-view + sun);
    let highlight = pow(saturate(dot(half_vector, n)), specular_falloff) * specular_intensity * shadow;
    surface += directional * highlight;
    // The world's fog at the water's surface, as the game's fog pass takes the water (Gta5/world_fog.wgsl).
    return gta_world_fogged(vec4f(mix(colour, surface, shore), 1.0), input.place, input.position.xy);
}
