@vertex
fn vs_wd_world(stored: WdVertex, @location(8) source_index: u32) -> WdVaryings {
    let instance = world_instances[source_index];
    var vertex = wd_vertex(stored);
    vertex.position = instance_position(instance, vertex.position, stored.uv2);
    let model = instance_model(instance);
    vertex.position = (model * vec4f(vertex.position, 1.0)).xyz - scene.origin.xyz;
    vertex.normal = normalize((instance_normal_matrix(instance) * vec4f(vertex.normal, 0.0)).xyz);
    let tangent = normalize((model * vec4f(vertex.tangent.xyz, 0.0)).xyz);
    vertex.tangent = vec4f(tangent, vertex.tangent.w * instance_handedness(instance));
    var output = wd_project(vertex);
    output.placement = model[3].xyz;
    output.fade = instance_lod_fade(instance);
    return output;
}

@fragment
fn fs_wd_world(input: WdVaryings, @builtin(front_facing) front: bool) -> @location(0) vec4f {
    use_local_lights(input.position.xy, input.relative);
    let colour = wd_shade(input, front);
    if (!lod_fade_keeps(input.position.xy, input.fade)) { discard; }
    let point = input.relative + scene.origin.xyz;
    let ray = point - scene.eye.xyz;
    let fog = wd_fog_factor(length(ray), point.z);
    // The surface behind an additive light already contributed the fog colour.
    let haze = select(wd_fog_colour(ray), vec3f(0.0), on(wd.v[31].w));
    return vec4f(mix(colour.rgb, haze, fog), colour.a);
}
