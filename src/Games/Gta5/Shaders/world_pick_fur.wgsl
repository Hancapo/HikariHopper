// GTA V's fur grass in the world's picking: its surface, but not past furAlphaDistance's far end, where
// Gta5/world_fur.wgsl draws none of it, so what's behind a lawn faded out is picked.
// Put after World/world_pick.wgsl.

// Gta5/fur.wgsl's Fur, as far as its fade: furAlphaDistance's near and far in x and y of the tenth.
struct FurPickMaterial {
    values: array<vec4f, 10>,
};

@group(1) @binding(0) var<uniform> fur_pick: FurPickMaterial;

struct FurPickOutput {
    @builtin(position) position: vec4f,
    // Where it is, relative to the camera.
    @location(0) offset: vec3f,
    @location(1) @interpolate(flat) source: u32,
};

@vertex
fn vs_world_pick_fur(@location(0) position: vec3f, @location(8) source_index: u32) -> FurPickOutput {
    var output: FurPickOutput;
    output.position = placed(position, source_index);
    let instance = world_instances[source_index];
    output.offset = (instance_model(instance) * vec4f(position, 1.0)).xyz - scene.eye.xyz;
    output.source = source_index;
    return output;
}

@fragment
fn fs_world_pick_fur(input: FurPickOutput) -> @location(0) vec4u {
    let far = fur_pick.values[9].y;
    let hit = picked(input.position, input.source, input.offset);
    if (dot(input.offset, input.offset) >= far * far) {
        discard;
    }
    return hit;
}
