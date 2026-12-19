// Watch Dogs' DriverGeneric: the G-buffer pass of meta\mesh_drivergeneric.fx, ported line for line, with
// its variations as flags rather than defines (Rendering/WatchDogs/DriverGeneric.cs says which), then the deferred
// lighting (common.wgsl). The weather is dry: wetness, rain ripples and the rain occluder are left out, as are
// relief mapping, the custom cube reflection and the vertex and crowd animations. Put after common.wgsl.
//
// Constants (wd.v): 0 DiffuseUVTiling1, 1 DiffuseUVTiling2, 2 NormalUVTiling1, 3 SpecularUVTiling1, 4 AlphaUVTiling1,
// 5 SpecularPower (power, a second one, both over 8192), 6 Reflectance (value, then the range MaskBlueChannelMode remaps
// to) and Translucency, 7 DiffuseColor1 and InvertMaskForColorize, 8 DiffuseColor2 and GrungeOpacity (stored as one less
// it), 9 Diffuse2Color1 and the alpha test's reference, 10 GrungeTiling and NormalIntensity, 11 MaskRedChannelMode,
// MaskBlueChannelMode, MaskAlphaChannelMode and the colorize mode (-1 none, 0 by the diffuse's alpha, 1 by the mask's
// green), 12 NORMALMAP, SPECULARMAP, DIFFUSETEXTURE2, ALPHAMAP, 13 ALPHA_TEST, SWAP_SPECULAR_GLOSS_AND_OCCLUSION,
// GRUNGETEXTURE, MATCAP, 14 ReflectionIntensity, 15 HalfLambert.
// Textures: t0 DiffuseTexture1, t1 DiffuseTexture2, t2 NormalTexture1, t3 SpecularTexture1 (the mask), t4 AlphaTexture1,
// t5 GrungeTexture.

fn wd_drivergeneric_gbuffer(input: WdVaryings, front: bool) -> WdGBuffer {
    let normal_map = on(wd.v[12].x);
    let specular_map = on(wd.v[12].y);
    let diffuse_texture2 = on(wd.v[12].z);
    let alpha_map = on(wd.v[12].w);
    let swap = on(wd.v[13].y);
    let grunge = on(wd.v[13].z);
    let matcap = on(wd.v[13].w);
    let modes = wd.v[11];

    let albedo_uv = switch_group_and_tiling(input.uvs, wd.v[0]);
    let albedo_uv2_tiled = switch_group_and_tiling(input.uvs, wd.v[1]);
    let normal_uv = switch_group_and_tiling(input.uvs, wd.v[2]);
    let specular_uv = switch_group_and_tiling(input.uvs, wd.v[3]);
    let alpha_uv = switch_group_and_tiling(input.uvs, wd.v[4]);

    // Sampled up front: WGSL samples only where control flow is uniform.
    var mask = textureSample(wd_t3, wd_sampler, specular_uv);
    let normal_sample = wd_uncompress_normal_map(textureSample(wd_t2, wd_sampler, normal_uv));
    var diffuse = textureSample(wd_t0, wd_sampler, albedo_uv);
    let grunge_sample = textureSample(wd_t5, wd_sampler, albedo_uv * wd.v[10].xy);
    let alpha_sample = textureSample(wd_t4, wd_sampler, alpha_uv);

    let camera_to_vertex = -wd_to_camera(input.relative);

    var mask_alpha = 1.0;
    if (specular_map) {
        if (swap) {
            mask = mask.agbr;
        }
        // MaskAlphaChannelMode 0: the alpha is the specular mask; otherwise the wetness mask, which a dry day ignores.
        if (modes.z < 0.5) {
            mask_alpha = mask.a;
        }
    }

    // Normal, turned to face the eye on a back face.
    var vertex_normal = normalize(input.normal);
    var normal: vec3f;
    if (normal_map) {
        let normal_ts = vec3f(normal_sample.xy * wd.v[10].z, normal_sample.z);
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

    // A dry day: SpecularPower and Reflectance as they are, the diffuse unscaled.
    let final_specular_power = wd.v[5];
    let final_reflectance = wd.v[6].xyz;

    var specular_mask = 1.0;
    var glossiness = log2(final_specular_power.x) / 13.0;
    if (specular_map) {
        specular_mask = mask_alpha;
        if (modes.x > 0.5) {
            let gloss_max = final_specular_power.z;
            let gloss_min = final_specular_power.w;
            glossiness = gloss_min + mask.r * (gloss_max - gloss_min);
        }
    }

    let primary_colour = select(wd.v[7].rgb, input.building_tint.rgb, input.building_tint.w > 0.5);
    // Colorize: towards DiffuseColor2 by the diffuse's alpha or the mask's green.
    if (modes.w > -0.5) {
        var colorize_mask = diffuse.a;
        if (modes.w > 0.5) {
            colorize_mask = mask.g;
        }
        colorize_mask = abs(wd.v[7].w - colorize_mask);
        diffuse = vec4f(diffuse.rgb * mix(wd.v[8].rgb, primary_colour, colorize_mask), diffuse.a);
    } else {
        diffuse = vec4f(diffuse.rgb * primary_colour, diffuse.a);
    }

    // The matcap's coordinates, from the normal as the eye sees it.
    var albedo_uv2 = albedo_uv2_tiled;
    if (matcap) {
        let incident = -camera_to_vertex;
        var up = scene.up.xyz;
        let right = cross(up, incident);
        up = cross(incident, right);
        albedo_uv2 = vec2f(dot(right, normal), -dot(up, normal)) * 0.5 + 0.5;
    }
    // The E3 matcaps are 256 square (nine mips): sharper the glossier.
    let diffuse2 = select(textureSample(wd_t1, wd_sampler, albedo_uv2),
        textureSampleLevel(wd_t1, wd_sampler, albedo_uv2, final_specular_power.z * -9.0 + 9.0), matcap)
        * vec4f(wd.v[9].rgb, 1.0);

    if (alpha_map) {
        diffuse.a = alpha_sample.g;
    }

    var albedo = diffuse.rgb;
    if (diffuse_texture2 && specular_map && !matcap) {
        albedo = mix(diffuse.rgb, diffuse2.rgb, mask.g);
    } else if (diffuse_texture2 && matcap) {
        let one_minus_ndotv = saturate(1.0 - dot(normal, camera_to_vertex));
        var reflection_fresnel = pow(one_minus_ndotv, 5.0);
        let max_spec_power_refl = max(final_specular_power.z, final_reflectance.x) - final_reflectance.x;
        reflection_fresnel = reflection_fresnel * max_spec_power_refl + final_reflectance.x;
        var matcap_intensity = specular_mask * saturate(reflection_fresnel) * final_specular_power.z;
        if (specular_map) {
            matcap_intensity *= mask.b;
        }
        albedo = saturate(diffuse.rgb + diffuse2.rgb * matcap_intensity);
    }

    // The grunge multiplies in where the mask's green and its opacity leave room.
    if (grunge) {
        albedo = mix(albedo * grunge_sample.rgb, albedo, saturate(mask.g + wd.v[8].w));
    }

    var g = wd_gbuffer();
    g.albedo = albedo;
    g.alpha = diffuse.a;
    g.specular_mask = specular_mask;
    g.glossiness = glossiness;
    g.reflectance = final_reflectance.x;
    if (specular_map && modes.y > 0.5) {
        g.reflectance = final_reflectance.y + mask.b * (final_reflectance.z - final_reflectance.y);
    }
    g.normal = normalize(normal);
    g.ambient_occlusion = input.colour.a;
    g.translucency = wd.v[6].w;
    g.half_lambert = on(wd.v[15].x);
    // The matcap bakes its reflection into the albedo.
    g.deferred_reflection = !matcap;
    return g;
}

fn wd_shade(input: WdVaryings, front: bool) -> vec4f {
    let g = wd_drivergeneric_gbuffer(input, front);
    // ConvertToGBufferRaw's clip(alphaTest - ALPHA_REF_VALUE).
    if (on(wd.v[13].x) && g.alpha < wd.v[9].w) {
        discard;
    }
    // A decal's blend factor: its alpha by the vertex's (GBUFFER_BLENDED).
    return wd_output(wd_deferred_light(g, input.relative), g.alpha * input.colour.a);
}
