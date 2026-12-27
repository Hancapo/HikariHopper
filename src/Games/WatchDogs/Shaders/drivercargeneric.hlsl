// Watch Dogs' DriverCarGeneric: the G-buffer pass of meta\mesh_drivercargeneric.fx, ported line for line,
// with its variations as flags rather than defines (Rendering/WatchDogs/DriverCarGeneric.cs says which), then the
// deferred lighting (common.hlsl). The vehicle is shown undamaged, unburnt, clean and switched off: the damage
// morphing (DAMAGE_LAST_SPHERE_INDEX, DAMAGE_LAST_PLANE_INDEX), the tyre deformation, the burn state
// (InstanceMaterialValues.z, zero), the run-time dirt (InstanceMaterialValues.x, zero), the emissive mesh lights' pass
// (EMISSIVE_MESH_LIGHTS, lit by the vehicle's state) and the license plate's characters (LICENSE_PLATE's per-vehicle
// offsets) are left out, as are skinning (bind pose), the paraboloid-reflection and depth passes, the custom cube
// reflection and the debug options. HalfLambert isn't carried by this program's G-buffer, so it has no effect.
// Put after common.hlsl.
//
// Constants (wd.v): 0 DiffuseUVTiling1, 1 DiffuseUVTiling2, 2 NormalUVTiling1, 3 SpecularUVTiling1, 4 AlphaUVTiling1,
// 5 SpecularPower (power, a second one, both over 8192), 6 DiffuseColor1 and Reflectance, 7 Diffuse2Color1 and the
// alpha test's reference, 8 Dust (colour, opacity), 9 NormalIntensity, 10 NORMALMAP (with NORMALINTENSITY),
// SPECULARMAP, DIFFUSETEXTURE2, ALPHAMAP, 11 ALPHA_TEST, MATCAP, GBUFFER_BLENDED.
// Textures: t0 DiffuseTexture1, t1 DiffuseTexture2 (or the matcap), t2 NormalTexture1, t3 SpecularTexture1 (the mask),
// t4 AlphaTexture1.

WdGBuffer wd_drivercargeneric_gbuffer(WdVaryings input, bool front)
{
    bool normal_map = on(wd.v[10].x);
    bool specular_map = on(wd.v[10].y);
    bool diffuse_texture2_on = on(wd.v[10].z);
    bool alpha_map = on(wd.v[10].w);
    bool matcap = on(wd.v[11].y);
    bool blended = on(wd.v[11].z);
    float4 specular_power = wd.v[5];
    float reflectance = wd.v[6].w;

    float2 albedo_uv = switch_group_and_tiling(input.uvs, wd.v[0]);
    float2 albedo_uv2_tiled = switch_group_and_tiling(input.uvs, wd.v[1]);
    float2 normal_uv = switch_group_and_tiling(input.uvs, wd.v[2]);
    float2 specular_uv = switch_group_and_tiling(input.uvs, wd.v[3]);
    float2 alpha_uv = switch_group_and_tiling(input.uvs, wd.v[4]);

    // Sample before branching so the texture gradients are defined.
    float3 normal_sample = wd_uncompress_normal_map(wd_t2.Sample(wd_sampler, normal_uv));
    float4 diffuse_texture = wd_t0.Sample(wd_sampler, albedo_uv);
    float4 mask_sample = wd_t3.Sample(wd_sampler, specular_uv);
    float4 alpha_sample = wd_t4.Sample(wd_sampler, alpha_uv);

    // Normal, turned to face the eye on a back face.
    float3 normal = (float3)0;
    float3 vertex_normal = normalize(input.normal);
    if (normal_map) {
        float3 normal_ts = normal_sample;
        // NORMALINTENSITY
        normal_ts = float3(normal_ts.xy * wd.v[9].x, normal_ts.z);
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

    // NEEDS_SPECULAR_UV: a decal reads the mask only to blend its two diffuse textures.
    bool needs_specular_uv = specular_map && ((diffuse_texture2_on && !matcap) || !blended);
    float4 mask = float4(0.0, 0.0, 0.0, 0.0);
    if (needs_specular_uv) {
        mask = mask_sample;
    }

    // GetDiffuseColor1 unburnt: DiffuseColor1 as it is.
    diffuse_texture = float4(diffuse_texture.rgb * wd.v[6].rgb, diffuse_texture.a);

    // The matcap's coordinates, from the normal as the eye sees it.
    float3 camera_to_vertex_ws = -wd_to_camera(input.relative);
    float2 albedo_uv2 = albedo_uv2_tiled;
    if (matcap) {
        float3 incident_vec = -camera_to_vertex_ws;
        float3 up_vec = scene.up.xyz;
        float3 right_vec = cross(up_vec, incident_vec);
        up_vec = cross(incident_vec, right_vec);
        albedo_uv2 = float2(dot(right_vec, normal), -dot(up_vec, normal)) * 0.5 + 0.5;
    }

    // E3 HARDCODED SUPPORT FOR 256x256 MATCAP TEXTURES (ie: 9 mips)
    float4 diffuse_texture2 = wd_t1.SampleLevel(wd_sampler, albedo_uv2, specular_power.z * -9.0 + 9.0)
        * float4(wd.v[7].rgb, 1.0);

    if (alpha_map) {
        diffuse_texture.a = alpha_sample.g;
    }

    float specular_mask = 1.0;
    float glossiness = log2(specular_power.x) / 13.0;
    if (specular_map) {
        specular_mask = mask.a;
        glossiness = mask.r;
    }

    WdGBuffer g = wd_gbuffer();

    float3 albedo = diffuse_texture.rgb;
    if (diffuse_texture2_on && specular_map && !matcap) {
        albedo = lerp(diffuse_texture.rgb, diffuse_texture2.rgb, mask.b);
    } else if (diffuse_texture2_on && matcap) {
        float ndotv = saturate(dot(normal, -camera_to_vertex_ws));
        float reflection_fresnel = pow(saturate(1.0 - ndotv), 5.0);
        reflection_fresnel *= max(specular_power.z, reflectance) - reflectance;
        reflection_fresnel += reflectance;
        float matcap_intensity = specular_mask * saturate(reflection_fresnel);
        // Mask reflection by gloss (not PBR per say, per easier to control)
        matcap_intensity *= specular_power.z;
        g.deferred_reflection = false;

        albedo = saturate(diffuse_texture.rgb + diffuse_texture2.rgb * matcap_intensity);
    }

    // The alpha test's value, then the decal's blend factor (by the vertex's alpha in wd_shade).
    g.alpha = diffuse_texture.a;

    if (specular_map) {
        // Dust, by its opacity alone: the run-time dirt (InstanceMaterialValues.x) is zero.
        float dust_intensity = mask.g * saturate(0.0 + wd.v[8].w);
        albedo = lerp(albedo, wd.v[8].rgb, dust_intensity);
        specular_mask *= 1.0 - dust_intensity;
    }

    g.albedo = albedo;
    g.normal = normal;

    if (!blended) {
        g.ambient_occlusion = input.colour.a;
        // GetHighFrequencyNormalMask: off where the interpolated normal shortens.
        g.specular_mask = specular_mask * smoothstep(0.98, 0.99, length(input.normal));
        g.glossiness = glossiness;
        g.reflectance = reflectance;
    }
    // A decal writes InitGBufferValues' specular (none, glossiness one, reflectance 0.04) over what is below, and its
    // normal only with a normal map: here the vertex's stands in. Its vertex alpha is its blend factor, not occlusion.
    return g;
}

float4 wd_shade(WdVaryings input, bool front)
{
    WdGBuffer g = wd_drivercargeneric_gbuffer(input, front);
    // ConvertToGBufferRaw's clip(alphaTest - ALPHA_REF_VALUE).
    if (on(wd.v[11].x) && g.alpha < wd.v[7].w) {
        discard;
    }
    // A decal's blend factor: its alpha by the vertex's (GBUFFER_BLENDED).
    return wd_output(wd_deferred_light(g, input.relative), g.alpha * input.colour.a);
}
