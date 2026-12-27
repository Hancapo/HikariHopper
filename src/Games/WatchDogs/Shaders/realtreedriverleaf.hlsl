// RealTreeDriverLeaf. ReadTree passes each card's local centre in UV1.xy and UV2.y and the
// canopy's radial direction in the normal. The placement selects a colour from the tree palette.
// Leaf motion approximates wind without the game's trunk simulation or camera-facing morph.
//
// Constants (wd.v): 0-10 DiffuseColors, 11-21 DiffuseColors2, 22 SpecularPower (power, a second one, both over 8192),
// 23 Reflectance, UseTwoColorSets and OcclusionIntensity (occlusion, translucency), 24 MASK_TEXTURE, PER_LEAF_DIVERSITY
// and the alpha test's reference.
// Textures: t0 DiffuseTexture1, t1 MaskTexture (red the gloss, green the colour exclusion, blue and alpha the normal's
// top-down offset).

// All four corners follow the same gust. The smaller motion bends the card around its stored centre.
WdVertex wd_vertex(WdVertex stored)
{
    WdVertex vertex = stored;
    float3 centre = float3(stored.uv1, stored.uv2.y);
    float phase = dot(centre, float3(0.73, 0.51, 0.36));
    float t = wd_light.parameters.w;
    float gust = sin(1.7 * t + phase) + 0.5 * sin(3.1 * t + phase * 1.3);
    vertex.position += float3(0.025, 0.013, 0.0) * gust * saturate(centre.z * 0.4);
    vertex.position.z += dot(stored.position.xy - centre.xy, float2(0.09, 0.05)) * sin(t * 5.0 + phase);
    return vertex;
}

WdGBuffer wd_realtreedriverleaf_gbuffer(WdVaryings input)
{
    bool mask_texture = on(wd.v[24].x);
    bool per_leaf_diversity = on(wd.v[24].y);

    // ----- The vertex stage, from what the model's vertices have -----------------------------------------------------
    float3 tree_position = input.placement;
    float color_variation = frac(tree_position.x * tree_position.y + tree_position.z + tree_position.x);
    float leaf_color_variation = frac(tree_position.x + input.uvs.z);
    float tree_variation = frac(color_variation + tree_position.y);
    float leaf_variation = input.colour.b;

    // Compute leaf-local spherical normal: towards the camera, as it is at the leaf's centre.
    float3 normal_ws = wd_to_camera(input.relative);

    // ReadTree supplies the outward direction from the canopy centre in the normal attribute.
    float3 vertex_to_bounding_sphere = input.normal;
    float3 normal_spherized_ws = (dot(vertex_to_bounding_sphere, vertex_to_bounding_sphere) > 1e-8 ? normalize(vertex_to_bounding_sphere) : float3(0.0, 0.0, 1.0));
    normal_spherized_ws.z = normal_spherized_ws.z * 0.6 + 0.4;
    normal_ws += normal_spherized_ws;
    normal_ws = normalize(normal_ws);

    // lerp(1, globalTreeOcclusion, OcclusionIntensity.x): its terms are the leaf vertex's and the tree's.
    float occlusion = 1.0;

    int color_index = clamp(int(floor(color_variation * 11.0)), 0, 10);
    float3 leaf_color = wd.v[color_index].xyz;
    if (wd.v[23].y + leaf_color_variation > 1.5) {
        leaf_color = wd.v[11 + color_index].xyz;
    }

    float2 div = frac(input.uvs.zw);
    float2 diversity = div * div + (1.0 - div) * (1.0 - div) - 0.5;

    // RANDOM_LEAF_ALBEDO, always on PC: half the leaves read the texture's second half.
    float2 albedo_uv = input.uvs.xy;
    albedo_uv.y += (frac(tree_variation * 2.0 + leaf_variation - 1.0) > 0.5 ? 0.5 : 0.0);

    // ----- The pixel stage ---------------------------------------------------------------------------------------------
    // Sample before branching so the texture gradients are defined.
    float4 diffuse_texture = wd_t0.Sample(wd_sampler, albedo_uv);
    float4 mask = float4(0.0, 1.0, 0.0, 0.0);
    float4 mask_sample = wd_t1.Sample(wd_sampler, albedo_uv);

    float3 normal = normal_ws;

    float3 albedo = diffuse_texture.rgb;

    float color_exclusion = 1.0;
    if (mask_texture) {
        mask = mask_sample;

        // Applying normal map top down
        float normal_offset_x = mask.b * 2.0 - 1.0;
        float normal_offset_y = mask.a * 2.0 - 1.0;
        float3 normal_top_down_offset = float3(normal_offset_x, normal_offset_y, 0.0);
        normal = normalize(normal + normal_top_down_offset);

        color_exclusion = mask.g;
        albedo *= lerp((float3)1.0, leaf_color, color_exclusion);
    } else {
        albedo *= leaf_color;
    }

    // The diversity also bends vertexNormal by saturate(alpha - 0.2) and PerLeafDiversityIntensity; the lighting
    // doesn't read it (it's the G-buffer's vertexNormalXZ).
    if (per_leaf_diversity) {
        albedo *= 1.0 + diversity.y;
    }

    float glossiness = wd.v[22].x;
    float specular_mask = 1.0;
    if (mask_texture) {
        float gloss_max = wd.v[22].z;
        float gloss_min = wd.v[22].w;
        float gloss_range = gloss_max - gloss_min;
        glossiness = exp2(13.0 * (gloss_min + mask.r * gloss_range));
    }
    if (per_leaf_diversity) {
        glossiness = glossiness * (0.5 + diversity.y);
    }
    glossiness = log2(glossiness) / 13.0;

    WdGBuffer g = wd_gbuffer();
    g.alpha = diffuse_texture.a;
    g.albedo = albedo;
    g.ambient_occlusion = occlusion;
    g.normal = normal;
    // The G-buffer's 8-bit target keeps it between zero and one.
    g.glossiness = saturate(glossiness);
    g.specular_mask = specular_mask;
    g.reflectance = wd.v[23].x;
    g.translucency = wd.v[23].w;
    if (mask_texture) {
        g.translucency *= color_exclusion;
    }
    return g;
}

float4 wd_shade(WdVaryings input, bool front)
{
    WdGBuffer g = wd_realtreedriverleaf_gbuffer(input);
    // ConvertToGBufferRaw's clip(alphaTest - ALPHA_REF_VALUE).
    if (g.alpha < wd.v[24].z) {
        discard;
    }
    return wd_output(wd_deferred_light(g, input.relative), 1.0);
}
