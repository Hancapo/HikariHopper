// Watch Dogs' DriverCloth: the G-buffer pass of meta\mesh_drivercloth.fx, ported line for line, with its
// variations as flags rather than defines (Rendering/WatchDogs/DriverCloth.cs says which), then the deferred lighting
// (common.wgsl). The weather is dry: wetness (LocalWetness, the Wet* values) is left out, as are the dynamic
// cloth wrinkles (CLOTH_DYNAMIC_WRINKLES: their maps are made at run time), the wind animation, skinning, the avatar
// overrides (AVATAR_COLOR_OVERRIDES, AVATAR_DIFFUSE2_OVERRIDE and its inverted mask, set in code) and the debug outputs.
// Put after common.wgsl.
//
// Constants (wd.v): 0 DiffuseUVTiling1, 1 DiffuseUVTiling2, 2 NormalUVTiling1, 3 NormalUVTiling2, 4 SpecularUVTiling1,
// 5 SpecularPower (power, a second one, both over 8192), 6 DiffuseColor1 and NormalIntensity, 7 DiffuseColor2 and
// NormalIntensity2, 8 RimlightColor and Reflectance, 9 DiffuseOffset2, RimlightPower and the alpha test's reference,
// 10 NormalOffset2 and MaskGreenChannelMode (0 colorize by the mask's green, 1 the green is the reflectance), 11 NORMALMAP,
// NORMALMAP2, DIFFUSE2, MULTIPLY_DIFFUSETEXTURES, 12 NEUTRAL_MIDDLE_COLOR, ALPHA_TEST, InvertDiffuseTexture2MaskIntensity,
// SwapDiffuse2UVs.
// Textures: t0 DiffuseTexture1, t1 DiffuseTexture2, t2 NormalTexture1, t3 NormalTexture2, t4 SpecularTexture1 (the mask).

fn wd_drivercloth_gbuffer(input: WdVaryings, front: bool) -> WdGBuffer {
    let normal_map = on(wd.v[11].x);
    let normal_map2 = on(wd.v[11].y);
    let diffuse2 = on(wd.v[11].z);
    let multiply_diffuse_textures = on(wd.v[11].w);
    let neutral_middle_color = on(wd.v[12].x);
    let invert_diffuse_texture2_mask = on(wd.v[12].z);
    let swap_diffuse2_uvs = on(wd.v[12].w);
    let mask_green_channel_mode = wd.v[10].z;

    let albedo_uv = switch_group_and_tiling(input.uvs, wd.v[0]);
    let albedo_uv2 = switch_group_and_tiling(input.uvs, wd.v[1]) + wd.v[9].xy;
    let normal_uv = switch_group_and_tiling(input.uvs, wd.v[2]);
    let normal_uv2 = switch_group_and_tiling(input.uvs, wd.v[3]) + wd.v[10].xy;
    let specular_uv = switch_group_and_tiling(input.uvs, wd.v[4]);

    // A dry day: SpecularPower and Reflectance as they are, the diffuse unscaled (diffuseMultiplier one).
    let final_specular_power = wd.v[5];
    let final_reflectance = wd.v[8].w;

    // Sampled up front: WGSL samples only where control flow is uniform.
    let diffuse_texture = textureSample(wd_t0, wd_sampler, albedo_uv);
    let mask_texture = textureSample(wd_t4, wd_sampler, specular_uv);
    let diffuse_texture2_uv = select(albedo_uv2, albedo_uv2.yx, swap_diffuse2_uvs);
    let diffuse_texture2 = textureSample(wd_t1, wd_sampler, diffuse_texture2_uv);
    let normal_sample = wd_uncompress_normal_map(textureSample(wd_t2, wd_sampler, normal_uv));
    let normal_ts2 = textureSample(wd_t3, wd_sampler, normal_uv2).xyz;

    var diffuse_texture_comp = diffuse_texture.rgb;
    if (diffuse2) {
        var comp: vec3f;
        if (multiply_diffuse_textures) {
            comp = diffuse_texture.rgb * diffuse_texture2.rgb;
        } else {
            // Photoshop's overlay.
            let overlay1 = 1.0 - (1.0 - 2.0 * (diffuse_texture.rgb - 0.5)) * (1.0 - diffuse_texture2.rgb);
            let overlay2 = (2.0 * diffuse_texture.rgb) * diffuse_texture2.rgb;
            comp = mix(overlay1, overlay2, step(diffuse_texture.rgb, vec3f(0.5)));
        }

        var coef_lerp_mask = select(mask_texture.b, 1.0 - mask_texture.b, invert_diffuse_texture2_mask);
        // neutral value, requested by the character artists
        if (abs(coef_lerp_mask - 0.5) < 0.02) {
            coef_lerp_mask = 0.0;
        }
        diffuse_texture_comp = mix(diffuse_texture.rgb, comp, coef_lerp_mask);
    }

    let diffuse_color1 = wd.v[6].rgb;
    let diffuse_color2 = wd.v[7].rgb;
    var diffuse_color: vec3f;
    if (mask_green_channel_mode < 0.5) {
        if (neutral_middle_color) {
            // White at the mask's middle grey, DiffuseColor1 below it and DiffuseColor2 above.
            if (mask_texture.g < 0.5) {
                diffuse_color = mix(diffuse_color1, vec3f(1.0), mask_texture.g * 2.0);
            } else {
                diffuse_color = mix(vec3f(1.0), diffuse_color2, mask_texture.g * 2.0 - 1.0);
            }
        } else {
            diffuse_color = mix(diffuse_color1, diffuse_color2, mask_texture.g);
        }
    } else {
        diffuse_color = diffuse_color1;
    }

    var albedo = diffuse_texture_comp * diffuse_color;

    // Normal, turned to face the eye on a back face; the second normal map adds its detail by the vertex's green.
    var vertex_normal = normalize(input.normal);
    var normal: vec3f;
    if (normal_map) {
        var normal_ts = normalize(vec3f(normal_sample.xy * wd.v[6].w, normal_sample.z));
        if (normal_map2) {
            normal_ts = normalize(vec3f(normal_ts.xy + (normal_ts2.xy - 0.5) * input.colour.g * wd.v[7].w, normal_ts.z));
        }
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

    // The rim light, by the vertex's blue and its occlusion.
    var rimlight_coef = 1.0 - saturate(dot(wd_to_camera(input.relative), normal));
    rimlight_coef = pow(rimlight_coef, wd.v[9].z) * input.colour.b;
    albedo += rimlight_coef * wd.v[8].rgb * input.colour.a;

    let specular_mask = mask_texture.a;
    let gloss_max = final_specular_power.z;
    let gloss_min = final_specular_power.w;
    let gloss_range = gloss_max - gloss_min;
    let glossiness = gloss_min + mask_texture.r * gloss_range;

    var g = wd_gbuffer();
    // The alpha test's value.
    g.alpha = diffuse_texture.a;
    // The G-buffer's 8-bit target clamps what the rim light pushes past one.
    g.albedo = saturate(albedo);
    g.ambient_occlusion = input.colour.a;
    g.normal = normalize(normal);
    g.specular_mask = specular_mask;
    g.glossiness = glossiness;
    g.reflectance = select(mask_texture.g, final_reflectance, mask_green_channel_mode < 0.5);
    return g;
}

fn wd_shade(input: WdVaryings, front: bool) -> vec4f {
    let g = wd_drivercloth_gbuffer(input, front);
    // ConvertToGBufferRaw's clip(alphaTest - ALPHA_REF_VALUE).
    if (on(wd.v[12].y) && g.alpha < wd.v[9].w) {
        discard;
    }
    return wd_output(wd_deferred_light(g, input.relative), 1.0);
}
