// Watch Dogs' RealTreeDriverLeaf: the G-buffer pass of meta\realtree_driverleaf.fx (PER_LEAF_SPHERICAL_NORMAL,
// ALPHA_TEST, on PC the random albedo always), ported line for line, with its variations as flags rather than defines
// (Rendering/WatchDogs/RealTreeDriverLeaf.cs says which), then the deferred lighting (common.wgsl).
//
// The game builds each leaf from RealTree's leaf vertex (SLeafVertex: the leaf's centre, the corner's direction and
// distance from it, its facing parameters and diagonal factors, its colour, set in code per tree with DensityBoundingSphere,
// LeavesEquations and LeavesMorphFact) as a card turned towards the camera, scaled by distance. None of that is in the
// model's vertices (WdVaryings has their position, normal, frame, UVs and colour), so the leaves are drawn in their rest
// pose as the model's cards, and what the program takes from the leaf vertex stands in as follows:
// - the per-leaf spherical normal (the corner pushed onto a sphere round the leaf's centre, seen from the camera) by the
//   direction to the camera, which it is at the leaf's centre;
// - the spherised normal's DensityBoundingSphere centre by the model's centre (the scene's origin, which positions are
//   relative to);
// - the occlusion (DensityBoundingSphere's radius, the corner's ctrToVertexDir.z, the colour's green) by none;
// - the tree's world position (its colour and tree variations) and the leaf's centre (frac(leafCenterWS.x), the per-leaf
//   diversity's frac(Position.xy)) by the origin: the first colour of a set, the diversity its neutral zero;
// - the leaf's variation (color.b, which half of the albedo it reads) by the vertex colour's blue; params.zw by the first
//   UV set.
// The wind animation (VEGETATION_ANIM, VEGETATION_ANIM_LEAF, VEGETATION_ANIM_TRUNK_TEXTURE), the curved horizon, the
// distance scaling, instancing and the debug outputs are left out. Put after common.wgsl.
//
// Constants (wd.v): 0-10 DiffuseColors, 11-21 DiffuseColors2, 22 SpecularPower (power, a second one, both over 8192),
// 23 Reflectance, UseTwoColorSets and OcclusionIntensity (occlusion, translucency), 24 MASK_TEXTURE, PER_LEAF_DIVERSITY
// and the alpha test's reference.
// Textures: t0 DiffuseTexture1, t1 MaskTexture (red the gloss, green the colour exclusion, blue and alpha the normal's
// top-down offset).

fn wd_realtreedriverleaf_gbuffer(input: WdVaryings) -> WdGBuffer {
    let mask_texture = on(wd.v[24].x);
    let per_leaf_diversity = on(wd.v[24].y);

    // ----- The vertex stage, from what the model's vertices have -----------------------------------------------------
    // worldMatrix[3], the tree's position (set in code): the origin.
    let tree_position = vec3f(0.0);
    let color_variation = fract(tree_position.x * tree_position.y + tree_position.z + tree_position.x);
    // frac(leafCenterWS.x): the leaf's centre isn't in the model.
    let leaf_color_variation = 0.0;
    let tree_variation = fract(color_variation + tree_position.y);
    let leaf_variation = input.colour.b;

    // Compute leaf-local spherical normal: towards the camera, as it is at the leaf's centre.
    var normal_ws = wd_to_camera(input.relative);

    // vertexLocalPosition - DensityBoundingSphere.xyz, the sphere's centre the model's.
    let vertex_to_bounding_sphere = input.relative;
    var normal_spherized_ws = select(vec3f(0.0, 0.0, 1.0), normalize(vertex_to_bounding_sphere),
        dot(vertex_to_bounding_sphere, vertex_to_bounding_sphere) > 1e-8);
    normal_spherized_ws.z = normal_spherized_ws.z * 0.6 + 0.4;
    normal_ws += normal_spherized_ws;
    normal_ws = normalize(normal_ws);

    // lerp(1, globalTreeOcclusion, OcclusionIntensity.x): its terms are the leaf vertex's and the tree's.
    let occlusion = 1.0;

    let color_index = clamp(i32(floor(color_variation * 11.0)), 0, 10);
    var leaf_color = wd.v[color_index].xyz;
    if (wd.v[23].y + leaf_color_variation > 1.5) {
        leaf_color = wd.v[11 + color_index].xyz;
    }

    // (divCoef * divCoef + (1 - divCoef) * (1 - divCoef)) - 0.5 of the leaf's centre: its neutral zero.
    let diversity = vec2f(0.0);

    // RANDOM_LEAF_ALBEDO, always on PC: half the leaves read the texture's second half.
    var albedo_uv = input.uvs.xy;
    albedo_uv.y += select(0.0, 0.5, fract(tree_variation * 2.0 + leaf_variation - 1.0) > 0.5);

    // ----- The pixel stage ---------------------------------------------------------------------------------------------
    // Sampled up front: WGSL samples only where control flow is uniform.
    let diffuse_texture = textureSample(wd_t0, wd_sampler, albedo_uv);
    var mask = vec4f(0.0, 1.0, 0.0, 0.0);
    let mask_sample = textureSample(wd_t1, wd_sampler, albedo_uv);

    var normal = normal_ws;

    var albedo = diffuse_texture.rgb;

    var color_exclusion = 1.0;
    if (mask_texture) {
        mask = mask_sample;

        // Applying normal map top down
        let normal_offset_x = mask.b * 2.0 - 1.0;
        let normal_offset_y = mask.a * 2.0 - 1.0;
        let normal_top_down_offset = vec3f(normal_offset_x, normal_offset_y, 0.0);
        normal = normalize(normal + normal_top_down_offset);

        color_exclusion = mask.g;
        albedo *= mix(vec3f(1.0), leaf_color, color_exclusion);
    } else {
        albedo *= leaf_color;
    }

    // The diversity also bends vertexNormal by saturate(alpha - 0.2) and PerLeafDiversityIntensity; the lighting
    // doesn't read it (it's the G-buffer's vertexNormalXZ).
    if (per_leaf_diversity) {
        albedo *= 1.0 + diversity.y;
    }

    var glossiness = wd.v[22].x;
    let specular_mask = 1.0;
    if (mask_texture) {
        let gloss_max = wd.v[22].z;
        let gloss_min = wd.v[22].w;
        let gloss_range = gloss_max - gloss_min;
        glossiness = exp2(13.0 * (gloss_min + mask.r * gloss_range));
    }
    if (per_leaf_diversity) {
        glossiness = glossiness * (0.5 + diversity.y);
    }
    glossiness = log2(glossiness) / 13.0;

    var g = wd_gbuffer();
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

fn wd_shade(input: WdVaryings, front: bool) -> vec4f {
    let g = wd_realtreedriverleaf_gbuffer(input);
    // ConvertToGBufferRaw's clip(alphaTest - ALPHA_REF_VALUE).
    if (g.alpha < wd.v[24].z) {
        discard;
    }
    return wd_output(wd_deferred_light(g, input.relative), 1.0);
}
