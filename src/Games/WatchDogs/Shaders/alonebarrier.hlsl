// AloneBarrier uses the animated flow and overlay maps nearby and an emissive overlay at
// a distance. Collision highlights and static cube transitions are omitted.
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
float3 wd_alonebarrier_sky_reflection(float3 reflected_ws, float3 normal, float glossiness)
{
    // Stretch the outer part of the paraboloid to avoid black reflection
    float paraboloid_fade_start_z = 0.1;
    float paraboloid_fade_end_z = -0.3;
    float paraboloid_fade_z_range = paraboloid_fade_start_z - paraboloid_fade_end_z;
    float paraboloid_fade_max_z_offset = paraboloid_fade_z_range - paraboloid_fade_start_z;
    float paraboloid_stretch_amount = paraboloid_fade_max_z_offset * saturate((paraboloid_fade_start_z - reflected_ws.z) / paraboloid_fade_z_range);
    float3 paraboloid_reflected_ws = reflected_ws + float3(0.0, 0.0, paraboloid_stretch_amount * max(0.0, normal.z));
    return wd_environment(normalize(paraboloid_reflected_ws), glossiness);
}

float4 wd_shade(WdVaryings input, bool front)
{
    float4 flow_params = wd.v[3];
    float4 overlay_params = wd.v[4];
    float4 water_color = wd.v[5];
    float4 specular_power = wd.v[6];
    float3 reflectance = wd.v[7].xyz;
    float reflection_intensity = wd.v[7].w;
    float2 normal_intensity = wd.v[8].xy;
    float2 diffuse_tiling1 = wd.v[8].zw;
    float3 diffuse_color1 = wd.v[9].rgb;
    float hdr_mul = wd.v[9].w;
    float3 fade_dist = wd.v[10].xyz;
    float normal_attenuation_power = wd.v[10].w;
    float3 z_col = wd.v[11].xyz;
    float inverse_normal_attenuation = wd.v[11].w;
    float3 color_zc = wd.v[12].rgb;
    float alpha_zc = wd.v[12].w;
    bool attenuation = on(wd.v[13].x);
    bool has_normal_texture = on(wd.v[13].y);
    float time = wd_light.parameters.w;
    float2 uv_anim_control_params = wd.v[14].xy;

    float3 vertex_to_camera = wd_to_camera(input.relative);

    // The vertex shader's UVs, flow offsets and far colour.
    float2 normal_uv = switch_group_and_tiling(input.uvs, wd.v[0]);
    float2 overlay_uv = switch_group_and_tiling(input.uvs, wd.v[1]);
    float2 flow_uv = switch_group_and_tiling(input.uvs, wd.v[2]);

    float4 flow_offset = (float4)0;
    float2 flow_lerp = (float2)0;
    flow_offset.x = (time * flow_params.x) % flow_params.y;
    flow_offset.y = (time * flow_params.x + flow_params.z) % flow_params.y;
    flow_lerp.x = abs(flow_params.z - flow_offset.x) * flow_params.w;

    flow_offset.z = (time * overlay_params.x) % overlay_params.y;
    flow_offset.w = (time * overlay_params.x + overlay_params.z) % overlay_params.y;
    flow_lerp.y = abs(overlay_params.z - flow_offset.z) * overlay_params.w;

    float2 scroll_uv = input.uvs.zw;
    scroll_uv.x += time * uv_anim_control_params[0];
    scroll_uv.y += time * uv_anim_control_params[1];
    scroll_uv.x *= diffuse_tiling1.x;
    scroll_uv.y *= diffuse_tiling1.y;

    float4 color = float4(diffuse_color1 * hdr_mul * input.colour.rgb, input.colour.a);
    if (attenuation) {
        color *= pow(abs(inverse_normal_attenuation - abs(dot(normalize(input.normal), vertex_to_camera))), normal_attenuation_power);
    }

    // Sample before branching so the texture gradients are defined.
    float2 flowmap = wd_t0.Sample(wd_sampler, flow_uv).rg * -2.0 + 1.0;
    float3 flat_normal = float3(0.0, 0.0, 1.0);
    float3 normal_t0 = (has_normal_texture ? wd_uncompress_normal_map(wd_t1.Sample(wd_sampler, normal_uv + flowmap * flow_offset.xx)) : flat_normal);
    float3 normal_t1 = (has_normal_texture ? wd_uncompress_normal_map(wd_t1.Sample(wd_sampler, normal_uv + flowmap * flow_offset.yy)) : flat_normal);
    float4 overlay_map_t0 = wd_t2.Sample(wd_sampler, overlay_uv + flowmap * flow_offset.zz);
    float4 overlay_map_t1 = wd_t2.Sample(wd_sampler, overlay_uv + flowmap * flow_offset.ww);
    float4 scrolled_overlay = wd_t2.Sample(wd_sampler, scroll_uv);

    float4 output = (float4)0;
    float water_depth_opacity = water_color.a;

    // How far behind it the scene is, from the depth buffer: nothing close behind.
    float z_diff = 1000.0;

    if (z_diff < z_col.x) {
        output = float4(color_zc, alpha_zc);
    } else {
        float3 vertex_normal_ws = normalize(input.normal);

        // Sample normal map.
        float3 normal_ts = lerp(normal_t0, normal_t1, flow_lerp.x);
        normal_ts = float3(normal_ts.xy * normal_intensity.xx, normal_ts.z);

        float3 normal_ws = normalize(wd_tangent_to_world(input, normal_ts));

        // overlay
        float4 overlay_map = lerp(overlay_map_t0, overlay_map_t1, flow_lerp.y);

        // The reflection, its material: albedo one, the overlay masking it, the gloss and power as set, static. The
        // probes' influence on it is nought by default.
        float3 reflection = (float3)0;
        {
            float specular_intensity = 1.0 - overlay_map.a;
            float glossiness = specular_power.z;
            float3 reflected_ws = reflect(-vertex_to_camera, normal_ws);
            // The static cube, absent: black, its sky mask one; the sky-only paraboloid by ReflectionFadeTarget (one).
            float3 static_reflection = (float3)0.0;
            float sky_mask = 1.0;
            float3 reflected = static_reflection + wd_alonebarrier_sky_reflection(reflected_ws, normal_ws, glossiness) * sky_mask * 1.0;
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
        float3 to_light = normalize(light.sun_direction.xyz);
        float3 incoming_light = wd_light.sun_front.rgb;
        float3 specular_term = incoming_light * wd_specular(normal_ws, vertex_to_camera, to_light, specular_power.x, reflectance.x, 1.0);

        float3 mix_diffuse = lerp(water_color.rgb, overlay_map.rgb, overlay_map.a);
        output = float4(mix_diffuse + specular_term + reflection, water_depth_opacity + (1.0 - water_depth_opacity) * overlay_map.a);

        // ApplyFog: no fog here, but its ExposureScale.
        output = float4(output.rgb * wd_light.parameters.x, output.a);

        if (z_diff < z_col.y) {
            float blend_zc = (z_diff - z_col.x) * z_col.z;
            output = (1.0 - blend_zc) * float4(color_zc, alpha_zc) + blend_zc * output;
        }
    }

    output.a *= color.a;

    // ApplyFog's ExposureScale times ExposedWhitePointOverExposureScale (set in code: one over ExposureScale): one.
    float4 finalcolor = color * scrolled_overlay;

    float dist = dot(input.relative + scene.origin.xyz - scene.eye.xyz, scene.forward.xyz);
    float4 result = (float4)0;
    if (dist > fade_dist.y) {
        result = finalcolor;
    } else if (dist < fade_dist.x) {
        result = output;
    } else {
        float blend = (fade_dist.y - dist) * fade_dist.z;
        result = (1.0 - blend) * finalcolor + blend * output;
    }
    return wd_output(result.rgb, result.a);
}
