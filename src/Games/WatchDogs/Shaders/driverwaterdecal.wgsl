// Watch Dogs' DriverWaterDecal: the G-buffer pass of meta\mesh_driverwaterdecal.fx (GBUFFER,
// GBUFFER_BLENDED), a puddle, ported line for line, with its variations as flags rather than defines
// (Rendering/WatchDogs/DriverWaterDecal.cs says which), then the deferred lighting (common.wgsl). The game
// blends each G-buffer target by its own factor: the albedo (a black one) by the opacity times fresnel, the normal and
// the specular targets by the opacity. The viewer blends the lit colour once, so it blends by the albedo's factor and
// scales the colour so the puddle's own light comes in by the opacity: what is beneath keeps its diffuse as the game's
// albedo blend leaves it, and only its specular is kept a little more than the game's would. The weather is dry: the
// rain factor (GlobalWeatherControl.y, set in code) is nought, so only an AlwaysVisible puddle shows; the raindrop
// ripples and the rain occluder are left out, as are the projected decal (INSTANCING_PROJECTED_DECAL, which reads the
// depth buffer), the occlusion (the decal doesn't write it: one) and what beneath a PRESERVE_NORMAL decal keeps (its
// vertex normal stands in). Put after common.wgsl.
//
// Constants (wd.v): 0 OpacityUVTiling1, 1 NormalUVTiling1, 2 SpecularUVTiling1, 3 SpecularPower (power, a second one,
// both over 8192), 4 FresnelMinimum (minimum, one less it), FresnelPower and Reflectance, 5 NormalIntensity (normal,
// raindrop ripples) and AlwaysVisible, 6 NORMALMAP (the normal blended: not PRESERVE_NORMAL), USE_NORMALMAP_TEXTURE
// (NormalTexture1 set), SPECULARMAP.
// Textures: t0 OpacityTexture1, t1 NormalTexture1, t2 SpecularTexture1 (the mask).

// The fresnel utility function: FresnelMinimum.x + FresnelMinimum.y * (1 - N.V) ^ FresnelPower.
fn wd_driverwaterdecal_fresnel(eye: vec3f, normal: vec3f) -> f32 {
    return wd.v[4].x + wd.v[4].y * pow(1.0 - saturate(dot(eye, normal)), wd.v[4].z);
}

fn wd_shade(input: WdVaryings, front: bool) -> vec4f {
    let normal_map = on(wd.v[6].x);
    let use_normal_map_texture = on(wd.v[6].y);
    let specular_map = on(wd.v[6].z);
    let always_visible = on(wd.v[5].z);
    let specular_power = wd.v[3];

    let opacity_uv = switch_group_and_tiling(input.uvs, wd.v[0]);
    let normal_uv = switch_group_and_tiling(input.uvs, wd.v[1]);
    let specular_uv = switch_group_and_tiling(input.uvs, wd.v[2]);

    // Sampled up front: WGSL samples only where control flow is uniform.
    let normal_sample = wd_uncompress_normal_map(textureSample(wd_t1, wd_sampler, normal_uv));
    let opacity_sample = textureSample(wd_t0, wd_sampler, opacity_uv);
    let mask = textureSample(wd_t2, wd_sampler, specular_uv);

    // Normal
    // ----------------------------------------------------
    let vertex_normal = normalize(input.normal);
    var normal_ws = vertex_normal;
    if (normal_map) {
        var normal_ts = vec3f(0.0, 0.0, 1.0);
        if (use_normal_map_texture) {
            normal_ts = vec3f(normal_sample.xy * wd.v[5].x, normal_sample.z);
            normal_ws = wd_tangent_to_world(input, normal_ts);
        }
    }

    // Opacity
    // ----------------------------------------------------
    let puddle_opacity = opacity_sample.g;
    // GlobalWeatherControl.y, set in code: a dry day.
    var rain_factor = 0.0;
    if (always_visible) {
        rain_factor = 1.0;
    }

    let opacity_value = 1.0 - smoothstep(rain_factor - 0.1, rain_factor, puddle_opacity);

    // Fresnel
    // ----------------------------------------------------
    let vertex_to_camera_norm = wd_to_camera(input.relative);
    let fresnel_value = wd_driverwaterdecal_fresnel(vertex_to_camera_norm, normal_ws);

    // GBuffer
    // ----------------------------------------------------
    var g = wd_gbuffer();
    // Without NORMALMAP the decal leaves the normal beneath it: the surface's own, here its vertex normal.
    g.normal = vertex_normal;
    if (normal_map) {
        // Attenuate normal to avoid fetching below the paraboloid at grazing angles
        g.normal = mix(normal_ws, vertex_normal, fresnel_value);
    }

    g.albedo = vec3f(0.0001);
    let blend_factor_albedo = opacity_value * fresnel_value;
    let blend_factor_specular = opacity_value;

    var specular_intensity = 1.0;
    var glossiness = log2(specular_power.x) / 13.0;
    if (specular_map) {
        specular_intensity = mask.r;
        let gloss_max = specular_power.z;
        let gloss_min = specular_power.w;
        let gloss_range = gloss_max - gloss_min;
        glossiness = gloss_min + mask.g * gloss_range;
    }

    g.glossiness = glossiness;
    g.specular_mask = specular_intensity;
    g.reflectance = wd.v[4].w;

    // The albedo's blend as the alpha, the colour scaled so the puddle's light comes in by the specular targets' blend.
    let lit = wd_deferred_light(g, input.relative);
    return wd_output(lit * blend_factor_specular / max(blend_factor_albedo, 1.0 / 256.0), blend_factor_albedo);
}
