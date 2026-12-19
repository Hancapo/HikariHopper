// Watch Dogs' AloneBarrier: the colour pass of meta\mesh_alonebarrier.fx (AMBIENT, SUN), the "Alone"
// mission's energy barrier, ported line for line, with its variation as a flag rather than a define
// (Rendering/WatchDogs/AloneBarrier.cs says which). Near the camera it is WaterFlow's surface: the flow map moving the
// normal map and the overlay at Time = 0 (set in code), the static reflection (ProcessReflection of lighting.inc.fx) and
// the sun's specular through ForwardLighting's ComputeLighting (no shadow: SAMPLE_SHADOW is commented out of its meta),
// over WaterColor; far off, the overlay scrolled over the second UV set in the vertex colour times DiffuseColor1 and
// HDRMul (at Time = 0 it doesn't scroll), dimmed at grazing angles with ATTENUATION; between FadeDist's two distances it
// fades from one to the other. Blended by its alpha (SrcAlpha, InvSrcAlpha). Left out: the collision colour where
// something stands close behind it (ColorZC by AlphaZC, from the depth buffer: nothing stands behind, so neither of its
// branches is taken), the cube reflections (its static reflection samples the paraboloid's sky-only half for the part of
// the cube that holds sky: here the whole cube, at ReflectionFadeTarget one, set in code), the static cube transition,
// the scene's fog (ApplyFog keeps only its ExposureScale) and the extra lights' additive passes.
// ExposedWhitePointOverExposureScale, set in code, stands in as one over ExposureScale: the far colour unexposed, at a
// white point of one. The distance it fades by is the clip-space depth the game interpolates, here the view depth along
// the camera's forward. Put after common.wgsl.
//
// Constants (wd.v): 0 NormalUVTiling1, 1 OverlayUVTiling, 2 FlowUVTiling, 3 FlowParams (speed, cycle, half cycle, one
// over it), 4 OverlayParams (the same), 5 WaterColor (colour, opacity), 6 SpecularPower (power, a second one, both over
// 8192), 7 Reflectance and ReflectionIntensity, 8 NormalIntensity and DiffuseTiling1, 9 DiffuseColor1 and HDRMul,
// 10 FadeDist (near, far, one over their difference) and NormalAttenuationPower, 11 ZCol (minimum, maximum, one over
// their difference) and InverseNormalAttenuation, 12 ColorZC and AlphaZC, 13 ATTENUATION and whether NormalTexture1 is
// there (a missing one reads flat, not white).
// Textures: t0 FlowTexture, t1 NormalTexture1, t2 OverlayTexture.

// ProcessReflection's paraboloid for a static reflection: the reflected vector stretched so the paraboloid's rim doesn't
// reflect black, then GetParaboloidReflection's sky-only half, whole, by paraboloidIntensity (one). The map is the
// viewer's.
fn wd_alonebarrier_sky_reflection(reflected_ws: vec3f, normal: vec3f, glossiness: f32) -> vec3f {
    // Stretch the outer part of the paraboloid to avoid black reflection
    let paraboloid_fade_start_z = 0.1;
    let paraboloid_fade_end_z = -0.3;
    let paraboloid_fade_z_range = paraboloid_fade_start_z - paraboloid_fade_end_z;
    let paraboloid_fade_max_z_offset = paraboloid_fade_z_range - paraboloid_fade_start_z;
    let paraboloid_stretch_amount = paraboloid_fade_max_z_offset * saturate((paraboloid_fade_start_z - reflected_ws.z) / paraboloid_fade_z_range);
    let paraboloid_reflected_ws = reflected_ws + vec3f(0.0, 0.0, paraboloid_stretch_amount * max(0.0, normal.z));
    return wd_environment(normalize(paraboloid_reflected_ws), glossiness);
}

fn wd_shade(input: WdVaryings, front: bool) -> vec4f {
    let flow_params = wd.v[3];
    let overlay_params = wd.v[4];
    let water_color = wd.v[5];
    let specular_power = wd.v[6];
    let reflectance = wd.v[7].xyz;
    let reflection_intensity = wd.v[7].w;
    let normal_intensity = wd.v[8].xy;
    let diffuse_tiling1 = wd.v[8].zw;
    let diffuse_color1 = wd.v[9].rgb;
    let hdr_mul = wd.v[9].w;
    let fade_dist = wd.v[10].xyz;
    let normal_attenuation_power = wd.v[10].w;
    let z_col = wd.v[11].xyz;
    let inverse_normal_attenuation = wd.v[11].w;
    let color_zc = wd.v[12].rgb;
    let alpha_zc = wd.v[12].w;
    let attenuation = on(wd.v[13].x);
    let has_normal_texture = on(wd.v[13].y);
    // Time is set in code: the still frame at zero.
    let time = 0.0;
    let uv_anim_control_params = vec2f(0.0);

    let vertex_to_camera = wd_to_camera(input.relative);

    // The vertex shader's UVs, flow offsets and far colour.
    let normal_uv = switch_group_and_tiling(input.uvs, wd.v[0]);
    let overlay_uv = switch_group_and_tiling(input.uvs, wd.v[1]);
    let flow_uv = switch_group_and_tiling(input.uvs, wd.v[2]);

    var flow_offset: vec4f;
    var flow_lerp: vec2f;
    flow_offset.x = (time * flow_params.x) % flow_params.y;
    flow_offset.y = (time * flow_params.x + flow_params.z) % flow_params.y;
    flow_lerp.x = abs(flow_params.z - flow_offset.x) * flow_params.w;

    flow_offset.z = (time * overlay_params.x) % overlay_params.y;
    flow_offset.w = (time * overlay_params.x + overlay_params.z) % overlay_params.y;
    flow_lerp.y = abs(overlay_params.z - flow_offset.z) * overlay_params.w;

    var scroll_uv = input.uvs.zw;
    scroll_uv.x += time * uv_anim_control_params[0];
    scroll_uv.y += time * uv_anim_control_params[1];
    scroll_uv.x *= diffuse_tiling1.x;
    scroll_uv.y *= diffuse_tiling1.y;

    var color = vec4f(diffuse_color1 * hdr_mul * input.colour.rgb, input.colour.a);
    if (attenuation) {
        color *= pow(abs(inverse_normal_attenuation - abs(dot(normalize(input.normal), vertex_to_camera))), normal_attenuation_power);
    }

    // Sampled up front: WGSL samples only where control flow is uniform.
    let flowmap = textureSample(wd_t0, wd_sampler, flow_uv).rg * -2.0 + 1.0;
    let flat_normal = vec3f(0.0, 0.0, 1.0);
    let normal_t0 = select(flat_normal, wd_uncompress_normal_map(textureSample(wd_t1, wd_sampler, normal_uv + flowmap * flow_offset.xx)), has_normal_texture);
    let normal_t1 = select(flat_normal, wd_uncompress_normal_map(textureSample(wd_t1, wd_sampler, normal_uv + flowmap * flow_offset.yy)), has_normal_texture);
    let overlay_map_t0 = textureSample(wd_t2, wd_sampler, overlay_uv + flowmap * flow_offset.zz);
    let overlay_map_t1 = textureSample(wd_t2, wd_sampler, overlay_uv + flowmap * flow_offset.ww);
    let scrolled_overlay = textureSample(wd_t2, wd_sampler, scroll_uv);

    var output: vec4f;
    let water_depth_opacity = water_color.a;

    // How far behind it the scene is, from the depth buffer: nothing close behind.
    let z_diff = 1000.0;

    if (z_diff < z_col.x) {
        output = vec4f(color_zc, alpha_zc);
    } else {
        let vertex_normal_ws = normalize(input.normal);

        // Sample normal map.
        var normal_ts = mix(normal_t0, normal_t1, flow_lerp.x);
        normal_ts = vec3f(normal_ts.xy * normal_intensity.xx, normal_ts.z);

        let normal_ws = normalize(wd_tangent_to_world(input, normal_ts));

        // overlay
        let overlay_map = mix(overlay_map_t0, overlay_map_t1, flow_lerp.y);

        // The reflection, its material: albedo one, the overlay masking it, the gloss and power as set, static. The
        // probes' influence on it is nought by default.
        var reflection: vec3f;
        {
            let specular_intensity = 1.0 - overlay_map.a;
            let glossiness = specular_power.z;
            let reflected_ws = reflect(-vertex_to_camera, normal_ws);
            // The static cube, absent: black, its sky mask one; the sky-only paraboloid by ReflectionFadeTarget (one).
            let static_reflection = vec3f(0.0);
            let sky_mask = 1.0;
            var reflected = static_reflection + wd_alonebarrier_sky_reflection(reflected_ws, normal_ws, glossiness) * sky_mask * 1.0;
            reflected *= wd_reflection_fresnel(normal_ws, vertex_to_camera, glossiness, reflectance.x);
            // Mask reflection by gloss
            reflected *= glossiness;
            // Mask reflection by specOcclusion
            reflected *= specular_intensity;
            reflected *= reflection_intensity;
            reflection = reflected;
        }

        // ComputeLighting: the sun's specular (specular one, LightSpecularIntensity one, set in code), unshadowed; its
        // diffuse term goes unused.
        let to_light = normalize(light.sun_direction.xyz);
        let incoming_light = wd_light.sun_front.rgb;
        let specular_term = incoming_light * wd_specular(normal_ws, vertex_to_camera, to_light, specular_power.x, reflectance.x, 1.0);

        let mix_diffuse = mix(water_color.rgb, overlay_map.rgb, overlay_map.a);
        output = vec4f(mix_diffuse + specular_term + reflection, water_depth_opacity + (1.0 - water_depth_opacity) * overlay_map.a);

        // ApplyFog: no fog here, but its ExposureScale.
        output = vec4f(output.rgb * wd_light.parameters.x, output.a);

        if (z_diff < z_col.y) {
            let blend_zc = (z_diff - z_col.x) * z_col.z;
            output = (1.0 - blend_zc) * vec4f(color_zc, alpha_zc) + blend_zc * output;
        }
    }

    output.a *= color.a;

    // ApplyFog's ExposureScale times ExposedWhitePointOverExposureScale (set in code: one over ExposureScale): one.
    let finalcolor = color * scrolled_overlay;

    let dist = dot(input.relative + scene.origin.xyz - scene.eye.xyz, scene.forward.xyz);
    var result: vec4f;
    if (dist > fade_dist.y) {
        result = finalcolor;
    } else if (dist < fade_dist.x) {
        result = output;
    } else {
        let blend = (fade_dist.y - dist) * fade_dist.z;
        result = (1.0 - blend) * finalcolor + blend * output;
    }
    return wd_output(result.rgb, result.a);
}
