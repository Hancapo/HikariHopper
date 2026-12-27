// Watch Dogs' DriverCloth: the G-buffer pass of meta\mesh_drivercloth.fx, ported line for line, with its
// variations as flags rather than defines (Rendering/WatchDogs/DriverCloth.cs says which), then the deferred lighting
// (common.hlsl). The weather is dry: wetness (LocalWetness, the Wet* values) is left out, as are the dynamic
// cloth wrinkles (CLOTH_DYNAMIC_WRINKLES: their maps are made at run time), the wind animation, skinning, the avatar
// overrides (AVATAR_COLOR_OVERRIDES, AVATAR_DIFFUSE2_OVERRIDE and its inverted mask, set in code) and the debug outputs.
// Put after common.hlsl.
//
// Constants (wd.v): 0 DiffuseUVTiling1, 1 DiffuseUVTiling2, 2 NormalUVTiling1, 3 NormalUVTiling2, 4 SpecularUVTiling1,
// 5 SpecularPower (power, a second one, both over 8192), 6 DiffuseColor1 and NormalIntensity, 7 DiffuseColor2 and
// NormalIntensity2, 8 RimlightColor and Reflectance, 9 DiffuseOffset2, RimlightPower and the alpha test's reference,
// 10 NormalOffset2 and MaskGreenChannelMode (0 colorize by the mask's green, 1 the green is the reflectance), 11 NORMALMAP,
// NORMALMAP2, DIFFUSE2, MULTIPLY_DIFFUSETEXTURES, 12 NEUTRAL_MIDDLE_COLOR, ALPHA_TEST, InvertDiffuseTexture2MaskIntensity,
// SwapDiffuse2UVs.
// Textures: t0 DiffuseTexture1, t1 DiffuseTexture2, t2 NormalTexture1, t3 NormalTexture2, t4 SpecularTexture1 (the mask).

WdGBuffer wd_drivercloth_gbuffer(WdVaryings input, bool front)
{
    bool normal_map = on(wd.v[11].x);
    bool normal_map2 = on(wd.v[11].y);
    bool diffuse2 = on(wd.v[11].z);
    bool multiply_diffuse_textures = on(wd.v[11].w);
    bool neutral_middle_color = on(wd.v[12].x);
    bool invert_diffuse_texture2_mask = on(wd.v[12].z);
    bool swap_diffuse2_uvs = on(wd.v[12].w);
    float mask_green_channel_mode = wd.v[10].z;

    float2 albedo_uv = switch_group_and_tiling(input.uvs, wd.v[0]);
    float2 albedo_uv2 = switch_group_and_tiling(input.uvs, wd.v[1]) + wd.v[9].xy;
    float2 normal_uv = switch_group_and_tiling(input.uvs, wd.v[2]);
    float2 normal_uv2 = switch_group_and_tiling(input.uvs, wd.v[3]) + wd.v[10].xy;
    float2 specular_uv = switch_group_and_tiling(input.uvs, wd.v[4]);

    // A dry day: SpecularPower and Reflectance as they are, the diffuse unscaled (diffuseMultiplier one).
    float4 final_specular_power = wd.v[5];
    float final_reflectance = wd.v[8].w;

    // Sample before branching so the texture gradients are defined.
    float4 diffuse_texture = wd_t0.Sample(wd_sampler, albedo_uv);
    float4 mask_texture = wd_t4.Sample(wd_sampler, specular_uv);
    float2 diffuse_texture2_uv = (swap_diffuse2_uvs ? albedo_uv2.yx : albedo_uv2);
    float4 diffuse_texture2 = wd_t1.Sample(wd_sampler, diffuse_texture2_uv);
    float3 normal_sample = wd_uncompress_normal_map(wd_t2.Sample(wd_sampler, normal_uv));
    float3 normal_ts2 = wd_t3.Sample(wd_sampler, normal_uv2).xyz;

    float3 diffuse_texture_comp = diffuse_texture.rgb;
    if (diffuse2) {
        float3 comp = (float3)0;
        if (multiply_diffuse_textures) {
            comp = diffuse_texture.rgb * diffuse_texture2.rgb;
        } else {
            // Photoshop's overlay.
            float3 overlay1 = 1.0 - (1.0 - 2.0 * (diffuse_texture.rgb - 0.5)) * (1.0 - diffuse_texture2.rgb);
            float3 overlay2 = (2.0 * diffuse_texture.rgb) * diffuse_texture2.rgb;
            comp = lerp(overlay1, overlay2, step(diffuse_texture.rgb, (float3)0.5));
        }

        float coef_lerp_mask = (invert_diffuse_texture2_mask ? 1.0 - mask_texture.b : mask_texture.b);
        // neutral value, requested by the character artists
        if (abs(coef_lerp_mask - 0.5) < 0.02) {
            coef_lerp_mask = 0.0;
        }
        diffuse_texture_comp = lerp(diffuse_texture.rgb, comp, coef_lerp_mask);
    }

    float3 diffuse_color1 = wd.v[6].rgb;
    float3 diffuse_color2 = wd.v[7].rgb;
    float3 diffuse_color = (float3)0;
    if (mask_green_channel_mode < 0.5) {
        if (neutral_middle_color) {
            // White at the mask's middle grey, DiffuseColor1 below it and DiffuseColor2 above.
            if (mask_texture.g < 0.5) {
                diffuse_color = lerp(diffuse_color1, (float3)1.0, mask_texture.g * 2.0);
            } else {
                diffuse_color = lerp((float3)1.0, diffuse_color2, mask_texture.g * 2.0 - 1.0);
            }
        } else {
            diffuse_color = lerp(diffuse_color1, diffuse_color2, mask_texture.g);
        }
    } else {
        diffuse_color = diffuse_color1;
    }

    float3 albedo = diffuse_texture_comp * diffuse_color;

    // Normal, turned to face the eye on a back face; the second normal map adds its detail by the vertex's green.
    float3 vertex_normal = normalize(input.normal);
    float3 normal = (float3)0;
    if (normal_map) {
        float3 normal_ts = normalize(float3(normal_sample.xy * wd.v[6].w, normal_sample.z));
        if (normal_map2) {
            normal_ts = normalize(float3(normal_ts.xy + (normal_ts2.xy - 0.5) * input.colour.g * wd.v[7].w, normal_ts.z));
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
    float rimlight_coef = 1.0 - saturate(dot(wd_to_camera(input.relative), normal));
    rimlight_coef = pow(rimlight_coef, wd.v[9].z) * input.colour.b;
    albedo += rimlight_coef * wd.v[8].rgb * input.colour.a;

    float specular_mask = mask_texture.a;
    float gloss_max = final_specular_power.z;
    float gloss_min = final_specular_power.w;
    float gloss_range = gloss_max - gloss_min;
    float glossiness = gloss_min + mask_texture.r * gloss_range;

    WdGBuffer g = wd_gbuffer();
    // The alpha test's value.
    g.alpha = diffuse_texture.a;
    // The G-buffer's 8-bit target clamps what the rim light pushes past one.
    g.albedo = saturate(albedo);
    g.ambient_occlusion = input.colour.a;
    g.normal = normalize(normal);
    g.specular_mask = specular_mask;
    g.glossiness = glossiness;
    g.reflectance = (mask_green_channel_mode < 0.5 ? final_reflectance : mask_texture.g);
    return g;
}

float4 wd_shade(WdVaryings input, bool front)
{
    WdGBuffer g = wd_drivercloth_gbuffer(input, front);
    // ConvertToGBufferRaw's clip(alphaTest - ALPHA_REF_VALUE).
    if (on(wd.v[12].y) && g.alpha < wd.v[9].w) {
        discard;
    }
    return wd_output(wd_deferred_light(g, input.relative), 1.0);
}
