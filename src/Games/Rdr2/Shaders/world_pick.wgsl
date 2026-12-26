// Red Dead Redemption 2's cut-outs in the world's picking: their holes aren't them, what's behind is picked; and its
// decals, picked where they show. Put after World/world_pick.wgsl and Rdr2/cutout.wgsl.

// The start of Rdr2/material.wgsl's MaterialUniforms, as Rdr2/world_shadow.wgsl reads it, for the cut-outs' test.
struct Rdr2PickMaterial {
    base_colour_factor: vec4f,
    surface: vec4f,
    emission_alpha_layers: vec4f,
    decal_opacity: vec4f,
    flags: vec4u,
};

@group(1) @binding(0) var<uniform> material: Rdr2PickMaterial;
@group(1) @binding(1) var material_sampler: sampler;
@group(1) @binding(2) var base_texture: texture_2d<f32>;

// A cut-out's holes aren't it: what's behind them is picked.
@fragment
fn fs_world_pick_masked(input: PickOutput) -> @location(0) vec4u {
    let hit = picked(input.position, input.source, input.offset);
    var alpha = textureSample(base_texture, material_sampler, input.uv).a * material.base_colour_factor.a;
    if (((material.flags.w >> 3u) & 3u) == 2u) {
        alpha *= input.alpha;
    }
    if (!rdr2_cutout_picks(alpha, material.flags.w, material.emission_alpha_layers.y)) {
        discard;
    }
    return hit;
}

// How much a decal shows, as Rdr2/material.wgsl draws it: its base colour's alpha, by its vertices' where they carry
// it (an edge faded out), by its opacity.
fn rdr2_decal_coverage(input: PickOutput) -> f32 {
    var alpha = textureSample(base_texture, material_sampler, input.uv).a * material.base_colour_factor.a;
    if (((material.flags.w >> 3u) & 3u) == 2u) {
        alpha *= input.alpha;
    }
    return alpha * material.decal_opacity.x;
}

// A decal is picked where it shows, at a quarter or more; what it lies on elsewhere.
@fragment
fn fs_world_pick_decal(input: PickOutput) -> @location(0) vec4u {
    let hit = picked(input.position, input.source, input.offset);
    if (rdr2_decal_coverage(input) < 0.25) {
        discard;
    }
    return hit;
}

// A model of decals alone is outlined where they show, as they're picked.
@fragment
fn fs_world_mask_decal(input: PickOutput) -> @location(0) vec4f {
    if (rdr2_decal_coverage(input) < 0.25) {
        discard;
    }
    return vec4f(1.0, 0.0, 0.0, 1.0);
}
