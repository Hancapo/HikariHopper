// Watch Dogs' DriverVegetation: the G-buffer pass of meta\mesh_drivervegetation.fx, ported line for line,
// with its variations as flags rather than defines (Rendering/WatchDogs/DriverVegetation.cs says which), then the
// deferred lighting (common.wgsl). The plant is drawn in its rest pose from the model's own vertices: the wind
// animation (VEGETATION_ANIM, VEGETATION_ANIM_LEAF, USE_GLOBAL_WIND, and with it VegetationAnimDiffuseColorBoost, which
// scales by the wind's strength), the obstacle displacement (USE_DISPLACEMENT_TEXTURE, LAST_DISPLACEMENT_SPHERE_INDEX,
// REDUCE_STRETCHING), instancing and the debug outputs and options are left out. The random diffuse colour is picked
// per plant from the instance's world position, set in code: the model stands at the origin, so only the vertex colour's
// green (the main animation's phase shift) picks it. The program writes no occlusion (the vertex colour's alpha is the
// leaf animation's weight) and no specular. Put after common.wgsl.
//
// Constants (wd.v): 0-7 DiffuseColors (the eight random diffuse colours), 8 DiffuseUVTiling1 (its xy on the first UV
// set, as the program reads it), 9 NormalUVTiling1, 10 DiffuseColor1 and NormalIntensity, 11 DIFFUSE_MAP_BASE and
// NORMALMAP.
// Textures: t0 DiffuseTexture1, t1 NormalTexture1.

// The program's own ALPHA_REF: it clips by the diffuse's alpha whatever ALPHA_TEST says.
const WD_DRIVERVEGETATION_ALPHA_REF: f32 = 0.5;

fn wd_drivervegetation_gbuffer(input: WdVaryings) -> WdGBuffer {
    let diffuse_map_base = on(wd.v[11].x);
    let normal_map = on(wd.v[11].y);

    // What the vertex stage passes on.
    let albedo_uv = input.uvs.xy * wd.v[8].xy;
    let normal_uv = switch_group_and_tiling(input.uvs, wd.v[9]);
    // worldMatrix._m30 + worldMatrix._m31 + 2 * color.g, the instance at the origin.
    let per_plant_random_value = 2.0 * input.colour.g;
    let random_color_index = clamp(i32(floor(fract(per_plant_random_value) * 8.0)), 0, 7);
    // Random diffuse color; without wind (windStrength 0) the wind animation's boost leaves it as it is.
    let diffuse_color = wd.v[10].rgb * wd.v[random_color_index].xyz;

    // Sampled up front: WGSL samples only where control flow is uniform.
    let diffuse_sample = textureSample(wd_t0, wd_sampler, albedo_uv);
    let normal_sample = wd_uncompress_normal_map(textureSample(wd_t1, wd_sampler, normal_uv));

    var diffuse_texture = vec4f(1.0);
    if (diffuse_map_base) {
        diffuse_texture = diffuse_sample;
    }

    // Alpha test
    if (diffuse_texture.a < WD_DRIVERVEGETATION_ALPHA_REF) {
        discard;
    }

    // Drawn from both sides, the normal as it is on either.
    let vertex_normal = normalize(input.normal);
    var normal = vertex_normal;
    if (normal_map) {
        var normal_ts = normal_sample;
        normal_ts = vec3f(normal_ts.xy * wd.v[10].w, normal_ts.z);
        normal = wd_tangent_to_world(input, normal_ts);
    }

    var g = wd_gbuffer();
    g.albedo = diffuse_color * diffuse_texture.rgb;
    g.normal = normal;
    return g;
}

fn wd_shade(input: WdVaryings, front: bool) -> vec4f {
    let g = wd_drivervegetation_gbuffer(input);
    return wd_output(wd_deferred_light(g, input.relative), 1.0);
}
