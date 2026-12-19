// Watch Dogs' RealTreeDriverTrunk: the G-buffer pass of meta\realtree_drivertrunk.fx, ported line for line,
// with its variations as flags rather than defines (Rendering/WatchDogs/RealTreeDriverTrunk.cs says which), then the
// deferred lighting (common.wgsl). The game builds a trunk from RealTree's compressed branch nodes
// (realtreedecompression.inc.fx, RealtreeTrunk.inc.fx's GetRealtreeTransform: each node's position, radius and axis swept
// round its stencil, LOD morphing, the per-tree size variation); here it is drawn in its rest pose from the model's own
// vertices, their normal, tangent and binormal as the frame. GetRealtreeTransform's outputs come from those vertices:
// uv.xy the first UV set and uv.zw the second, and its colour from the vertex colour, red the diffuse occlusion
// (TxtBlendAndOcclusion.y) and green the second texture's blend (TxtBlendAndOcclusion.x), its alpha one as the game's
// trunk colour has it. The wind animation (VEGETATION_ANIM, VEGETATION_ANIM_TRUNK_TEXTURE), the caps' variation (CAPS:
// an engine branch, not the material's), instancing, the burnt texture (declared, never read) and the debug outputs are
// left out. Put after common.wgsl.
//
// Constants (wd.v): 0 DiffuseTiling1 and DiffuseTiling2, 1 NormalTiling1 and SpecularTiling1, 2 SpecularPower (power,
// a second one, both over 8192), 3 DiffuseColor1 and Reflectance, 4 DiffuseColor2 and OcclusionIntensity, 5 NORMALMAP,
// SPECULARMAP, DIFFUSEMAP2.
// Textures: t0 DiffuseTexture1, t1 DiffuseTexture2, t2 NormalTexture1, t3 SpecularTexture1 (red the gloss, green the
// specular occlusion).

fn wd_realtreedrivertrunk_gbuffer(input: WdVaryings) -> WdGBuffer {
    let normal_map = on(wd.v[5].x);
    let specular_map = on(wd.v[5].y);
    let diffuse_map2 = on(wd.v[5].z);

    // What the vertex stage passes on, GetRealtreeTransform's uv and colour from the model's vertices.
    let uv = input.uvs;
    let color = vec4f(input.colour.rgb, 1.0);
    let albedo_uv = uv.xy * wd.v[0].xy;
    let albedo_uv2 = uv.zw * wd.v[0].zw;
    let normal_uv = uv.xy * wd.v[1].xy;
    let specular_uv = uv.xy * wd.v[1].zw;
    let diffuse_occlusion = mix(1.0, color.r, wd.v[4].w);
    let diffuse_blend_factor = color.g;
    let ambient_occlusion = color.a;

    // Sampled up front: WGSL samples only where control flow is uniform.
    var diffuse_texture = textureSample(wd_t0, wd_sampler, albedo_uv);
    var diffuse_texture2 = textureSample(wd_t1, wd_sampler, albedo_uv2);
    let normal_sample = wd_uncompress_normal_map(textureSample(wd_t2, wd_sampler, normal_uv));
    let specular_sample = textureSample(wd_t3, wd_sampler, specular_uv);

    diffuse_texture = vec4f(diffuse_texture.rgb * wd.v[3].rgb, diffuse_texture.a);

    var albedo = diffuse_texture.rgb;
    if (diffuse_map2) {
        diffuse_texture2 = vec4f(diffuse_texture2.rgb * wd.v[4].rgb, diffuse_texture2.a);
        albedo = mix(diffuse_texture.rgb, diffuse_texture2.rgb, diffuse_blend_factor);
    }

    albedo *= diffuse_occlusion;

    let vertex_normal = normalize(input.normal);
    var normal = vertex_normal;
    if (normal_map) {
        normal = wd_tangent_to_world(input, normal_sample);
    }

    var specular_mask = 1.0;
    var glossiness = log2(wd.v[2].x) / 13.0;
    if (specular_map) {
        specular_mask = specular_sample.g;

        let gloss_max = wd.v[2].z;
        let gloss_min = wd.v[2].w;
        let gloss_range = gloss_max - gloss_min;
        glossiness = gloss_min + specular_sample.r * gloss_range;
    }

    var g = wd_gbuffer();
    g.albedo = albedo;
    g.ambient_occlusion = ambient_occlusion;
    g.normal = normal;
    g.specular_mask = specular_mask;
    // The G-buffer's 8-bit target keeps it between zero and one.
    g.glossiness = saturate(glossiness);
    g.reflectance = wd.v[3].w;
    return g;
}

fn wd_shade(input: WdVaryings, front: bool) -> vec4f {
    let g = wd_realtreedrivertrunk_gbuffer(input);
    return wd_output(wd_deferred_light(g, input.relative), 1.0);
}
