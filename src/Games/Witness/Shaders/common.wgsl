// What The Witness' material programs share: their bindings, the vertex stage, and the game's lighting of a surface:
// the sun with its shadow, the light baked into its lightmap, and the light probe near the camera. Each program's file
// follows it and defines witness_shade, the colour and alpha its pixel ends up with. Put after Witness/frame.wgsl.

struct WitnessParams {
    // The colour, and light of its own.
    colour: vec4f,
    // The gloss exponent, and how metallic it is; then the decal's scroll.
    specular: vec4f,
    // A plant's: how far its shadow is taken along the sun, and the slope and offset its edge-on cards fade by.
    foliage: vec4f,
    // How sharply the layers blend.
    blend: vec4f,
    // How much of the island's colours each layer takes.
    tint: vec4f,
    // Whether it has a lightmap, whether that's read at its vertices, which half of the island's colour map it reads, and
    // whether it takes its entity's colour (two for a plant, over its map's mean).
    flags: vec4f,
    // The mean colour of each layer's colour map.
    mean0: vec4f,
    mean1: vec4f,
    mean2: vec4f,
};

@group(1) @binding(0) var<uniform> material: WitnessParams;
@group(1) @binding(1) var material_sampler: sampler;
@group(1) @binding(2) var colour_map0: texture_2d<f32>;
@group(1) @binding(3) var normal_map0: texture_2d<f32>;
@group(1) @binding(4) var blend_map0: texture_2d<f32>;
@group(1) @binding(5) var colour_map1: texture_2d<f32>;
@group(1) @binding(6) var normal_map1: texture_2d<f32>;
@group(1) @binding(7) var blend_map1: texture_2d<f32>;
@group(1) @binding(8) var colour_map2: texture_2d<f32>;
@group(1) @binding(9) var normal_map2: texture_2d<f32>;
@group(1) @binding(10) var blend_map2: texture_2d<f32>;
@group(1) @binding(11) var colour_map3: texture_2d<f32>;
@group(1) @binding(12) var normal_map3: texture_2d<f32>;
@group(1) @binding(13) var blend_map3: texture_2d<f32>;

struct WitnessVertex {
    @location(0) position: vec3f,
    @location(1) normal: vec3f,
    @location(2) tangent: vec4f,
    @location(3) uv: vec2f,
    @location(4) lightmap_uv: vec2f,
    @location(5) colour: vec4f,
};

struct WitnessVaryings {
    @builtin(position) position: vec4f,
    // The position relative to the scene's origin.
    @location(0) relative: vec3f,
    @location(1) normal: vec3f,
    @location(2) tangent: vec3f,
    @location(3) binormal: vec3f,
    @location(4) uv: vec4f,
    @location(5) colour: vec4f,
    @location(6) baked: vec3f,
    @location(7) @interpolate(flat) placement: u32,
    @location(8) @interpolate(flat) fade: vec2f,
};

fn witness_project(vertex: WitnessVertex, placement: u32, middle: vec3f) -> WitnessVaryings {
    var output: WitnessVaryings;
    output.relative = witness_vertex(vertex.position, vertex.colour, middle);
    output.position = scene.view_projection * vec4f(output.relative, 1.0);
    output.normal = vertex.normal;
    output.tangent = vertex.tangent.xyz;
    output.binormal = cross(vertex.normal, vertex.tangent.xyz) * vertex.tangent.w;
    output.uv = vec4f(vertex.uv, vertex.lightmap_uv);
    output.colour = vertex.colour;
    output.placement = placement;
    output.baked = vec3f(0.0);
    if (material.flags.y > 0.5) {
        output.baked = witness_baked_vertex(witness_placement(placement), vertex.lightmap_uv);
    }
    output.fade = vec2f(0.0);
    return output;
}

// The first placement has no lightmap: the viewer's, and what the game lights by default.
fn witness_placement(index: u32) -> WitnessPlacement {
    if (index == 0u) {
        return WitnessPlacement(vec4f(0.0), vec4f(0.0), vec4f(1.0));
    }
    return witness_placements[index];
}

@vertex
fn vs_witness(vertex: WitnessVertex) -> WitnessVaryings {
    return witness_project(vertex, 0u, vertex.position);
}

@vertex
fn vs_witness_world(stored: WitnessVertex, @location(8) source_index: u32) -> WitnessVaryings {
    let instance = world_instances[source_index];
    if (is_grass(instance)) {
        return witness_blade(stored, instance);
    }
    var vertex = stored;
    let model = instance_model(instance);
    vertex.position = (model * vec4f(stored.position, 1.0)).xyz - scene.origin.xyz;
    vertex.normal = normalize((instance_normal_matrix(instance) * vec4f(stored.normal, 0.0)).xyz);
    vertex.tangent = vec4f(normalize((model * vec4f(stored.tangent.xyz, 0.0)).xyz), stored.tangent.w * instance_handedness(instance));
    var output = witness_project(vertex, u32(max(instance.n3.x, 0.0) + 0.5), model[3].xyz - scene.origin.xyz);
    output.fade = instance_lod_fade(instance);
    return output;
}

// Three bytes a placement keeps in one number.
fn witness_unpack(packed: f32) -> vec3f {
    let bits = u32(packed);
    return vec3f(f32(bits & 255u), f32(bits >> 8u & 255u), f32(bits >> 16u & 255u)) / 255.0;
}

// A blade of grass: its placement carries the light baked onto it, the ground's colour under it and its own, and where
// it goes as the camera leaves (WitnessGrass). Its tip takes its own colour and its foot the ground's; it's lit as the
// ground it stands on is.
fn witness_blade(stored: WitnessVertex, instance: WorldInstance) -> WitnessVaryings {
    var output: WitnessVaryings;
    let model = instance_model(instance);
    var position = (model * vec4f(stored.position, 1.0)).xyz;
    let size = length(vec2f(instance.m0.x, instance.m0.y));
    // Two flutters over a slow gust, more towards the tip.
    let flutter = (stored.colour.r * 0.4 + witness.wind.w) * vec2f(0.975, 0.375);
    let gust = witness_wave((dot(position.xy, witness.wind.xy) * 8.0 + witness.wind.w) * 0.193) * 4.0;
    let sway = gust - 0.25 * (witness_wave(flutter.x) + witness_wave(flutter.y));
    position -= vec3f(sway * size * witness.wind.xy * stored.colour.r, 0.0);
    output.relative = position - scene.origin.xyz;
    output.position = scene.view_projection * vec4f(output.relative, 1.0);
    output.normal = normalize(cross(instance.m0.xyz, instance.m1.xyz));
    output.tangent = vec3f(1.0, 0.0, 0.0);
    output.binormal = vec3f(0.0, 1.0, 0.0);
    output.uv = vec4f(stored.uv, 0.0, 0.0);
    let ground = witness_unpack(instance.n1.w);
    let own = witness_unpack(instance.n2.w);
    let tint = mix(ground * ground, own * own, stored.colour.a) / max(material.mean0.rgb, vec3f(0.001));
    let distance = length(instance.m3.xyz - scene.eye.xyz);
    output.colour = vec4f(tint, saturate((instance.n3.y - distance) / max(instance.n3.y - instance.n3.x, 0.01)));
    let baked = witness_unpack(instance.n0.w);
    output.baked = baked * baked * instance.n3.w;
    output.placement = 0u;
    output.fade = vec2f(-1.0, 0.0);
    return output;
}

struct WitnessPixel {
    // From the pixel to the camera.
    to_camera: vec3f,
    // The interpolated normal, turned to the side seen where both are.
    ground: vec3f,
    normal: vec3f,
    baked: vec3f,
    // The colour the surface is multiplied by, and its own light.
    tint: vec4f,
};

fn witness_unpack_normal(sampled: vec4f) -> vec3f {
    let xy = 2.0 * vec2f(sampled.r * sampled.a, sampled.g) - 254.0 / 255.0;
    return vec3f(xy, sqrt(max(0.0, 1.0 - dot(xy, xy))));
}

// Whether a blade of grass is being shaded.
fn witness_is_blade(input: WitnessVaryings) -> bool {
    return input.fade.x < -0.5;
}

fn witness_blade_shade(input: WitnessVaryings, texel: vec4f) -> vec4f {
    if (texel.a * input.colour.a < 0.4) { discard; }
    let ground = normalize(input.normal);
    let facing = saturate(dot(ground, witness_sun()));
    let sun = witness_sunlight(input.relative, ground) * facing * facing;
    return vec4f(saturate(texel.rgb * input.colour.rgb) * 0.78 * (sun + input.baked), 1.0);
}

// What a surface is multiplied by, and its own light: its entity's, where it has one and the material takes it.
fn witness_colour(placement: WitnessPlacement) -> vec4f {
    if (material.flags.w < 0.5 || placement.atlas.w < 0.5) {
        return material.colour;
    }
    var colour = vec4f(placement.colour.rgb, placement.colour.a * 10.0);
    // A plant's is the mean it ends up with.
    if (material.flags.w > 1.5) {
        colour = vec4f(colour.rgb / select(vec3f(1.0), material.mean0.rgb, material.mean0.rgb > vec3f(0.0)), colour.a);
    }
    return colour;
}

fn witness_pixel(input: WitnessVaryings, tangent_normal: vec3f, side: f32) -> WitnessPixel {
    var pixel: WitnessPixel;
    pixel.to_camera = normalize(scene.eye.xyz - scene.origin.xyz - input.relative);
    pixel.ground = normalize(input.normal) * side;
    pixel.normal = normalize(input.tangent * tangent_normal.x + input.binormal * tangent_normal.y + pixel.ground * tangent_normal.z);
    let placement = witness_placement(input.placement);
    if (material.flags.y > 0.5) {
        pixel.baked = input.baked;
    } else if (material.flags.x > 0.5) {
        pixel.baked = witness_baked(placement, input.uv.zw);
    } else {
        pixel.baked = witness.default_light.rgb;
    }
    pixel.tint = witness_colour(placement);
    return pixel;
}

// The sun's light at a point, before its angle.
fn witness_sunlight(relative: vec3f, ground: vec3f) -> vec3f {
    return witness.sun.rgb * sun_shadow(relative, ground);
}

fn witness_probe_fade(relative: vec3f) -> f32 {
    return saturate((32.0 - distance(relative + scene.origin.xyz, scene.eye.xyz)) / 16.0) * witness.probe.w;
}

// How the light probe bends the baked light towards the bumps.
fn witness_probe_ratio(pixel: WitnessPixel, fade: f32) -> vec3f {
    if (fade <= 0.0) {
        return vec3f(1.0);
    }
    let bent = textureSampleLevel(witness_probe, reflection_sampler, -pixel.normal, 3.0).rgb;
    let flat = textureSampleLevel(witness_probe, reflection_sampler, -pixel.ground, 3.0).rgb;
    return mix(vec3f(1.0), bent / max(flat, vec3f(0.001)), fade);
}

fn witness_specular_edge(cosine: f32) -> f32 {
    return min(1.0, exp2(-9.0 * cosine));
}

struct WitnessLight {
    diffuse: vec3f,
    specular: vec3f,
    glancing: vec3f,
};

fn witness_add(sum: WitnessLight, pixel: WitnessPixel, towards: vec3f, colour: vec3f, gloss: f32) -> WitnessLight {
    var result = sum;
    let halfway = normalize(pixel.to_camera + towards);
    let facing = saturate(dot(pixel.normal, towards));
    let shine = saturate(dot(pixel.normal, halfway));
    result.diffuse += colour * 0.78 * facing * facing;
    let specular = colour * shine * pow(shine, max(1.0, gloss));
    result.specular += specular;
    result.glancing += specular * witness_specular_edge(dot(towards, halfway));
    return result;
}

// A solid surface: albedo's alpha says how much it shines.
fn witness_lit(input: WitnessVaryings, pixel: WitnessPixel, albedo: vec4f) -> vec3f {
    let gloss = material.specular.x;
    var sum: WitnessLight;
    if (dot(pixel.normal, witness_sun()) > 0.0) {
        sum = witness_add(sum, pixel, witness_sun(), witness_sunlight(input.relative, pixel.ground), gloss);
    }
    let list = local_light_list();
    for (var i = 0u; i < list.y; i++) {
        let source = local_lights[local_light_tiles[list.x + i]];
        let ray = local_place - source.position_radius.xyz;
        let reach = saturate(length(ray) / source.position_radius.w);
        let towards = -normalize(ray);
        var amount = reach / max(1.0 - reach * reach, 1e-4) * 0.5 + 1.0;
        amount = 1.0 / (amount * amount);
        // The cone, soft towards its edge.
        let along = dot(-towards, source.direction_inner.xyz);
        let outer = source.outer_falloff.x;
        amount *= smoothstep(outer, max(source.direction_inner.w, outer + 1e-3), along);
        if (amount > 0.0) {
            amount *= local_shadow(source, ray, pixel.ground, dot(pixel.ground, towards));
            sum = witness_add(sum, pixel, towards, source.colour_type.rgb * amount, gloss);
        }
    }
    let fade = witness_probe_fade(input.relative);
    let k = (gloss + 2.0) / 8.0;
    if (fade > 0.0) {
        let mirrored = textureSampleLevel(witness_probe, reflection_sampler, reflect(pixel.to_camera, pixel.normal), 3.5 - 0.5 * log2(max(gloss, 1.0))).rgb;
        let shine = mirrored * pixel.baked * witness.probe.rgb * fade / k;
        sum.specular += shine;
        sum.glancing += shine * witness_specular_edge(dot(pixel.normal, pixel.to_camera));
    }
    sum.diffuse += pixel.baked * witness_probe_ratio(pixel, fade) * 0.39 * (1.0 + saturate(dot(pixel.normal, pixel.ground)));
    let colour = albedo.rgb * pixel.tint.rgb;
    let metal = saturate(material.specular.y);
    let share = 0.8 * metal;
    return colour * (sum.diffuse * (1.0 - metal) + pixel.tint.w)
        + k * ((0.03 * albedo.a + share * colour) * sum.specular + (0.97 * albedo.a + share * (1.0 - colour)) * sum.glancing);
}

// How much of a card seen edge-on is left, by the way it faces.
fn witness_card_alpha(input: WitnessVaryings, alpha: f32) -> f32 {
    let face = normalize(cross(dpdy(input.relative), dpdx(input.relative)));
    let to_camera = normalize(scene.eye.xyz - scene.origin.xyz - input.relative);
    let shown = saturate(material.foliage.z * min(abs(dot(face, to_camera)), 1.0) + material.foliage.w);
    return saturate(alpha + shown * shown * (3.0 - 2.0 * shown) - 1.0);
}

// The island's colours over a layer, where it takes them.
fn witness_tinted(texel: vec3f, relative: vec3f, mean: vec3f, amount: f32) -> vec3f {
    if (amount <= 0.0 || witness.sun.w < 0.5) {
        return texel;
    }
    let point = relative.xy + scene.origin.xy;
    let map = witness.colour_map;
    let uv = vec2f(point.x * map.x + map.z, (point.y * map.x + map.w + material.flags.z) * 0.5);
    let island = textureSampleLevel(witness_colour_map, material_sampler, uv, 0.0).rgb;
    return mix(texel, saturate(island * texel / max(mean, vec3f(0.001))), amount);
}

fn witness_frame(input: WitnessVaryings, colour: vec4f) -> vec4f {
    let fog = witness_fog(input.relative + scene.origin.xyz);
    return vec4f(colour.rgb * witness.default_light.w * fog.w + fog.rgb, colour.a);
}

@fragment
fn fs_witness(input: WitnessVaryings, @builtin(front_facing) front: bool) -> @location(0) vec4f {
    return witness_frame(input, witness_shade(input, front));
}

@fragment
fn fs_witness_world(input: WitnessVaryings, @builtin(front_facing) front: bool) -> @location(0) vec4f {
    use_local_lights(input.position.xy, input.relative);
    let colour = witness_shade(input, front);
    if (!lod_fade_keeps(input.position.xy, input.fade)) { discard; }
    return witness_frame(input, colour);
}
