// A test's stand-in for the terrain's soft self-shadow (Gta5/self_shadow.wgsl, put before this): a self-shadow of none
// left of a column and whole from it on, over a surface whose distance from the eye grows across the screen by a slope,
// softened as Gta5/terrain.wgsl's shade_terrain softens it, its neighbours found along the screen derivatives.

struct Probe {
    // The first column whole.
    edge: f32,
    // The distance from the eye at the left edge, and how much it grows a pixel to the right.
    depth: f32,
    slope: f32,
    unused: f32,
}

@group(0) @binding(0) var<uniform> probe: Probe;

@vertex
fn vs_probe(@builtin(vertex_index) index: u32) -> @builtin(position) vec4f {
    let corner = vec2f(f32((index << 1u) & 2u), f32(index & 2u));
    return vec4f(corner * 2.0 - 1.0, 0.5, 1.0);
}

fn probe_self_shadow(x: f32) -> f32 {
    return select(0.0, 1.0, x >= probe.edge);
}

@fragment
fn fs_probe(@builtin(position) position: vec4f) -> @location(0) vec4f {
    let x = position.x;
    let x_d = vec2f(dpdx(x), dpdy(x));
    let depth = probe.depth + probe.slope * x;
    let depth_d = vec2f(dpdx(depth), dpdy(depth));
    var neighbours: array<f32, 4>;
    var depths: array<f32, 4>;
    for (var i = 0; i < 4; i++) {
        let off = soft_self_shadow_offset(i);
        neighbours[i] = probe_self_shadow(x + dot(off, x_d));
        depths[i] = depth + dot(off, depth_d);
    }
    return vec4f(soft_self_shadow(probe_self_shadow(x), depth, neighbours, depths), 0.0, 0.0, 1.0);
}
