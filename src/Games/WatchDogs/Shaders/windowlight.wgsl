// Watch Dogs' WindowLight: the colour pass of meta\mesh_windowlight.fx for a single model drawn with its own
// material (no INSTANCING, so not a building tool facade: neither IS_BUILDING nor IS_LOW_RES_BUILDING), with the vertex
// stage's values worked per pixel, ported line for line, with its variations as flags rather than defines
// (Rendering/WatchDogs/WindowLight.cs says which). Its technique adds it (One, One), so its alpha goes out as one; its
// colour goes out by ExposureScale as ApplyFog's pre-lerped fog leaves it with no fog. The lights are shown on, as at night:
// GlobalLightsIntensity (set in code) full on every curve, the electric power full (ELECTRIC_MATERIAL, ELECTRIC_MESH leave
// the colour as it is), and the mask's random windows' on-off cycle by TimeOfDay left on. The model stands at its own
// origin, unrotated (its world matrix the identity), which the fake ceilings (CEILINGS) take their heights, the fade
// with distance and their axes from; their base height (CeilingHeightParams.yz) picks from the mesh's bounds, which the
// viewer doesn't give: the pivot height stands in. Its vertex stage's pull towards the camera, against z-fighting with
// the building under it, is the shared vertex stage's (WindowLight.cs sets it). Left out: the fog, the low-res buildings'
// palette and batches, the paraboloid reflection, TEXTURE_ERROR's flashing and debug outputs. WindowVariations and its
// random colours aren't read by the shader. Put after common.wgsl.
//
// Constants (wd.v): 0 DiffuseTiling1, HDRMul and AmountOfUnlitWindows, 1 DiffuseColor1, 2 MaskTiling1 and LightsOffset,
// 3 LightIntensityCurveSel, 4 MASK_TEXTURE, ATTENUATION, VERTEX_COLOR, CEILINGS, 5 CeilingIntensity (intensity, fade
// distance, one over it) and CeilingTiling, 6 CeilingHeightParams (offset, then the bounds' bottom and top weights) and
// CeilingHeightSpacing, 7 CeilingRandomUvOffset.
// Textures: t0 DiffuseTexture1 (the windows' mask in green), t1 MaskTexture1 (a window's colour and random value per
// texel, read by point), t2 CeilingTexture.

// MaskTexture1's ColorPointWrap: the texel the coordinates fall in, wrapped.
fn wd_windowlight_point(uv: vec2f) -> vec4f {
    let size = vec2i(textureDimensions(wd_t1));
    let texel = clamp(vec2i(floor(fract(uv) * vec2f(size))), vec2i(0), size - 1);
    return textureLoad(wd_t1, texel, 0);
}

fn wd_shade(input: WdVaryings, front: bool) -> vec4f {
    let mask_texture = on(wd.v[4].x);
    let attenuation = on(wd.v[4].y);
    let vertex_color = on(wd.v[4].z);
    let ceilings = on(wd.v[4].w);

    // The world as the model's own space (worldMatrix the identity).
    let position_ws = input.relative;
    let camera_position = scene.eye.xyz - scene.origin.xyz;
    let model_position = vec3f(0.0);
    let normal_ws = normalize(input.normal);

    // The vertex stage.
    let uv = input.uvs.xy * wd.v[0].xy;

    // Window light mask texture UVs: MaskTexture1Size.zw is one over its size.
    let mask_texture1_size_zw = 1.0 / vec2f(textureDimensions(wd_t1));
    let mask_uv = uv * mask_texture1_size_zw * wd.v[2].xy + wd.v[2].zw * mask_texture1_size_zw;

    // Window light intensity attenuation
    let view_direction_ws = wd_to_camera(input.relative);
    let normal_attn = dot(normal_ws, view_direction_ws);

    // Fake ceilings: the next ceiling's height.
    let ceiling_height_params = wd.v[6].xyz;
    let ceiling_height_spacing = wd.v[6].w;
    // GeometryBBoxMin.z and GeometryBBoxMax.z: not given, nought.
    let ceiling_height_offset = ceiling_height_params.x + dot(ceiling_height_params.yz, vec2f(0.0, 0.0));
    let ceiling_height_ms = ceil((position_ws.z - ceiling_height_offset) / ceiling_height_spacing) * ceiling_height_spacing + ceiling_height_offset;
    let ceiling_height_ws = ceiling_height_ms + model_position.z;
    let ceiling_height_cs = ceiling_height_ws - camera_position.z;

    // Random UV displacement for current ceiling
    let random_offset = (fract(vec2f(0.84, 1.23) * ceiling_height_ws) - vec2f(0.5, 0.5)) * wd.v[7].x;

    // The building's rotation: the world matrix's, the identity.
    let rot_mat_x = vec2f(1.0, 0.0);
    let rot_mat_y = vec2f(0.0, 1.0);

    // Rotate vertex world position around the origin to align ceiling texture UVs with the building
    let ceiling_position_ws = vec3f(dot(position_ws.xy, rot_mat_x) + random_offset.x, dot(position_ws.xy, rot_mat_y) + random_offset.y,
        position_ws.z);
    // Rotate camera world position around the origin to align ceiling texture UVs with the building
    let camera_pos_ws = vec3f(dot(camera_position.xy, rot_mat_x) + random_offset.x, dot(camera_position.xy, rot_mat_y) + random_offset.y,
        camera_position.z);

    // Calculate window plane used to calculate distance fade
    let ceiling_fade_plane_normal = vec2f(dot(-normal_ws.xy, rot_mat_x), dot(-normal_ws.xy, rot_mat_y));
    let ceiling_fade_plane = vec3f(ceiling_fade_plane_normal, -dot(ceiling_position_ws.xy, ceiling_fade_plane_normal));

    // Fade params
    let height_fade_start = 20.0;
    let height_fade_end = 40.0;
    let distance_fade_start = 50.0;
    let distance_fade_end = 100.0;
    let height_fade_mad = vec2f(-1.0 / (height_fade_end - height_fade_start), height_fade_end / (height_fade_end - height_fade_start));
    let distance_fade_start2 = distance_fade_start * distance_fade_start;
    let distance_fade_end2 = distance_fade_end * distance_fade_end;
    let distance_fade_mad = vec2f(-1.0 / (distance_fade_end2 - distance_fade_start2), distance_fade_end2 / (distance_fade_end2 - distance_fade_start2));

    // Calculate height fade
    var ceiling_fade = min(position_ws.z - camera_position.z, saturate(ceiling_height_cs * height_fade_mad.x + height_fade_mad.y));
    // Calculate distance fade
    let distance_vect = model_position.xy - camera_position.xy;
    let distance2 = dot(distance_vect, distance_vect);
    ceiling_fade = min(ceiling_fade, saturate(distance2 * distance_fade_mad.x + distance_fade_mad.y));

    // The pixel stage. Calculate intersection of view vector with ceiling plane
    let camera_to_point_ws = normalize(ceiling_position_ws - camera_pos_ws);
    let d = select(ceiling_height_cs / camera_to_point_ws.z, 0.0, camera_to_point_ws.z == 0.0);
    let intersection_point = camera_pos_ws.xy + camera_to_point_ws.xy * d;

    // Sampled up front: WGSL samples only where control flow is uniform.
    let mask_sample = wd_windowlight_point(mask_uv);
    let diffuse_sample = textureSample(wd_t0, wd_sampler, uv);
    let ceiling_sample = textureSample(wd_t2, wd_sampler, intersection_point * wd.v[5].w);

    // Per-window color and random value
    var window_color = vec3f(1.0, 1.0, 1.0);
    var window_random_value = 0.0;
    if (mask_texture) {
        // When using a mask texture, window color and random value come from the texture
        window_color = mask_sample.rgb;
        window_random_value = mask_sample.a;
    } else if (vertex_color) {
        // For mesh buildings not done with the building tool, window color come from the vertex color
        window_color = input.colour.rgb * wd.v[1].rgb * wd.v[0].z;
    }

    let amount_of_unlit_windows = wd.v[0].w;
    let hdr_mul = wd.v[0].z;
    let diffuse_color1 = wd.v[1].rgb;

    // Window mask is in the green channel of the diffuse texture
    var final_color = vec4f(window_color, 1.0);
    final_color *= diffuse_sample.gggg;

    // Window lights turn-on/turn-off animation using light intensity curve: GlobalLightsIntensity is set in code, here
    // the night's, every curve full on.
    let global_lights_intensity = vec4f(1.0);
    let light_intensity_bias = fract(window_random_value) + amount_of_unlit_windows;
    let global_light_intensity = dot(global_lights_intensity, wd.v[3]);
    final_color = vec4f(final_color.rgb * smoothstep(0.001, 0.05, global_light_intensity - light_intensity_bias), final_color.a);

    // Fake ceilings
    if (ceilings) {
        var ceiling_fade_factor = saturate(ceiling_fade);
        // Calculate distance fade
        let distance_to_window = dot(vec3f(intersection_point, 1.0), ceiling_fade_plane);
        let distance_fade_factor = saturate((wd.v[5].y - distance_to_window) * wd.v[5].z);
        ceiling_fade_factor *= distance_fade_factor * distance_fade_factor;

        // Fetch ceiling texture and apply with interpolated fade factor
        let ceiling_color = ceiling_sample.rgb * wd.v[5].x;
        final_color = vec4f(final_color.rgb * (ceiling_color * ceiling_fade_factor + 1.0), final_color.a);
    }

    if (!vertex_color) {
        final_color = vec4f(final_color.rgb * diffuse_color1 * hdr_mul, final_color.a);
    }

    if (attenuation) {
        final_color *= normal_attn;
    }

    // ApplyFog with no fog: by ExposureScale.
    let rgb = final_color.rgb * wd_light.parameters.x;

    // Added (One, One): its alpha unused.
    return wd_output(rgb, 1.0);
}
