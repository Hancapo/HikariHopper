// Watch Dogs' WaterFlow: the colour pass of meta\mesh_waterflow.fx (AMBIENT, SUN, SAMPLE_SHADOW), ported
// line for line, with its variations as flags rather than defines (Rendering/WatchDogs/WaterFlow.cs says which): the
// flow map moving the normal map and the overlay at Time = 0 (set in code: the first cycle's offsets), the reflection
// (ProcessReflection of lighting.inc.fx, world static or dynamic) by its own fresnel, the sun through ForwardLighting's
// ComputeLighting and the ambient, blended by WaterColor's alpha (SrcAlpha, InvSrcAlpha). Left out: what reads the depth
// buffer (DEPTH_OPACITY's fade at the shore and DEPTH_MASK's border: the water stands in as deep), the distortion pass
// (DISTORTION: the screen's refraction), the raindrop ripples (a dry day), the vertex displacement, the custom cube
// reflection and the world's static cube (REFLECTION_STATIC samples the paraboloid's sky-only half for the part of the
// cube that holds sky: here the whole cube, at ReflectionFadeTarget one, set in code), the static cube transition, the
// scene's fog (ApplyFog keeps only its ExposureScale) and the extra lights' additive passes. DefaultAmbientProbesColour,
// set in code from the probes, stands in as the sky's ambient at the normal. Put after common.wgsl.
//
// Constants (wd.v): 0 NormalUVTiling1, 1 OverlayUVTiling, 2 MaskUVTiling, 3 FlowUVTiling, 4 FlowParams (speed, cycle,
// half cycle, one over it), 5 OverlayParams (the same), 6 WaterColor (colour, opacity), 7 ExtraParams (overlay
// intensity, mask distortion, refraction, refraction mask offset), 8 SpecularPower (power, a second one, both over 8192),
// 9 Reflectance and ReflectionIntensity, 10 NormalIntensity (normal, raindrop ripples), 11 OVERLAY, MASK,
// REFLECTION_STATIC and whether NormalTexture1 is there (a missing one reads flat, not white).
// Textures: t0 FlowTexture, t1 NormalTexture1, t2 OverlayTexture, t3 MaskTexture.

// ProcessReflection's paraboloid: the reflected vector stretched so the paraboloid's rim doesn't reflect black, then
// GetParaboloidReflection: for a dynamic reflection the upper half only, faded to black towards the rim the sharper the
// glossier (ComputeParaboloidProjectionTexCoords' fadeFactor); for a static one the sky-only half, whole. The map is the
// viewer's.
fn wd_waterflow_paraboloid_reflection(reflected_ws: vec3f, normal: vec3f, glossiness: f32, sky_only: bool) -> vec3f {
    // Stretch the outer part of the paraboloid to avoid black reflection
    let paraboloid_fade_start_z = 0.1;
    let paraboloid_fade_end_z = -0.3;
    let paraboloid_fade_z_range = paraboloid_fade_start_z - paraboloid_fade_end_z;
    let paraboloid_fade_max_z_offset = paraboloid_fade_z_range - paraboloid_fade_start_z;
    let paraboloid_stretch_amount = paraboloid_fade_max_z_offset * saturate((paraboloid_fade_start_z - reflected_ws.z) / paraboloid_fade_z_range);
    let paraboloid_reflected_ws = reflected_ws + vec3f(0.0, 0.0, paraboloid_stretch_amount * max(0.0, normal.z));

    let r = normalize(paraboloid_reflected_ws);
    // UV range is [-0.5,0.5] before the fade.
    let uv_length = length(r.xy) / max(2.0 + 2.0 * abs(r.z), 0.0001);
    let fade_mul_add = mix(vec2f(-2.0 / 0.9, 1.0 / 0.9), vec2f(-2.0 / 0.1, 1.0 / 0.1), glossiness);
    let fade_factor = saturate(uv_length * fade_mul_add.x + fade_mul_add.y);
    let reflection_sample = wd_environment(r, glossiness);

    var dynamic_reflection = vec3f(0.0);
    if (paraboloid_reflected_ws.z > 0.0 || sky_only) {
        dynamic_reflection = reflection_sample * select(fade_factor, 1.0, sky_only);
        // paraboloidIntensity is one.
    }
    return dynamic_reflection;
}

fn wd_shade(input: WdVaryings, front: bool) -> vec4f {
    let flow_params = wd.v[4];
    let overlay_params = wd.v[5];
    let water_color = wd.v[6];
    let extra_params = wd.v[7];
    let specular_power = wd.v[8];
    let reflectance = wd.v[9].xyz;
    let reflection_intensity = wd.v[9].w;
    let normal_intensity = wd.v[10].xy;
    let overlay = on(wd.v[11].x);
    let mask = on(wd.v[11].y);
    let reflection_static = on(wd.v[11].z);
    let has_normal_texture = on(wd.v[11].w);
    // Time is set in code: the still frame at zero.
    let time = 0.0;

    // The vertex shader's UVs and flow offsets.
    let normal_uv = switch_group_and_tiling(input.uvs, wd.v[0]);
    let overlay_uv = switch_group_and_tiling(input.uvs, wd.v[1]);
    let mask_uv = switch_group_and_tiling(input.uvs, wd.v[2]);
    let flow_uv = switch_group_and_tiling(input.uvs, wd.v[3]);

    var flow_offset: vec4f;
    var flow_lerp: vec2f;
    flow_offset.x = (time * flow_params.x) % flow_params.y;
    flow_offset.y = (time * flow_params.x + flow_params.z) % flow_params.y;
    flow_lerp.x = abs(flow_params.z - flow_offset.x) * flow_params.w;

    flow_offset.z = (time * overlay_params.x) % overlay_params.y;
    flow_offset.w = (time * overlay_params.x + overlay_params.z) % overlay_params.y;
    flow_lerp.y = abs(overlay_params.z - flow_offset.z) * overlay_params.w;

    // DEPTH_OPACITY's fade by the depth behind is left out.
    let water_depth_opacity = water_color.a;

    var flowmap = textureSample(wd_t0, wd_sampler, flow_uv).rg * -2.0 + 1.0;

    // Sample normal map.
    let flat_normal = vec3f(0.0, 0.0, 1.0);
    let normal_t0 = select(flat_normal, wd_uncompress_normal_map(textureSample(wd_t1, wd_sampler, normal_uv + flowmap * flow_offset.xx)), has_normal_texture);
    let normal_t1 = select(flat_normal, wd_uncompress_normal_map(textureSample(wd_t1, wd_sampler, normal_uv + flowmap * flow_offset.yy)), has_normal_texture);

    var normal_ts = mix(normal_t0, normal_t1, flow_lerp.x);
    normal_ts = vec3f(normal_ts.xy * normal_intensity.xx, normal_ts.z);

    let normal_ws = normalize(wd_tangent_to_world(input, normal_ts));

    // OVERLAY, with MASK: the mask's green holds the flow, its red the overlay.
    let mask_map = textureSample(wd_t3, wd_sampler, mask_uv + normal_ts.xy * extra_params.yy);
    if (mask) {
        flowmap *= mask_map.g;
    }

    let overlay_map_t0 = textureSample(wd_t2, wd_sampler, overlay_uv + flowmap * flow_offset.zz);
    let overlay_map_t1 = textureSample(wd_t2, wd_sampler, overlay_uv + flowmap * flow_offset.ww);
    var overlay_map = vec4f(0.0);
    if (overlay) {
        overlay_map = mix(overlay_map_t0, overlay_map_t1, flow_lerp.y);
        if (mask) {
            overlay_map.a *= mask_map.r;
        }
    }

    let vertex_to_camera_norm = wd_to_camera(input.relative);

    // The reflection, its material: albedo one, the overlay masking it, the gloss and power as set; dynamic unless
    // REFLECTION_STATIC. The probes' influence on it is nought by default.
    var reflection: vec3f;
    {
        let specular_intensity = 1.0 - overlay_map.a;
        let glossiness = specular_power.z;
        let reflected_ws = reflect(-vertex_to_camera_norm, normal_ws);
        var reflected = wd_waterflow_paraboloid_reflection(reflected_ws, normal_ws, glossiness, reflection_static);
        if (reflection_static) {
            // The static cube, absent: black, its sky mask one; the sky-only paraboloid by ReflectionFadeTarget (one).
            let static_reflection = vec3f(0.0);
            let sky_mask = 1.0;
            reflected = static_reflection + reflected * sky_mask * 1.0;
        }
        reflected *= wd_reflection_fresnel(normal_ws, vertex_to_camera_norm, glossiness, reflectance.x);
        // Mask reflection by gloss
        reflected *= glossiness;
        // Mask reflection by specOcclusion
        reflected *= specular_intensity;
        reflected *= reflection_intensity;

        let n_dot_v = 1.0 - saturate(dot(normal_ws, vertex_to_camera_norm));
        reflection = reflected * pow(n_dot_v, 5.0);
    }

    // ComputeLighting: the sun by facing and its specular (specular one, LightSpecularIntensity one, set in code); the
    // ambient term is nought (ambientOcclusion 0).
    let to_light = normalize(light.sun_direction.xyz);
    let n_dot_l = dot(normal_ws, to_light);
    let facing_attenuation = saturate(n_dot_l);
    let incoming_light = wd_light.sun_front.rgb * wd_sun_shadow(input.relative, normal_ws);
    var diffuse_term = incoming_light * facing_attenuation;
    let specular_term = incoming_light * wd_specular(normal_ws, vertex_to_camera_norm, to_light, specular_power.x, reflectance.x, 1.0);

    // DefaultAmbientProbesColour, set in code: the sky's ambient at the normal.
    let ambient = wd_ambient_sky_light(normal_ws, wd_light.ambient_sky.rgb, wd_light.ambient_ground.rgb);
    diffuse_term += ambient;

    let mix_diffuse = mix(water_color.rgb * ambient, overlay_map.rgb * diffuse_term * extra_params.xxx, overlay_map.a);
    var color = mix_diffuse + specular_term + reflection;

    // ApplyFog: no fog here, but its ExposureScale.
    color *= wd_light.parameters.x;

    return wd_output(color, water_depth_opacity);
}
