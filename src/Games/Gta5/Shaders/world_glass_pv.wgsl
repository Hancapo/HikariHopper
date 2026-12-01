// GTA V's vertex-lit map glass in its world: Gta5/glass_pv.wgsl's, each placement's moved by its matrix first, lit in
// the interior room it's in, blended after the world's fog pass and taking the fog itself, as the game's forward pass
// does. Put after Gta5/glass_pv.wgsl, World/world_instances.wgsl, Gta5/fog.wgsl and Gta5/world_fog.wgsl.

@vertex
fn vs_glass_pv_world(input: SurfaceInput, @location(8) source_index: u32) -> GlassPvOutput {
    let instance = world_instances[source_index];
    let model = instance_model(instance);
    let place = (model * vec4f(input.position, 1.0)).xyz - scene.origin.xyz;
    let normal = (instance_normal_matrix(instance) * vec4f(input.normal, 0.0)).xyz;
    var output = glass_pv_vertex(place, normal, input.uv0, input.colour0, instance_room(instance));
    output.lod_fade = instance_lod_fade(instance);
    output.position = scene.view_projection * vec4f(place, 1.0);
    return output;
}

@fragment
fn fs_glass_pv_world(input: GlassPvOutput) -> @location(0) vec4f {
    use_local_lights(input.position.xy, input.place);
    // Left out after shading, which needs uniform control flow.
    let colour = shade_glass_pv(input);
    if (!lod_fade_keeps(input.position.xy, input.lod_fade)) {
        discard;
    }
    return gta_world_fogged(colour, input.place, input.position.xy);
}
