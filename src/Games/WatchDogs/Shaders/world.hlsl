WdVaryings vs_wd_world(WdVertex stored, uint source_index : LOC8)
{
    WorldInstance instance = load_instance(source_index);
    WdVertex vertex = wd_vertex(stored);
    vertex.position = instance_position(instance, vertex.position, stored.uv2);
    float4x4 model = instance_model(instance);
    vertex.position = (mul(float4(vertex.position, 1.0), model)).xyz - scene.origin.xyz;
    vertex.normal = normalize((mul(float4(vertex.normal, 0.0), instance_normal_matrix(instance))).xyz);
    float3 tangent = normalize((mul(float4(vertex.tangent.xyz, 0.0), model)).xyz);
    vertex.tangent = float4(tangent, vertex.tangent.w * instance_handedness(instance));
    WdVaryings output = wd_project(vertex);
    output.placement = model[3].xyz;
    output.fade = instance_lod_fade(instance);
    return output;
}

float4 fs_wd_world(WdVaryings input, bool front : SV_IsFrontFace) : SV_Target0
{
    use_local_lights(input.position.xy, input.relative);
    float4 colour = wd_shade(input, front);
    if (!lod_fade_keeps(input.position.xy, input.fade)) { discard; }
    float3 pointPos = input.relative + scene.origin.xyz;
    float3 ray = pointPos - scene.eye.xyz;
    float fog = wd_fog_factor(ray);
    // The surface behind an additive light already contributed the fog colour.
    float3 haze = (on(wd.v[31].w) ? (float3)0.0 : wd_fog_colour(ray));
    return float4(lerp(colour.rgb, haze, fog), colour.a);
}
