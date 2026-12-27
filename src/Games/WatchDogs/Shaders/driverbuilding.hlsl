// Watch Dogs' DriverBuilding: the G-buffer pass of meta\mesh_driverbuilding.fx for a single model drawn with
// its own material (no INSTANCING, so neither IS_BUILDING nor IS_LOW_RES_BUILDING), ported line for line, with its
// variations as flags rather than defines (Rendering/WatchDogs/DriverBuilding.cs says which), then the deferred lighting
// (common.hlsl). Left out: the building tool's instancing and batches (facade morphing and its UV offset, rounded
// corners, the per-facade grunge projection and random value), the
// weather (it's dry: the wet specular power, reflectance and diffuse multiplier and the raindrop ripples), relief mapping's
// parallax offset (its normal texture is still read as the RGB one relief mapping uses), the custom cube reflection
// (ReflectionType 2: the deferred reflection stands in for the cube), the EMISSIVE_MESH_LIGHTS pass (its colours are mesh
// light modifiers set at run time), the paraboloid reflection, grid shading and debug passes. Put after
// common.hlsl.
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

WdGBuffer wd_driverbuilding_gbuffer(WdVaryings input, bool front)
{
    bool normal_map = on(wd.v[12].x);
    bool specular_map = on(wd.v[12].y);
    bool has_diffuse_texture2 = on(wd.v[12].z);
    bool alpha_map = on(wd.v[12].w);
    bool swap = on(wd.v[13].y);
    bool apply_grunge_texture = on(wd.v[13].z);
    bool matcap = on(wd.v[13].w);
    bool relief_mapping = on(wd.v[14].x);
    bool gbuffer_blended = on(wd.v[14].y);
    float4 modes = wd.v[11];

    // The vertex stage's coordinates; off a facade instance there's no morph, so no UVoffset.
    float2 albedo_uv = switch_group_and_tiling(input.uvs, wd.v[0]);
    float2 albedo_uv2_tiled = switch_group_and_tiling(input.uvs, wd.v[1]);
    float2 normal_uv = switch_group_and_tiling(input.uvs, wd.v[2]);
    float2 specular_uv = switch_group_and_tiling(input.uvs, wd.v[3]);
    float2 alpha_uv = switch_group_and_tiling(input.uvs, wd.v[4]);
    // Not a building tool facade: the grunge by the albedo's coordinates.
    float2 grunge_uv = albedo_uv * wd.v[10].xy;

    // Sample before branching so the texture gradients are defined.
    float4 mask = wd_t3.Sample(wd_sampler, specular_uv);
    float4 normal_sample = wd_t2.Sample(wd_sampler, normal_uv);
    float4 diffuse_texture = wd_t0.Sample(wd_sampler, albedo_uv);
    float4 grunge_texture = wd_t5.Sample(wd_sampler, grunge_uv);
    float4 alpha_sample = wd_t4.Sample(wd_sampler, alpha_uv);

    float3 camera_to_vertex = -wd_to_camera(input.relative);

    // A dry day (wetnessValue 0): SpecularPower and Reflectance as they are, the diffuse unscaled.
    float4 final_specular_power = wd.v[5];
    float3 final_reflectance = wd.v[6].xyz;
    float diffuse_multiplier = 1.0;

    if (specular_map && swap) {
        mask = mask.agbr;
    }

    // Normal, turned to face the eye on a back face.
    float3 vertex_normal = normalize(input.normal);
    float3 normal = (float3)0;
    if (normal_map) {
        float3 normal_ts = wd_uncompress_normal_map(normal_sample);
        if (relief_mapping) {
            // A relief map's texture holds the normal in RGB (the height in alpha).
            normal_ts = normal_sample.rgb * 2.0 - 1.0;
        }
        // NORMALINTENSITY
        normal_ts = float3(normal_ts.xy * wd.v[10].z, normal_ts.z);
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

    float specular_mask = 1.0;
    float glossiness = log2(final_specular_power.x) / 13.0;
    if (specular_map) {
        specular_mask = mask.a;
        if (modes.x > 0.5) {
            float gloss_max = final_specular_power.z;
            float gloss_min = final_specular_power.w;
            float gloss_range = gloss_max - gloss_min;
            glossiness = gloss_min + mask.r * gloss_range;
        }
    }

    float3 primary_colour = (input.building_tint.w > 0.5 ? input.building_tint.rgb : wd.v[7].rgb);
    // Colorize: from DiffuseColor2 towards DiffuseColor1 by the diffuse's alpha or the mask's green.
    if (modes.z > -0.5) {
        float colorize_mask = diffuse_texture.a;
        if (modes.z > 0.5) {
            colorize_mask = mask.g;
        }
        colorize_mask = abs(wd.v[7].w - colorize_mask);
        float3 color = lerp(wd.v[8].rgb, primary_colour, colorize_mask);
        diffuse_texture = float4(diffuse_texture.rgb * color, diffuse_texture.a);
    } else {
        diffuse_texture = float4(diffuse_texture.rgb * primary_colour, diffuse_texture.a);
    }

    // The matcap's coordinates, from the normal as the eye sees it.
    float2 albedo_uv2 = albedo_uv2_tiled;
    if (matcap) {
        float3 incident_vec = -camera_to_vertex;
        float3 up_vec = scene.up.xyz;
        float3 right_vec = cross(up_vec, incident_vec);
        up_vec = cross(incident_vec, right_vec);
        albedo_uv2 = float2(dot(right_vec, normal), -dot(up_vec, normal)) * 0.5 + 0.5;
    }
    // E3 HARDCODED SUPPORT FOR 256x256 MATCAP TEXTURES (ie: 9 mips)
    float4 diffuse_texture2 = (matcap ? wd_t1.SampleLevel(wd_sampler, albedo_uv2, final_specular_power.z * -9.0 + 9.0) : wd_t1.Sample(wd_sampler, albedo_uv2))
        * float4(wd.v[9].rgb, 1.0);

    if (alpha_map) {
        diffuse_texture.a = alpha_sample.g;
    }

    float3 albedo = diffuse_texture.rgb;
    if (has_diffuse_texture2 && specular_map && !matcap) {
        albedo = lerp(diffuse_texture.rgb, diffuse_texture2.rgb, mask.g);
    } else if (has_diffuse_texture2 && matcap) {
        float ndotv = saturate(dot(normal, camera_to_vertex));
        float reflection_fresnel = pow(saturate(1.0 - ndotv), 5.0);
        reflection_fresnel *= max(final_specular_power.z, final_reflectance.x) - final_reflectance.x;
        reflection_fresnel += final_reflectance.x;
        float matcap_intensity = specular_mask * saturate(reflection_fresnel);
        // Mask reflection by gloss (not PBR per say, per easier to control)
        matcap_intensity *= final_specular_power.z;
        albedo = saturate(diffuse_texture.rgb + diffuse_texture2.rgb * matcap_intensity);
    }

    // MUL blending mode: the grunge multiplies in where the mask's green and its opacity leave room.
    if (apply_grunge_texture) {
        float grunge_opacity = wd.v[8].w;
        albedo = lerp(albedo * grunge_texture.rgb, albedo, saturate(mask.g + grunge_opacity));
    }

    albedo *= diffuse_multiplier;

    WdGBuffer g = wd_gbuffer();
    g.albedo = albedo;
    g.alpha = diffuse_texture.a;
    g.specular_mask = specular_mask;
    g.glossiness = glossiness;
    g.reflectance = final_reflectance.x;
    if (specular_map && modes.y > 0.5) {
        float reflectance_max = final_reflectance.z;
        float reflectance_min = final_reflectance.y;
        float reflectance_range = reflectance_max - reflectance_min;
        g.reflectance = reflectance_min + mask.b * reflectance_range;
    }
    g.normal = normalize(normal);
    // A decal leaves the occlusion under it (here none); otherwise the vertex's.
    g.ambient_occlusion = (gbuffer_blended ? 1.0 : input.colour.a);
    // The matcap bakes its reflection into the albedo.
    g.deferred_reflection = !matcap;
    return g;
}

float4 wd_shade(WdVaryings input, bool front)
{
    WdGBuffer g = wd_driverbuilding_gbuffer(input, front);
    // ConvertToGBufferRaw's clip(alphaTest - ALPHA_REF_VALUE).
    if (on(wd.v[13].x) && g.alpha < wd.v[9].w) {
        discard;
    }
    // A decal's blend factor: its alpha by the vertex's (GBUFFER_BLENDED).
    return wd_output(wd_deferred_light(g, input.relative), g.alpha * input.colour.a);
}
