// WindowLight adds emissive windows over the facade. Merged walls supply window coordinates,
// colour and the unlit fraction from their building palette. Individual models use their material.
// Ceiling projection uses the world axes and the model pivot. Blackouts are not simulated.
//
// Constants (wd.v): 0 DiffuseTiling1, HDRMul and AmountOfUnlitWindows, 1 DiffuseColor1, 2 MaskTiling1 and LightsOffset,
// 3 LightIntensityCurveSel, 4 MASK_TEXTURE, ATTENUATION, VERTEX_COLOR, CEILINGS, 5 CeilingIntensity (intensity, fade
// distance, one over it) and CeilingTiling, 6 CeilingHeightParams (offset, then the bounds' bottom and top weights) and
// CeilingHeightSpacing, 7 CeilingRandomUvOffset.
// Textures: t0 DiffuseTexture1 (the windows' mask in green), t1 MaskTexture1 (a window's colour and random value per
// texel, read by point), t2 CeilingTexture.

// MaskTexture1's ColorPointWrap: the texel the coordinates fall in, wrapped.
float4 wd_windowlight_point(float2 uv)
{
    int2 size = (int2)(dimensions(wd_t1));
    int2 texel = clamp((int2)(floor(frac(uv) * (float2)size)), (int2)0, size - 1);
    return wd_t1.Load(int3(texel, 0));
}

float4 wd_shade(WdVaryings input, bool front)
{
    bool mask_texture = on(wd.v[4].x);
    bool attenuation = on(wd.v[4].y);
    bool vertex_color = on(wd.v[4].z);
    bool ceilings = on(wd.v[4].w);

    float3 position_ws = input.relative + scene.origin.xyz;
    float3 camera_position = scene.eye.xyz;
    float3 model_position = (float3)0.0;
    float3 normal_ws = normalize(input.normal);

    // The vertex stage.
    float2 uv = input.uvs.xy * wd.v[0].xy;

    // Window light mask texture UVs: MaskTexture1Size.zw is one over its size.
    float2 mask_texture1_size_zw = 1.0 / (float2)(dimensions(wd_t1));
    bool merged = input.building_tint.w > 0.5;
    float2 texel = (merged ? input.uvs.zw : uv * wd.v[2].xy + wd.v[2].zw);
    float2 mask_uv = texel * mask_texture1_size_zw;

    // Window light intensity attenuation
    float3 view_direction_ws = wd_to_camera(input.relative);
    float normal_attn = dot(normal_ws, view_direction_ws);

    // Fake ceilings: the next ceiling's height.
    float3 ceiling_height_params = wd.v[6].xyz;
    float ceiling_height_spacing = wd.v[6].w;
    // GeometryBBoxMin.z and GeometryBBoxMax.z: not given, nought.
    float ceiling_height_offset = ceiling_height_params.x + dot(ceiling_height_params.yz, float2(0.0, 0.0));
    float ceiling_height_ms = ceil((position_ws.z - ceiling_height_offset) / ceiling_height_spacing) * ceiling_height_spacing + ceiling_height_offset;
    float ceiling_height_ws = ceiling_height_ms + model_position.z;
    float ceiling_height_cs = ceiling_height_ws - camera_position.z;

    // Random UV displacement for current ceiling
    float2 random_offset = (frac(float2(0.84, 1.23) * ceiling_height_ws) - float2(0.5, 0.5)) * wd.v[7].x;

    // The building's rotation: the world matrix's, the identity.
    float2 rot_mat_x = float2(1.0, 0.0);
    float2 rot_mat_y = float2(0.0, 1.0);

    // Rotate vertex world position around the origin to align ceiling texture UVs with the building
    float3 ceiling_position_ws = float3(dot(position_ws.xy, rot_mat_x) + random_offset.x, dot(position_ws.xy, rot_mat_y) + random_offset.y,
        position_ws.z);
    // Rotate camera world position around the origin to align ceiling texture UVs with the building
    float3 camera_pos_ws = float3(dot(camera_position.xy, rot_mat_x) + random_offset.x, dot(camera_position.xy, rot_mat_y) + random_offset.y,
        camera_position.z);

    // Calculate window plane used to calculate distance fade
    float2 ceiling_fade_plane_normal = float2(dot(-normal_ws.xy, rot_mat_x), dot(-normal_ws.xy, rot_mat_y));
    float3 ceiling_fade_plane = float3(ceiling_fade_plane_normal, -dot(ceiling_position_ws.xy, ceiling_fade_plane_normal));

    // Fade params
    float height_fade_start = 20.0;
    float height_fade_end = 40.0;
    float distance_fade_start = 50.0;
    float distance_fade_end = 100.0;
    float2 height_fade_mad = float2(-1.0 / (height_fade_end - height_fade_start), height_fade_end / (height_fade_end - height_fade_start));
    float distance_fade_start2 = distance_fade_start * distance_fade_start;
    float distance_fade_end2 = distance_fade_end * distance_fade_end;
    float2 distance_fade_mad = float2(-1.0 / (distance_fade_end2 - distance_fade_start2), distance_fade_end2 / (distance_fade_end2 - distance_fade_start2));

    // Calculate height fade
    float ceiling_fade = min(position_ws.z - camera_position.z, saturate(ceiling_height_cs * height_fade_mad.x + height_fade_mad.y));
    // Calculate distance fade
    float2 distance_vect = model_position.xy - camera_position.xy;
    float distance2 = dot(distance_vect, distance_vect);
    ceiling_fade = min(ceiling_fade, saturate(distance2 * distance_fade_mad.x + distance_fade_mad.y));

    // The pixel stage. Calculate intersection of view vector with ceiling plane
    float3 camera_to_point_ws = normalize(ceiling_position_ws - camera_pos_ws);
    float d = (camera_to_point_ws.z == 0.0 ? 0.0 : ceiling_height_cs / camera_to_point_ws.z);
    float2 intersection_point = camera_pos_ws.xy + camera_to_point_ws.xy * d;

    // Sample before branching so the texture gradients are defined.
    float4 mask_sample = wd_windowlight_point(mask_uv);
    float4 diffuse_sample = wd_t0.Sample(wd_sampler, uv);
    float4 ceiling_sample = wd_t2.Sample(wd_sampler, intersection_point * wd.v[5].w);

    // Per-window color and random value
    float3 window_color = float3(1.0, 1.0, 1.0);
    float window_random_value = 0.0;
    if (mask_texture) {
        // When using a mask texture, window color and random value come from the texture
        window_color = mask_sample.rgb;
        window_random_value = mask_sample.a;
    } else if (vertex_color && !merged) {
        // For mesh buildings not done with the building tool, window color come from the vertex color
        window_color = input.colour.rgb * wd.v[1].rgb * wd.v[0].z;
    }

    float amount_of_unlit_windows = (merged ? input.colour.a : wd.v[0].w);
    float hdr_mul = (merged ? 1.0 : wd.v[0].z);
    float3 diffuse_color1 = (merged ? input.building_tint.rgb : wd.v[1].rgb);

    // Window mask is in the green channel of the diffuse texture
    float4 final_color = float4(window_color, 1.0);
    final_color *= diffuse_sample.gggg;

    float4 global_lights_intensity = wd_light.city_lights;
    float light_intensity_bias = frac(window_random_value) + amount_of_unlit_windows;
    float global_light_intensity = dot(global_lights_intensity, wd.v[3]);
    final_color = float4(final_color.rgb * smoothstep(0.001, 0.05, global_light_intensity - light_intensity_bias), final_color.a);
    if (mask_texture && window_random_value > 0.2 && window_random_value < 0.7) {
        float cycle = abs(frac((wd_light.sun_hour.w / 24.0 + window_random_value - 0.5) * 4.0) * 2.0 - 1.0);
        final_color = float4(final_color.rgb * smoothstep(0.2, 0.201, cycle), final_color.a);
    }

    // Fake ceilings
    if (ceilings && !merged) {
        float ceiling_fade_factor = saturate(ceiling_fade);
        // Calculate distance fade
        float distance_to_window = dot(float3(intersection_point, 1.0), ceiling_fade_plane);
        float distance_fade_factor = saturate((wd.v[5].y - distance_to_window) * wd.v[5].z);
        ceiling_fade_factor *= distance_fade_factor * distance_fade_factor;

        // Fetch ceiling texture and apply with interpolated fade factor
        float3 ceiling_color = ceiling_sample.rgb * wd.v[5].x;
        final_color = float4(final_color.rgb * (ceiling_color * ceiling_fade_factor + 1.0), final_color.a);
    }

    if (!vertex_color || merged) {
        final_color = float4(final_color.rgb * diffuse_color1 * hdr_mul, final_color.a);
    }

    if (attenuation && !merged) {
        final_color *= saturate(normal_attn);
    }

    // ApplyFog with no fog: by ExposureScale.
    float3 rgb = final_color.rgb * wd_light.parameters.x;

    // Added (One, One): its alpha unused.
    return wd_output(rgb, 1.0);
}
