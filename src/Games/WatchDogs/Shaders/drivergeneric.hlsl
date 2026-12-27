// Watch Dogs' DriverGeneric: the G-buffer pass of meta\mesh_drivergeneric.fx, ported line for line, with
// its variations as flags rather than defines (Rendering/WatchDogs/DriverGeneric.cs says which), then the deferred
// lighting (common.hlsl). The weather is dry: wetness, rain ripples and the rain occluder are left out, as are
// relief mapping, the custom cube reflection and the vertex and crowd animations. Put after common.hlsl.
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

WdGBuffer wd_drivergeneric_gbuffer(WdVaryings input, bool front)
{
    bool normal_map = on(wd.v[12].x);
    bool specular_map = on(wd.v[12].y);
    bool diffuse_texture2 = on(wd.v[12].z);
    bool alpha_map = on(wd.v[12].w);
    bool swap = on(wd.v[13].y);
    bool grunge = on(wd.v[13].z);
    bool matcap = on(wd.v[13].w);
    float4 modes = wd.v[11];

    float2 albedo_uv = switch_group_and_tiling(input.uvs, wd.v[0]);
    float2 albedo_uv2_tiled = switch_group_and_tiling(input.uvs, wd.v[1]);
    float2 normal_uv = switch_group_and_tiling(input.uvs, wd.v[2]);
    float2 specular_uv = switch_group_and_tiling(input.uvs, wd.v[3]);
    float2 alpha_uv = switch_group_and_tiling(input.uvs, wd.v[4]);

    // Sample before branching so the texture gradients are defined.
    float4 mask = wd_t3.Sample(wd_sampler, specular_uv);
    float3 normal_sample = wd_uncompress_normal_map(wd_t2.Sample(wd_sampler, normal_uv));
    float4 diffuse = wd_t0.Sample(wd_sampler, albedo_uv);
    float4 grunge_sample = wd_t5.Sample(wd_sampler, albedo_uv * wd.v[10].xy);
    float4 alpha_sample = wd_t4.Sample(wd_sampler, alpha_uv);

    float3 camera_to_vertex = -wd_to_camera(input.relative);

    float mask_alpha = 1.0;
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
    float3 vertex_normal = normalize(input.normal);
    float3 normal = (float3)0;
    if (normal_map) {
        float3 normal_ts = float3(normal_sample.xy * wd.v[10].z, normal_sample.z);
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
    float4 final_specular_power = wd.v[5];
    float3 final_reflectance = wd.v[6].xyz;

    float specular_mask = 1.0;
    float glossiness = log2(final_specular_power.x) / 13.0;
    if (specular_map) {
        specular_mask = mask_alpha;
        if (modes.x > 0.5) {
            float gloss_max = final_specular_power.z;
            float gloss_min = final_specular_power.w;
            glossiness = gloss_min + mask.r * (gloss_max - gloss_min);
        }
    }

    float3 primary_colour = (input.building_tint.w > 0.5 ? input.building_tint.rgb : wd.v[7].rgb);
    // Colorize: towards DiffuseColor2 by the diffuse's alpha or the mask's green.
    if (modes.w > -0.5) {
        float colorize_mask = diffuse.a;
        if (modes.w > 0.5) {
            colorize_mask = mask.g;
        }
        colorize_mask = abs(wd.v[7].w - colorize_mask);
        diffuse = float4(diffuse.rgb * lerp(wd.v[8].rgb, primary_colour, colorize_mask), diffuse.a);
    } else {
        diffuse = float4(diffuse.rgb * primary_colour, diffuse.a);
    }

    // The matcap's coordinates, from the normal as the eye sees it.
    float2 albedo_uv2 = albedo_uv2_tiled;
    if (matcap) {
        float3 incident = -camera_to_vertex;
        float3 up = scene.up.xyz;
        float3 right = cross(up, incident);
        up = cross(incident, right);
        albedo_uv2 = float2(dot(right, normal), -dot(up, normal)) * 0.5 + 0.5;
    }
    // The E3 matcaps are 256 square (nine mips): sharper the glossier.
    float4 diffuse2 = (matcap ? wd_t1.SampleLevel(wd_sampler, albedo_uv2, final_specular_power.z * -9.0 + 9.0) : wd_t1.Sample(wd_sampler, albedo_uv2))
        * float4(wd.v[9].rgb, 1.0);

    if (alpha_map) {
        diffuse.a = alpha_sample.g;
    }

    float3 albedo = diffuse.rgb;
    if (diffuse_texture2 && specular_map && !matcap) {
        albedo = lerp(diffuse.rgb, diffuse2.rgb, mask.g);
    } else if (diffuse_texture2 && matcap) {
        float one_minus_ndotv = saturate(1.0 - dot(normal, camera_to_vertex));
        float reflection_fresnel = pow(one_minus_ndotv, 5.0);
        float max_spec_power_refl = max(final_specular_power.z, final_reflectance.x) - final_reflectance.x;
        reflection_fresnel = reflection_fresnel * max_spec_power_refl + final_reflectance.x;
        float matcap_intensity = specular_mask * saturate(reflection_fresnel) * final_specular_power.z;
        if (specular_map) {
            matcap_intensity *= mask.b;
        }
        albedo = saturate(diffuse.rgb + diffuse2.rgb * matcap_intensity);
    }

    // The grunge multiplies in where the mask's green and its opacity leave room.
    if (grunge) {
        albedo = lerp(albedo * grunge_sample.rgb, albedo, saturate(mask.g + wd.v[8].w));
    }

    WdGBuffer g = wd_gbuffer();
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

float4 wd_shade(WdVaryings input, bool front)
{
    WdGBuffer g = wd_drivergeneric_gbuffer(input, front);
    // ConvertToGBufferRaw's clip(alphaTest - ALPHA_REF_VALUE).
    if (on(wd.v[13].x) && g.alpha < wd.v[9].w) {
        discard;
    }
    // A decal's blend factor: its alpha by the vertex's (GBUFFER_BLENDED).
    return wd_output(wd_deferred_light(g, input.relative), g.alpha * input.colour.a);
}
