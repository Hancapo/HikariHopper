// Watch Dogs' DriverHair: the G-buffer pass of meta\mesh_driverhair.fx, the pass hair is drawn with, ported
// line for line, with its variations as flags rather than defines (Rendering/WatchDogs/DriverHair.cs says which), then
// the deferred lighting (common.wgsl) as hair's (isHair: the half-Lambert wrap and its sharpening). The
// program's other passes are left out: its forward specular (FORWARD_LIGHTING, the anisotropic Scheuermann highlights
// shifted by SpecularShiftTexture and added over the hair when UseAnisoSpecular is on, which then takes the G-buffer's
// specular away) and the screen-space hair filtering mask (DEFERRED_FX_MASK, which needs the screen's buffers). The
// weather is dry (the Wet* values are left out), and the animation, skinning and debug outputs are left out too. Put
// after common.wgsl.
//
// Constants (wd.v): 0 DiffuseUVTiling1, 1 SpecularUVTiling1, 2 NormalUVTiling1, 3 AlphaUVTiling1, 4 SpecularPower
// (power, a second one, both over 8192), 5 DiffuseColor1 and NormalIntensity, 6 DiffuseColor2 and Reflectance,
// 7 UseAnisoSpecular (on, and one less it) and AlphaTestValue (the alpha test's reference), 8 NORMALMAP, SPECULARMAP,
// ALPHAMAP, ALPHA_TEST, 9 COLORMASK, DIFFUSECOLOR_OVERLAY.
// Textures: t0 DiffuseTexture1, t1 SpecularTexture1 (the mask), t2 NormalTexture1, t3 AlphaTexture1.

// Photoshop overlay blending
fn wd_driverhair_color_blend_overlay(base_color: vec3f, blend_color: vec3f) -> vec3f {
    let overlay1 = 1.0 - (1.0 - 2.0 * (base_color - 0.5)) * (1.0 - blend_color);
    let overlay2 = (2.0 * base_color) * blend_color;
    return mix(overlay1, overlay2, step(base_color, vec3f(0.5)));
}

fn wd_driverhair_gbuffer(input: WdVaryings) -> WdGBuffer {
    let normal_map = on(wd.v[8].x);
    let specular_map = on(wd.v[8].y);
    let alpha_map = on(wd.v[8].z);
    let colour_mask = on(wd.v[9].x);
    let diffuse_color_overlay = on(wd.v[9].y);

    let albedo_uv = switch_group_and_tiling(input.uvs, wd.v[0]);
    let specular_uv = switch_group_and_tiling(input.uvs, wd.v[1]);
    let normal_uv = switch_group_and_tiling(input.uvs, wd.v[2]);
    let alpha_uv = switch_group_and_tiling(input.uvs, wd.v[3]);

    // Sampled up front: WGSL samples only where control flow is uniform.
    var diffuse_texture = textureSample(wd_t0, wd_sampler, albedo_uv).rgb;
    let mask = textureSample(wd_t1, wd_sampler, specular_uv).rgb;
    let normal_sample = wd_uncompress_normal_map(textureSample(wd_t2, wd_sampler, normal_uv));
    let alpha_sample = textureSample(wd_t3, wd_sampler, alpha_uv);

    // Don't flip normal if two-sided because hair is translucent.
    // Flipping the normal darkens the underside of hair strands.
    let vertex_normal = normalize(input.normal);
    var normal = vertex_normal;
    if (normal_map) {
        let normal_ts = vec3f(normal_sample.xy * wd.v[5].w, normal_sample.z);
        normal = wd_tangent_to_world(input, normal_ts);
    }

    // The colour, towards DiffuseColor2 by the vertex's red (the colour mask).
    var diffuse_color = wd.v[5].rgb;
    if (colour_mask) {
        diffuse_color = mix(wd.v[5].rgb, wd.v[6].rgb, input.colour.r);
    }

    if (diffuse_color_overlay) {
        diffuse_texture = wd_driverhair_color_blend_overlay(diffuse_texture, diffuse_color);
    } else {
        diffuse_texture *= diffuse_color;
    }

    // A dry day: SpecularPower and Reflectance as they are, the diffuse unscaled (diffuseMultiplier one).
    let final_specular_power = wd.v[4];
    let final_reflectance = wd.v[6].w;

    // With a mask the game scales the power itself by its green, which the G-buffer's 8-bit target clamps (its gloss
    // range goes unused here).
    var glossiness = final_specular_power.x;
    var opacity_value = 1.0;
    var specular_mask = 1.0;
    if (specular_map) {
        glossiness *= mask.g;
        opacity_value = mask.b;
        specular_mask = mask.r;
    } else {
        glossiness = log2(final_specular_power.x) / 13.0;
    }

    if (alpha_map) {
        opacity_value = alpha_sample.g;
    }

    var g = wd_gbuffer();
    g.is_hair = true;
    // The alpha test's value.
    g.alpha = opacity_value;
    g.albedo = diffuse_texture;
    g.ambient_occlusion = input.colour.a;
    g.normal = normalize(normal);
    // No G-buffer specular when the forward pass draws the anisotropic one (UseAnisoSpecular.y is one less its x).
    g.specular_mask = specular_mask * wd.v[7].y;
    g.glossiness = saturate(glossiness);
    g.reflectance = final_reflectance;
    return g;
}

fn wd_shade(input: WdVaryings, front: bool) -> vec4f {
    let g = wd_driverhair_gbuffer(input);
    // ConvertToGBufferRaw's clip(alphaTest - ALPHA_REF_VALUE), the reference being the material's AlphaTestValue.
    if (on(wd.v[8].w) && g.alpha < wd.v[7].z) {
        discard;
    }
    return wd_output(wd_deferred_light(g, input.relative), 1.0);
}
