@vertex
fn vs_wd_world(stored: WdVertex, @location(8) source_index: u32) -> WdVaryings {
    let instance = world_instances[source_index];
    var vertex = wd_vertex(stored);
    let model = instance_model(instance);
    vertex.position = (model * vec4f(vertex.position, 1.0)).xyz - scene.origin.xyz;
    vertex.normal = normalize((instance_normal_matrix(instance) * vec4f(vertex.normal, 0.0)).xyz);
    let tangent = normalize((model * vec4f(vertex.tangent.xyz, 0.0)).xyz);
    vertex.tangent = vec4f(tangent, vertex.tangent.w * instance_handedness(instance));
    var output = wd_project(vertex);
    output.fade = instance_lod_fade(instance);
    return output;
}

@fragment
fn fs_wd_world(input: WdVaryings, @builtin(front_facing) front: bool) -> @location(0) vec4f {
    let colour = wd_shade(input, front);
    if (!lod_fade_keeps(input.position.xy, input.fade)) { discard; }
    let distance = length(input.relative + scene.origin.xyz - scene.eye.xyz);
    let transmission = exp(-0.00024 * max(distance - 50.0, 0.0));
    return vec4f(mix(wd_horizon(), colour.rgb, transmission), colour.a);
}
