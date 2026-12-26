// What's under the pointer in a game's world, and the outline of what's picked: each placement drawn into an id target
// (its asset's number and its own), nearest first, cut-outs where their game's alpha test keeps them
// (each game's, put after this); and one placement's shape into Scene/outline.wgsl's mask. Put
// after Scene/scene.wgsl and World/world_instances.wgsl.

// The asset being drawn: its number, from 1 (0 is nothing).
struct PickAsset {
    id: vec4u,
};

@group(2) @binding(0) var<uniform> pick_asset: PickAsset;

// A placement's vertex relative to the camera; grass isn't picked, so it's drawn as nothing.
fn placed(position: vec3f, source_index: u32) -> vec4f {
    let instance = world_instances[source_index];
    if (is_grass(instance)) {
        return vec4f(0.0, 0.0, 0.0, 1.0);
    }
    let world = (instance_model(instance) * vec4f(position, 1.0)).xyz - scene.origin.xyz;
    return scene.view_projection * vec4f(world, 1.0);
}

struct PickOutput {
    @builtin(position) position: vec4f,
    @location(0) uv: vec2f,
    @location(1) alpha: f32,
    @location(2) @interpolate(flat) source: u32,
    @location(3) offset: vec3f,
};

@vertex
fn vs_world_pick(@location(0) position: vec3f, @location(3) uv: vec2f, @location(5) colour: vec4f,
    @location(7) uv2: vec2f, @location(8) source_index: u32) -> PickOutput {
    var output: PickOutput;
    let instance = world_instances[source_index];
    let local = instance_position(instance, position, uv2);
    output.position = placed(local, source_index);
    // Leave out the translation so even a small face far from the world's origin has precise derivatives.
    output.offset = (instance_model(instance) * vec4f(local, 0.0)).xyz;
    output.uv = uv;
    output.alpha = colour.a;
    output.source = source_index;
    return output;
}

// The fourth word holds the face normal, not the smoothed lighting normal. Project the hemisphere with
// positive Z onto a disc. WorldSurface faces it toward the ray's starting point when it reads it back.
fn picked(position: vec4f, source: u32, offset: vec3f) -> vec4u {
    let n = normalize(cross(dpdx(offset), dpdy(offset)));
    let upper = select(n, -n, n.z < 0.0);
    return vec4u(pick_asset.id.x, source, bitcast<u32>(position.z), pack2x16snorm(upper.xy / (1.0 + upper.z)));
}

@fragment
fn fs_world_pick(input: PickOutput) -> @location(0) vec4u {
    return picked(input.position, input.source, input.offset);
}

// The picked placement's shape, all of it, into the outline's mask.
@vertex
fn vs_world_mask(@location(0) position: vec3f, @location(7) uv2: vec2f, @location(8) source_index: u32) -> @builtin(position) vec4f {
    return placed(instance_position(world_instances[source_index], position, uv2), source_index);
}

@fragment
fn fs_world_mask() -> @location(0) vec4f {
    return vec4f(1.0, 0.0, 0.0, 1.0);
}
