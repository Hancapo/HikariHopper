// Watch Dogs' RealTreeDriverTrunk: the G-buffer pass of meta\realtree_drivertrunk.fx, ported line for line,
// with its variations as flags rather than defines (Rendering/WatchDogs/RealTreeDriverTrunk.cs says which), then the
// deferred lighting (common.hlsl). The game builds a trunk from RealTree's compressed branch nodes
// (realtreedecompression.inc.fx, RealtreeTrunk.inc.fx's GetRealtreeTransform: each node's position, radius and axis swept
// round its stencil, LOD morphing, the per-tree size variation); here it is drawn in its rest pose from the model's own
// vertices, their normal, tangent and binormal as the frame. GetRealtreeTransform's outputs come from those vertices:
// uv.xy the first UV set and uv.zw the second, and its colour from the vertex colour, red the diffuse occlusion
// (TxtBlendAndOcclusion.y) and green the second texture's blend (TxtBlendAndOcclusion.x), its alpha one as the game's
// trunk colour has it. The wind animation (VEGETATION_ANIM, VEGETATION_ANIM_TRUNK_TEXTURE), the caps' variation (CAPS:
// an engine branch, not the material's), instancing, the burnt texture (declared, never read) and the debug outputs are
// left out. Put after common.hlsl.
//
// Constants (wd.v): 0 DiffuseTiling1 and DiffuseTiling2, 1 NormalTiling1 and SpecularTiling1, 2 SpecularPower (power,
// a second one, both over 8192), 3 DiffuseColor1 and Reflectance, 4 DiffuseColor2 and OcclusionIntensity, 5 NORMALMAP,
// SPECULARMAP, DIFFUSEMAP2.
// Textures: t0 DiffuseTexture1, t1 DiffuseTexture2, t2 NormalTexture1, t3 SpecularTexture1 (red the gloss, green the
// specular occlusion).

WdGBuffer wd_realtreedrivertrunk_gbuffer(WdVaryings input)
{
    bool normal_map = on(wd.v[5].x);
    bool specular_map = on(wd.v[5].y);
    bool diffuse_map2 = on(wd.v[5].z);

    // What the vertex stage passes on, GetRealtreeTransform's uv and colour from the model's vertices.
    float4 uv = input.uvs;
    float4 color = float4(input.colour.rgb, 1.0);
    float2 albedo_uv = uv.xy * wd.v[0].xy;
    float2 albedo_uv2 = uv.zw * wd.v[0].zw;
    float2 normal_uv = uv.xy * wd.v[1].xy;
    float2 specular_uv = uv.xy * wd.v[1].zw;
    float diffuse_occlusion = lerp(1.0, color.r, wd.v[4].w);
    float diffuse_blend_factor = color.g;
    float ambient_occlusion = color.a;

    // Sample before branching so the texture gradients are defined.
    float4 diffuse_texture = wd_t0.Sample(wd_sampler, albedo_uv);
    float4 diffuse_texture2 = wd_t1.Sample(wd_sampler, albedo_uv2);
    float3 normal_sample = wd_uncompress_normal_map(wd_t2.Sample(wd_sampler, normal_uv));
    float4 specular_sample = wd_t3.Sample(wd_sampler, specular_uv);

    diffuse_texture = float4(diffuse_texture.rgb * wd.v[3].rgb, diffuse_texture.a);

    float3 albedo = diffuse_texture.rgb;
    if (diffuse_map2) {
        diffuse_texture2 = float4(diffuse_texture2.rgb * wd.v[4].rgb, diffuse_texture2.a);
        albedo = lerp(diffuse_texture.rgb, diffuse_texture2.rgb, diffuse_blend_factor);
    }

    albedo *= diffuse_occlusion;

    float3 vertex_normal = normalize(input.normal);
    float3 normal = vertex_normal;
    if (normal_map) {
        normal = wd_tangent_to_world(input, normal_sample);
    }

    float specular_mask = 1.0;
    float glossiness = log2(wd.v[2].x) / 13.0;
    if (specular_map) {
        specular_mask = specular_sample.g;

        float gloss_max = wd.v[2].z;
        float gloss_min = wd.v[2].w;
        float gloss_range = gloss_max - gloss_min;
        glossiness = gloss_min + specular_sample.r * gloss_range;
    }

    WdGBuffer g = wd_gbuffer();
    g.albedo = albedo;
    g.ambient_occlusion = ambient_occlusion;
    g.normal = normal;
    g.specular_mask = specular_mask;
    // The G-buffer's 8-bit target keeps it between zero and one.
    g.glossiness = saturate(glossiness);
    g.reflectance = wd.v[3].w;
    return g;
}

float4 wd_shade(WdVaryings input, bool front)
{
    WdGBuffer g = wd_realtreedrivertrunk_gbuffer(input);
    return wd_output(wd_deferred_light(g, input.relative), 1.0);
}
