// Watch Dogs' DriverWaterDecal: the G-buffer pass of meta\mesh_driverwaterdecal.fx (GBUFFER,
// GBUFFER_BLENDED), a puddle, ported line for line, with its variations as flags rather than defines
// (Rendering/WatchDogs/DriverWaterDecal.cs says which), then the deferred lighting (common.hlsl). The game
// blends each G-buffer target by its own factor: the albedo (a black one) by the opacity times fresnel, the normal and
// the specular targets by the opacity. The viewer blends the lit colour once, so it blends by the albedo's factor and
// scales the colour so the puddle's own light comes in by the opacity: what is beneath keeps its diffuse as the game's
// albedo blend leaves it, and only its specular is kept a little more than the game's would. The weather is dry: the
// rain factor (GlobalWeatherControl.y, set in code) is nought, so only an AlwaysVisible puddle shows; the raindrop
// ripples and the rain occluder are left out, as are the projected decal (INSTANCING_PROJECTED_DECAL, which reads the
// depth buffer), the occlusion (the decal doesn't write it: one) and what beneath a PRESERVE_NORMAL decal keeps (its
// vertex normal stands in). Put after common.hlsl.
//
// Constants (wd.v): 0 OpacityUVTiling1, 1 NormalUVTiling1, 2 SpecularUVTiling1, 3 SpecularPower (power, a second one,
// both over 8192), 4 FresnelMinimum (minimum, one less it), FresnelPower and Reflectance, 5 NormalIntensity (normal,
// raindrop ripples) and AlwaysVisible, 6 NORMALMAP (the normal blended: not PRESERVE_NORMAL), USE_NORMALMAP_TEXTURE
// (NormalTexture1 set), SPECULARMAP.
// Textures: t0 OpacityTexture1, t1 NormalTexture1, t2 SpecularTexture1 (the mask).

// The fresnel utility function: FresnelMinimum.x + FresnelMinimum.y * (1 - N.V) ^ FresnelPower.
float wd_driverwaterdecal_fresnel(float3 eye, float3 normal)
{
    return wd.v[4].x + wd.v[4].y * pow(1.0 - saturate(dot(eye, normal)), wd.v[4].z);
}

float4 wd_shade(WdVaryings input, bool front)
{
    bool normal_map = on(wd.v[6].x);
    bool use_normal_map_texture = on(wd.v[6].y);
    bool specular_map = on(wd.v[6].z);
    bool always_visible = on(wd.v[5].z);
    float4 specular_power = wd.v[3];

    float2 opacity_uv = switch_group_and_tiling(input.uvs, wd.v[0]);
    float2 normal_uv = switch_group_and_tiling(input.uvs, wd.v[1]);
    float2 specular_uv = switch_group_and_tiling(input.uvs, wd.v[2]);

    // Sample before branching so the texture gradients are defined.
    float3 normal_sample = wd_uncompress_normal_map(wd_t1.Sample(wd_sampler, normal_uv));
    float4 opacity_sample = wd_t0.Sample(wd_sampler, opacity_uv);
    float4 mask = wd_t2.Sample(wd_sampler, specular_uv);

    // Normal
    // ----------------------------------------------------
    float3 vertex_normal = normalize(input.normal);
    float3 normal_ws = vertex_normal;
    if (normal_map) {
        float3 normal_ts = float3(0.0, 0.0, 1.0);
        if (use_normal_map_texture) {
            normal_ts = float3(normal_sample.xy * wd.v[5].x, normal_sample.z);
            normal_ws = wd_tangent_to_world(input, normal_ts);
        }
    }

    // Opacity
    // ----------------------------------------------------
    float puddle_opacity = opacity_sample.g;
    // GlobalWeatherControl.y, set in code: a dry day.
    float rain_factor = 0.0;
    if (always_visible) {
        rain_factor = 1.0;
    }

    float opacity_value = 1.0 - smoothstep(rain_factor - 0.1, rain_factor, puddle_opacity);

    // Fresnel
    // ----------------------------------------------------
    float3 vertex_to_camera_norm = wd_to_camera(input.relative);
    float fresnel_value = wd_driverwaterdecal_fresnel(vertex_to_camera_norm, normal_ws);

    // GBuffer
    // ----------------------------------------------------
    WdGBuffer g = wd_gbuffer();
    // Without NORMALMAP the decal leaves the normal beneath it: the surface's own, here its vertex normal.
    g.normal = vertex_normal;
    if (normal_map) {
        // Attenuate normal to avoid fetching below the paraboloid at grazing angles
        g.normal = lerp(normal_ws, vertex_normal, fresnel_value);
    }

    g.albedo = (float3)0.0001;
    float blend_factor_albedo = opacity_value * fresnel_value;
    float blend_factor_specular = opacity_value;

    float specular_intensity = 1.0;
    float glossiness = log2(specular_power.x) / 13.0;
    if (specular_map) {
        specular_intensity = mask.r;
        float gloss_max = specular_power.z;
        float gloss_min = specular_power.w;
        float gloss_range = gloss_max - gloss_min;
        glossiness = gloss_min + mask.g * gloss_range;
    }

    g.glossiness = glossiness;
    g.specular_mask = specular_intensity;
    g.reflectance = wd.v[4].w;

    // The albedo's blend as the alpha, the colour scaled so the puddle's light comes in by the specular targets' blend.
    float3 lit = wd_deferred_light(g, input.relative);
    return wd_output(lit * blend_factor_specular / max(blend_factor_albedo, 1.0 / 256.0), blend_factor_albedo);
}
