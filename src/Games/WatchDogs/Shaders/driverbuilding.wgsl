// Watch Dogs' DriverBuilding: the G-buffer pass of meta\mesh_driverbuilding.fx for a single model drawn with
// its own material (no INSTANCING, so neither IS_BUILDING nor IS_LOW_RES_BUILDING), ported line for line, with its
// variations as flags rather than defines (Rendering/WatchDogs/DriverBuilding.cs says which), then the deferred lighting
// (common.wgsl). Left out: the building tool's instancing and batches (facade morphing and its UV offset, rounded
// corners, the per-facade grunge projection and random value), the
// weather (it's dry: the wet specular power, reflectance and diffuse multiplier and the raindrop ripples), relief mapping's
// parallax offset (its normal texture is still read as the RGB one relief mapping uses), the custom cube reflection
// (ReflectionType 2: the deferred reflection stands in for the cube), the EMISSIVE_MESH_LIGHTS pass (its colours are mesh
// light modifiers set at run time), the paraboloid reflection, grid shading and debug passes. Put after
// common.wgsl.
//
// Constants (wd.v): 0 DiffuseUVTiling1, 1 DiffuseUVTiling2, 2 NormalUVTiling1, 3 SpecularUVTiling1, 4 AlphaUVTiling1,
// 5 SpecularPower (power, a second one, both over 8192), 6 Reflectance (value, then the range MaskBlueChannelMode remaps
// to), 7 DiffuseColor1 and InvertMaskForColorize, 8 DiffuseColor2 and GrungeOpacity (stored as one less it),
// 9 Diffuse2Color1 and the alpha test's reference, 10 GrungeTiling and NormalIntensity, 11 MaskRedChannelMode,
// MaskBlueChannelMode and the colorize mode (-1 none, 0 by the diffuse's alpha, 1 by the mask's green), 12 NORMALMAP,
// SPECULARMAP, DIFFUSETEXTURE2, ALPHAMAP, 13 ALPHA_TEST, SWAP_SPECULAR_GLOSS_AND_OCCLUSION, GRUNGETEXTURE (applied:
// with SPECULARMAP), MATCAP, 14 RELIEF_MAPPING and GBUFFER_BLENDED.
// Textures: t0 DiffuseTexture1, t1 DiffuseTexture2, t2 NormalTexture1, t3 SpecularTexture1 (the mask), t4 AlphaTexture1,
// t5 GrungeTexture.

fn wd_driverbuilding_gbuffer(input: WdVaryings, front: bool) -> WdGBuffer {
    let normal_map = on(wd.v[12].x);
    let specular_map = on(wd.v[12].y);
    let has_diffuse_texture2 = on(wd.v[12].z);
    let alpha_map = on(wd.v[12].w);
    let swap = on(wd.v[13].y);
    let apply_grunge_texture = on(wd.v[13].z);
    let matcap = on(wd.v[13].w);
    let relief_mapping = on(wd.v[14].x);
    let gbuffer_blended = on(wd.v[14].y);
    let modes = wd.v[11];

    // The vertex stage's coordinates; off a facade instance there's no morph, so no UVoffset.
    let albedo_uv = switch_group_and_tiling(input.uvs, wd.v[0]);
    let albedo_uv2_tiled = switch_group_and_tiling(input.uvs, wd.v[1]);
    let normal_uv = switch_group_and_tiling(input.uvs, wd.v[2]);
    let specular_uv = switch_group_and_tiling(input.uvs, wd.v[3]);
    let alpha_uv = switch_group_and_tiling(input.uvs, wd.v[4]);
    // Not a building tool facade: the grunge by the albedo's coordinates.
    let grunge_uv = albedo_uv * wd.v[10].xy;

    // Sampled up front: WGSL samples only where control flow is uniform.
    var mask = textureSample(wd_t3, wd_sampler, specular_uv);
    let normal_sample = textureSample(wd_t2, wd_sampler, normal_uv);
    var diffuse_texture = textureSample(wd_t0, wd_sampler, albedo_uv);
    let grunge_texture = textureSample(wd_t5, wd_sampler, grunge_uv);
    let alpha_sample = textureSample(wd_t4, wd_sampler, alpha_uv);

    let camera_to_vertex = -wd_to_camera(input.relative);

    // A dry day (wetnessValue 0): SpecularPower and Reflectance as they are, the diffuse unscaled.
    let final_specular_power = wd.v[5];
    let final_reflectance = wd.v[6].xyz;
    let diffuse_multiplier = 1.0;

    if (specular_map && swap) {
        mask = mask.agbr;
    }

    // Normal, turned to face the eye on a back face.
    var vertex_normal = normalize(input.normal);
    var normal: vec3f;
    if (normal_map) {
        var normal_ts = wd_uncompress_normal_map(normal_sample);
        if (relief_mapping) {
            // A relief map's texture holds the normal in RGB (the height in alpha).
            normal_ts = normal_sample.rgb * 2.0 - 1.0;
        }
        // NORMALINTENSITY
        normal_ts = vec3f(normal_ts.xy * wd.v[10].z, normal_ts.z);
        normal = wd_tangent_to_world(input, normal_ts);
        if (!front) {
            normal = -normal;
            vertex_normal = -vertex_normal;
        }
    } else {
        if (!front) {
            vertex_normal = -vertex_normal;
        }
        normal = vertex_normal;
    }

    var specular_mask = 1.0;
    var glossiness = log2(final_specular_power.x) / 13.0;
    if (specular_map) {
        specular_mask = mask.a;
        if (modes.x > 0.5) {
            let gloss_max = final_specular_power.z;
            let gloss_min = final_specular_power.w;
            let gloss_range = gloss_max - gloss_min;
            glossiness = gloss_min + mask.r * gloss_range;
        }
    }

    let primary_colour = select(wd.v[7].rgb, input.building_tint.rgb, input.building_tint.w > 0.5);
    // Colorize: from DiffuseColor2 towards DiffuseColor1 by the diffuse's alpha or the mask's green.
    if (modes.z > -0.5) {
        var colorize_mask = diffuse_texture.a;
        if (modes.z > 0.5) {
            colorize_mask = mask.g;
        }
        colorize_mask = abs(wd.v[7].w - colorize_mask);
        let color = mix(wd.v[8].rgb, primary_colour, colorize_mask);
        diffuse_texture = vec4f(diffuse_texture.rgb * color, diffuse_texture.a);
    } else {
        diffuse_texture = vec4f(diffuse_texture.rgb * primary_colour, diffuse_texture.a);
    }

    // The matcap's coordinates, from the normal as the eye sees it.
    var albedo_uv2 = albedo_uv2_tiled;
    if (matcap) {
        let incident_vec = -camera_to_vertex;
        var up_vec = scene.up.xyz;
        let right_vec = cross(up_vec, incident_vec);
        up_vec = cross(incident_vec, right_vec);
        albedo_uv2 = vec2f(dot(right_vec, normal), -dot(up_vec, normal)) * 0.5 + 0.5;
    }
    // E3 HARDCODED SUPPORT FOR 256x256 MATCAP TEXTURES (ie: 9 mips)
    let diffuse_texture2 = select(textureSample(wd_t1, wd_sampler, albedo_uv2),
        textureSampleLevel(wd_t1, wd_sampler, albedo_uv2, final_specular_power.z * -9.0 + 9.0), matcap)
        * vec4f(wd.v[9].rgb, 1.0);

    if (alpha_map) {
        diffuse_texture.a = alpha_sample.g;
    }

    var albedo = diffuse_texture.rgb;
    if (has_diffuse_texture2 && specular_map && !matcap) {
        albedo = mix(diffuse_texture.rgb, diffuse_texture2.rgb, mask.g);
    } else if (has_diffuse_texture2 && matcap) {
        let ndotv = saturate(dot(normal, camera_to_vertex));
        var reflection_fresnel = pow(saturate(1.0 - ndotv), 5.0);
        reflection_fresnel *= max(final_specular_power.z, final_reflectance.x) - final_reflectance.x;
        reflection_fresnel += final_reflectance.x;
        var matcap_intensity = specular_mask * saturate(reflection_fresnel);
        // Mask reflection by gloss (not PBR per say, per easier to control)
        matcap_intensity *= final_specular_power.z;
        albedo = saturate(diffuse_texture.rgb + diffuse_texture2.rgb * matcap_intensity);
    }

    // MUL blending mode: the grunge multiplies in where the mask's green and its opacity leave room.
    if (apply_grunge_texture) {
        let grunge_opacity = wd.v[8].w;
        albedo = mix(albedo * grunge_texture.rgb, albedo, saturate(mask.g + grunge_opacity));
    }

    albedo *= diffuse_multiplier;

    var g = wd_gbuffer();
    g.albedo = albedo;
    g.alpha = diffuse_texture.a;
    g.specular_mask = specular_mask;
    g.glossiness = glossiness;
    g.reflectance = final_reflectance.x;
    if (specular_map && modes.y > 0.5) {
        let reflectance_max = final_reflectance.z;
        let reflectance_min = final_reflectance.y;
        let reflectance_range = reflectance_max - reflectance_min;
        g.reflectance = reflectance_min + mask.b * reflectance_range;
    }
    g.normal = normalize(normal);
    // A decal leaves the occlusion under it (here none); otherwise the vertex's.
    g.ambient_occlusion = select(input.colour.a, 1.0, gbuffer_blended);
    // The matcap bakes its reflection into the albedo.
    g.deferred_reflection = !matcap;
    return g;
}

fn wd_shade(input: WdVaryings, front: bool) -> vec4f {
    let g = wd_driverbuilding_gbuffer(input, front);
    // ConvertToGBufferRaw's clip(alphaTest - ALPHA_REF_VALUE).
    if (on(wd.v[13].x) && g.alpha < wd.v[9].w) {
        discard;
    }
    // A decal's blend factor: its alpha by the vertex's (GBUFFER_BLENDED).
    return wd_output(wd_deferred_light(g, input.relative), g.alpha * input.colour.a);
}
