// WaterFlow runs two phases of the flow and overlay maps on the scene clock and blends by
// WaterColor's alpha. Shore fading and refraction are handled separately for open water.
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
float3 wd_waterflow_paraboloid_reflection(float3 reflected_ws, float3 normal, float glossiness, bool sky_only)
{
    // Stretch the outer part of the paraboloid to avoid black reflection
    float paraboloid_fade_start_z = 0.1;
    float paraboloid_fade_end_z = -0.3;
    float paraboloid_fade_z_range = paraboloid_fade_start_z - paraboloid_fade_end_z;
    float paraboloid_fade_max_z_offset = paraboloid_fade_z_range - paraboloid_fade_start_z;
    float paraboloid_stretch_amount = paraboloid_fade_max_z_offset * saturate((paraboloid_fade_start_z - reflected_ws.z) / paraboloid_fade_z_range);
    float3 paraboloid_reflected_ws = reflected_ws + float3(0.0, 0.0, paraboloid_stretch_amount * max(0.0, normal.z));

    float3 r = normalize(paraboloid_reflected_ws);
    // UV range is [-0.5,0.5] before the fade.
    float uv_length = length(r.xy) / max(2.0 + 2.0 * abs(r.z), 0.0001);
    float2 fade_mul_add = lerp(float2(-2.0 / 0.9, 1.0 / 0.9), float2(-2.0 / 0.1, 1.0 / 0.1), glossiness);
    float fade_factor = saturate(uv_length * fade_mul_add.x + fade_mul_add.y);
    float3 reflection_sample = wd_environment(r, glossiness);

    float3 dynamic_reflection = (float3)0.0;
    if (paraboloid_reflected_ws.z > 0.0 || sky_only) {
        dynamic_reflection = reflection_sample * (sky_only ? 1.0 : fade_factor);
        // paraboloidIntensity is one.
    }
    return dynamic_reflection;
}

float4 wd_shade(WdVaryings input, bool front)
{
    float4 flow_params = wd.v[4];
    float4 overlay_params = wd.v[5];
    float4 water_color = wd.v[6];
    float4 extra_params = wd.v[7];
    float4 specular_power = wd.v[8];
    float3 reflectance = wd.v[9].xyz;
    float reflection_intensity = wd.v[9].w;
    float2 normal_intensity = wd.v[10].xy;
    bool overlay = on(wd.v[11].x);
    bool mask = on(wd.v[11].y);
    bool reflection_static = on(wd.v[11].z);
    bool has_normal_texture = on(wd.v[11].w);
    float time = wd_light.parameters.w;

    // The vertex shader's UVs and flow offsets.
    float2 normal_uv = switch_group_and_tiling(input.uvs, wd.v[0]);
    float2 overlay_uv = switch_group_and_tiling(input.uvs, wd.v[1]);
    float2 mask_uv = switch_group_and_tiling(input.uvs, wd.v[2]);
    float2 flow_uv = switch_group_and_tiling(input.uvs, wd.v[3]);

    float4 flow_offset = (float4)0;
    float2 flow_lerp = (float2)0;
    flow_offset.x = (time * flow_params.x) % flow_params.y;
    flow_offset.y = (time * flow_params.x + flow_params.z) % flow_params.y;
    flow_lerp.x = abs(flow_params.z - flow_offset.x) * flow_params.w;

    flow_offset.z = (time * overlay_params.x) % overlay_params.y;
    flow_offset.w = (time * overlay_params.x + overlay_params.z) % overlay_params.y;
    flow_lerp.y = abs(overlay_params.z - flow_offset.z) * overlay_params.w;

    // DEPTH_OPACITY's fade by the depth behind is left out.
    float water_depth_opacity = water_color.a;

    float2 flowmap = wd_t0.Sample(wd_sampler, flow_uv).rg * -2.0 + 1.0;

    // Sample normal map.
    float3 flat_normal = float3(0.0, 0.0, 1.0);
    float3 normal_t0 = (has_normal_texture ? wd_uncompress_normal_map(wd_t1.Sample(wd_sampler, normal_uv + flowmap * flow_offset.xx)) : flat_normal);
    float3 normal_t1 = (has_normal_texture ? wd_uncompress_normal_map(wd_t1.Sample(wd_sampler, normal_uv + flowmap * flow_offset.yy)) : flat_normal);

    float3 normal_ts = lerp(normal_t0, normal_t1, flow_lerp.x);
    normal_ts = float3(normal_ts.xy * normal_intensity.xx, normal_ts.z);

    float3 normal_ws = normalize(wd_tangent_to_world(input, normal_ts));

    // OVERLAY, with MASK: the mask's green holds the flow, its red the overlay.
    float4 mask_map = wd_t3.Sample(wd_sampler, mask_uv + normal_ts.xy * extra_params.yy);
    if (mask) {
        flowmap *= mask_map.g;
    }

    float4 overlay_map_t0 = wd_t2.Sample(wd_sampler, overlay_uv + flowmap * flow_offset.zz);
    float4 overlay_map_t1 = wd_t2.Sample(wd_sampler, overlay_uv + flowmap * flow_offset.ww);
    float4 overlay_map = (float4)0.0;
    if (overlay) {
        overlay_map = lerp(overlay_map_t0, overlay_map_t1, flow_lerp.y);
        if (mask) {
            overlay_map.a *= mask_map.r;
        }
    }

    float3 vertex_to_camera_norm = wd_to_camera(input.relative);

    // The reflection, its material: albedo one, the overlay masking it, the gloss and power as set; dynamic unless
    // REFLECTION_STATIC. The probes' influence on it is nought by default.
    float3 reflection = (float3)0;
    {
        float specular_intensity = 1.0 - overlay_map.a;
        float glossiness = specular_power.z;
        float3 reflected_ws = reflect(-vertex_to_camera_norm, normal_ws);
        float3 reflected = wd_waterflow_paraboloid_reflection(reflected_ws, normal_ws, glossiness, reflection_static);
        if (reflection_static) {
            // The static cube, absent: black, its sky mask one; the sky-only paraboloid by ReflectionFadeTarget (one).
            float3 static_reflection = (float3)0.0;
            float sky_mask = 1.0;
            reflected = static_reflection + reflected * sky_mask * 1.0;
        }
        reflected *= wd_reflection_fresnel(normal_ws, vertex_to_camera_norm, glossiness, reflectance.x);
        // Mask reflection by gloss
        reflected *= glossiness;
        // Mask reflection by specOcclusion
        reflected *= specular_intensity;
        reflected *= reflection_intensity;

        float n_dot_v = 1.0 - saturate(dot(normal_ws, vertex_to_camera_norm));
        reflection = reflected * pow(n_dot_v, 5.0);
    }

    // ComputeLighting: the sun by facing and its specular (specular one, LightSpecularIntensity one, set in code); the
    // ambient term is nought (ambientOcclusion 0).
    float3 to_light = normalize(light.sun_direction.xyz);
    float n_dot_l = dot(normal_ws, to_light);
    float facing_attenuation = saturate(n_dot_l);
    float3 incoming_light = wd_light.sun_front.rgb * wd_sun_shadow(input.relative, normal_ws);
    float3 diffuse_term = incoming_light * facing_attenuation;
    float3 specular_term = incoming_light * wd_specular(normal_ws, vertex_to_camera_norm, to_light, specular_power.x, reflectance.x, 1.0);

    // DefaultAmbientProbesColour, set in code: the sky's ambient at the normal.
    float3 ambient = wd_ambient(normal_ws, wd_to_camera(input.relative), input.relative);
    diffuse_term += ambient;

    float3 mix_diffuse = lerp(water_color.rgb * ambient, overlay_map.rgb * diffuse_term * extra_params.xxx, overlay_map.a);
    float3 color = mix_diffuse + specular_term + reflection;

    // ApplyFog: no fog here, but its ExposureScale.
    color *= wd_light.parameters.x;

    return wd_output(color, water_depth_opacity);
}
