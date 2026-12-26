// GTA V's cut-outs in the world's picking: their holes aren't them, what's behind is picked, where the alpha is under
// their reference (hair's, at half); and its decals, picked (and outlined) where they show, as Gta5/surface.wgsl's decal
// alpha has them: the diffuse map's, by the vertex alpha for the decal shaders, and for a night-only decal by the
// day/night balance (the pick asset's id.y); decal_dirt's, the map's channels its mask takes, by the vertex alpha.
// Put after World/world_pick.wgsl.

// Gta5/surface.wgsl's Material, as far as its decal's kind and mask, decal (the 31st): the alpha reference is extra.x (the fourth); whether the
// vertex alpha is a decal's, parallax_global.y (the nineteenth); whether a decal is night-only, environment.z (the 26th).
struct GtaPickMaterial {
    values: array<vec4f, 31>,
};

@group(1) @binding(0) var<uniform> material: GtaPickMaterial;
@group(1) @binding(1) var surface_sampler: sampler;
@group(1) @binding(2) var diffuse_map: texture_2d<f32>;

@fragment
fn fs_world_pick_masked(input: PickOutput) -> @location(0) vec4u {
    let hit = picked(input.position, input.source, input.offset);
    if (textureSample(diffuse_map, surface_sampler, input.uv).a < min(material.values[3].x, 128.5 / 255.0)) {
        discard;
    }
    return hit;
}

// How much a decal shows, as it's drawn.
fn gta_decal_coverage(input: PickOutput) -> f32 {
    let map = textureSample(diffuse_map, surface_sampler, input.uv);
    var alpha = select(map.a, saturate(dot(map.rgb, material.values[30].yzw)), material.values[30].x > 2.5);
    if (material.values[18].y > 0.5) {
        alpha *= input.alpha;
        if (material.values[25].z > 0.5) {
            alpha *= bitcast<f32>(pick_asset.id.y);
        }
    }
    return alpha;
}

// A decal is picked where it shows, at a quarter or more; what it lies on elsewhere.
@fragment
fn fs_world_pick_decal(input: PickOutput) -> @location(0) vec4u {
    let hit = picked(input.position, input.source, input.offset);
    if (gta_decal_coverage(input) < 0.25) {
        discard;
    }
    return hit;
}

// A model of decals alone is outlined where they show, as they're picked.
@fragment
fn fs_world_mask_decal(input: PickOutput) -> @location(0) vec4f {
    if (gta_decal_coverage(input) < 0.25) {
        discard;
    }
    return vec4f(1.0, 0.0, 0.0, 1.0);
}
