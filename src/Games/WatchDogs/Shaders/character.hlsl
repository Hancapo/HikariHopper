// Watch Dogs' Character, the skin: the G-buffer pass of meta\mesh_character.fx, ported line for line, with
// its variations as flags rather than defines (Rendering/WatchDogs/Character.cs says which), then the deferred lighting
// (common.hlsl) as a character's (isCharacter: the skin's facing bias and reflection wrap; isAidenSkin, which
// only changes the light probes' GI, is false). The weather is dry: wetness (LocalWetness, the Wet* values) is left out,
// as are the dynamic wrinkles (NORMALMAP_DYNAMIC_WRINKLES: their weights are set at run time), skinning, the avatar's
// diffuse override (set in code) and the debug outputs. The program's other passes are left out too: the forward
// specular (FORWARD_LIGHTING, another sun and local light specular added over the skin) and the screen-space
// subsurface scattering mask (DEFERRED_FX_MASK, UseSkinSSS, which needs the screen's buffers). Put after
// common.hlsl.
//
// Constants (wd.v): 0 DiffuseUVTiling1, 1 DiffuseUVTiling2, 2 NormalUVTiling1, 3 NormalUVTiling2, 4 SpecularUVTiling1,
// 5 SpecularPower (power, a second one, both over 8192), 6 DiffuseColor1 and NormalIntensity, 7 DiffuseColor2 and
// NormalIntensity2, 8 RimlightColor and Reflectance, 9 SSSColor and RimlightPower, 10 MaskGreenChannelMode (0 selective
// colorization, 1 the mask's green is the reflectance) and the alpha test's reference, 11 NORMALMAP (with
// NORMALINTENSITY), NORMALMAP2, SPECULARMAP, DIFFUSE2, 12 MULTIPLY_DIFFUSETEXTURES, DUALCOLORIZE, ALPHA_TEST.
// Textures: t0 DiffuseTexture1, t1 DiffuseTexture2, t2 NormalTexture1, t3 NormalTexture2, t4 SpecularTexture1.

WdGBuffer wd_character_gbuffer(WdVaryings input, bool front)
{
    bool normal_map = on(wd.v[11].x);
    bool normal_map2 = on(wd.v[11].y);
    bool specular_map = on(wd.v[11].z);
    bool diffuse2 = on(wd.v[11].w);
    bool multiply_diffuse_textures = on(wd.v[12].x);
    bool dual_colorize = on(wd.v[12].y);
    float mask_green_channel_mode = wd.v[10].x;

    float2 albedo_uv = switch_group_and_tiling(input.uvs, wd.v[0]);
    float2 albedo_uv2 = switch_group_and_tiling(input.uvs, wd.v[1]);
    float2 normal_uv = switch_group_and_tiling(input.uvs, wd.v[2]);
    float2 normal_uv2 = switch_group_and_tiling(input.uvs, wd.v[3]);
    float2 specular_uv = switch_group_and_tiling(input.uvs, wd.v[4]);

    // A dry day: SpecularPower and Reflectance as they are, the diffuse unscaled (diffuseMultiplier one).
    float4 final_specular_power = wd.v[5];
    float final_reflectance = wd.v[8].w;

    // Sample before branching so the texture gradients are defined.
    float4 diffuse_texture = wd_t0.Sample(wd_sampler, albedo_uv);
    float4 diffuse_texture2 = wd_t1.Sample(wd_sampler, albedo_uv2);
    float4 specular_texture = wd_t4.Sample(wd_sampler, specular_uv);
    float3 normal_sample = wd_uncompress_normal_map(wd_t2.Sample(wd_sampler, normal_uv));
    float3 normal_ts2 = wd_t3.Sample(wd_sampler, normal_uv2).xyz;

    // The second diffuse, by the vertex's green.
    if (diffuse2) {
        float3 diffuse_texture_comp = (float3)0;
        if (multiply_diffuse_textures) {
            diffuse_texture_comp = diffuse_texture.rgb * diffuse_texture2.rgb;
        } else {
            // Photoshop's overlay.
            float3 overlay1 = 1.0 - (1.0 - 2.0 * (diffuse_texture.rgb - 0.5)) * (1.0 - diffuse_texture2.rgb);
            float3 overlay2 = (2.0 * diffuse_texture.rgb) * diffuse_texture2.rgb;
            diffuse_texture_comp = lerp(overlay1, overlay2, step(diffuse_texture.rgb, (float3)0.5));
        }
        diffuse_texture = float4(lerp(diffuse_texture.rgb, diffuse_texture_comp, input.colour.g), diffuse_texture.a);
    }

    float3 diffuse_color = wd.v[6].rgb;
    if (dual_colorize && specular_map) {
        diffuse_color = lerp(wd.v[6].rgb, wd.v[7].rgb, specular_texture.g);
    }

    float3 albedo = diffuse_texture.rgb * diffuse_color;

    // Normal, turned to face the eye on a back face; the second normal map adds its detail by the vertex's blue.
    float3 vertex_normal = normalize(input.normal);
    float3 normal = (float3)0;
    if (normal_map) {
        // NORMALINTENSITY
        float3 normal_ts = normalize(float3(normal_sample.xy * wd.v[6].w, normal_sample.z));
        if (normal_map2) {
            normal_ts = normalize(float3(normal_ts.xy + (normal_ts2.xy - 0.5) * input.colour.b * wd.v[7].w, normal_ts.z));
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

    // The rim light by the vertex's alpha, and the fake subsurface scattering's colour towards the rim.
    float rimlight_coef = 1.0 - saturate(dot(wd_to_camera(input.relative), normal));
    rimlight_coef = pow(rimlight_coef, wd.v[9].w);
    albedo += rimlight_coef * wd.v[8].rgb * input.colour.a;
    albedo = lerp(albedo, albedo * wd.v[9].rgb, rimlight_coef);

    float specular_mask = 1.0;
    // Without a mask the power itself is the glossiness, which the G-buffer's 8-bit target clamps.
    float glossiness = final_specular_power.x;
    float reflectance_mask = final_reflectance;
    if (specular_map) {
        specular_mask = specular_texture.b;
        float gloss_max = final_specular_power.z;
        float gloss_min = final_specular_power.w;
        float gloss_range = gloss_max - gloss_min;
        glossiness = gloss_min + specular_texture.r * gloss_range;
        reflectance_mask = specular_texture.g;
    }

    WdGBuffer g = wd_gbuffer();
    g.is_character = true;
    // The alpha test's value.
    g.alpha = diffuse_texture.a;
    // The G-buffer's 8-bit target clamps what the rim light pushes past one.
    g.albedo = saturate(albedo);
    g.ambient_occlusion = input.colour.a;
    g.normal = normalize(normal);
    g.specular_mask = specular_mask;
    g.glossiness = saturate(glossiness);
    g.reflectance = (mask_green_channel_mode < 0.5 ? final_reflectance : reflectance_mask);
    return g;
}

float4 wd_shade(WdVaryings input, bool front)
{
    WdGBuffer g = wd_character_gbuffer(input, front);
    // ConvertToGBufferRaw's clip(alphaTest - ALPHA_REF_VALUE).
    if (on(wd.v[12].z) && g.alpha < wd.v[10].y) {
        discard;
    }
    return wd_output(wd_deferred_light(g, input.relative), 1.0);
}
