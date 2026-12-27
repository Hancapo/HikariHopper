// Watch Dogs' DriverHair: the G-buffer pass of meta\mesh_driverhair.fx, the pass hair is drawn with, ported
// line for line, with its variations as flags rather than defines (Rendering/WatchDogs/DriverHair.cs says which), then
// the deferred lighting (common.hlsl) as hair's (isHair: the half-Lambert wrap and its sharpening). The
// program's other passes are left out: its forward specular (FORWARD_LIGHTING, the anisotropic Scheuermann highlights
// shifted by SpecularShiftTexture and added over the hair when UseAnisoSpecular is on, which then takes the G-buffer's
// specular away) and the screen-space hair filtering mask (DEFERRED_FX_MASK, which needs the screen's buffers). The
// weather is dry (the Wet* values are left out), and the animation, skinning and debug outputs are left out too. Put
// after common.hlsl.
//
// Constants (wd.v): 0 DiffuseUVTiling1, 1 SpecularUVTiling1, 2 NormalUVTiling1, 3 AlphaUVTiling1, 4 SpecularPower
// (power, a second one, both over 8192), 5 DiffuseColor1 and NormalIntensity, 6 DiffuseColor2 and Reflectance,
// 7 UseAnisoSpecular (on, and one less it) and AlphaTestValue (the alpha test's reference), 8 NORMALMAP, SPECULARMAP,
// ALPHAMAP, ALPHA_TEST, 9 COLORMASK, DIFFUSECOLOR_OVERLAY.
// Textures: t0 DiffuseTexture1, t1 SpecularTexture1 (the mask), t2 NormalTexture1, t3 AlphaTexture1.

// Photoshop overlay blending
float3 wd_driverhair_color_blend_overlay(float3 base_color, float3 blend_color)
{
    float3 overlay1 = 1.0 - (1.0 - 2.0 * (base_color - 0.5)) * (1.0 - blend_color);
    float3 overlay2 = (2.0 * base_color) * blend_color;
    return lerp(overlay1, overlay2, step(base_color, (float3)0.5));
}

WdGBuffer wd_driverhair_gbuffer(WdVaryings input)
{
    bool normal_map = on(wd.v[8].x);
    bool specular_map = on(wd.v[8].y);
    bool alpha_map = on(wd.v[8].z);
    bool colour_mask = on(wd.v[9].x);
    bool diffuse_color_overlay = on(wd.v[9].y);

    float2 albedo_uv = switch_group_and_tiling(input.uvs, wd.v[0]);
    float2 specular_uv = switch_group_and_tiling(input.uvs, wd.v[1]);
    float2 normal_uv = switch_group_and_tiling(input.uvs, wd.v[2]);
    float2 alpha_uv = switch_group_and_tiling(input.uvs, wd.v[3]);

    // Sample before branching so the texture gradients are defined.
    float3 diffuse_texture = wd_t0.Sample(wd_sampler, albedo_uv).rgb;
    float3 mask = wd_t1.Sample(wd_sampler, specular_uv).rgb;
    float3 normal_sample = wd_uncompress_normal_map(wd_t2.Sample(wd_sampler, normal_uv));
    float4 alpha_sample = wd_t3.Sample(wd_sampler, alpha_uv);

    // Don't flip normal if two-sided because hair is translucent.
    // Flipping the normal darkens the underside of hair strands.
    float3 vertex_normal = normalize(input.normal);
    float3 normal = vertex_normal;
    if (normal_map) {
        float3 normal_ts = float3(normal_sample.xy * wd.v[5].w, normal_sample.z);
        normal = wd_tangent_to_world(input, normal_ts);
    }

    // The colour, towards DiffuseColor2 by the vertex's red (the colour mask).
    float3 diffuse_color = wd.v[5].rgb;
    if (colour_mask) {
        diffuse_color = lerp(wd.v[5].rgb, wd.v[6].rgb, input.colour.r);
    }

    if (diffuse_color_overlay) {
        diffuse_texture = wd_driverhair_color_blend_overlay(diffuse_texture, diffuse_color);
    } else {
        diffuse_texture *= diffuse_color;
    }

    // A dry day: SpecularPower and Reflectance as they are, the diffuse unscaled (diffuseMultiplier one).
    float4 final_specular_power = wd.v[4];
    float final_reflectance = wd.v[6].w;

    // With a mask the game scales the power itself by its green, which the G-buffer's 8-bit target clamps (its gloss
    // range goes unused here).
    float glossiness = final_specular_power.x;
    float opacity_value = 1.0;
    float specular_mask = 1.0;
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

    WdGBuffer g = wd_gbuffer();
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

float4 wd_shade(WdVaryings input, bool front)
{
    WdGBuffer g = wd_driverhair_gbuffer(input);
    // ConvertToGBufferRaw's clip(alphaTest - ALPHA_REF_VALUE), the reference being the material's AlphaTestValue.
    if (on(wd.v[8].w) && g.alpha < wd.v[7].z) {
        discard;
    }
    return wd_output(wd_deferred_light(g, input.relative), 1.0);
}
