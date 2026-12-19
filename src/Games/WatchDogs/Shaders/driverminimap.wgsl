// Watch Dogs' DriverMinimap: meta\mesh_driverminimap.fx, the minimap's buildings and ground, drawn unlit by
// its own hemisphere ambient and two fixed lights, opaque (AlphaBlendEnable False) and without the scene's exposure, as
// the game draws it into the minimap; ported line for line, with its variations as flags rather than defines
// (Rendering/WatchDogs/DriverMinimap.cs says which). The minimap modifier the game sets in code (MinimapModifier.fx)
// stands in as the world map, no transition running: TransitionParameters, TransitionRadius, the dot shading's gradient
// (MeshParams.w, DotParams.w) and OverlayColor are constants the mapping fills (TransitionParameters.zw nought: no dot
// shading). Left out: the fog of war's noise and its glitch (USE_FOGOFWARGLITCH: FogOfWarTexture, FogOfWarGlitchTexture,
// FogOfWarTimer and random[] are the engine's), the buildings' colours by ID (MODIFY_COLOR: BuildingIDDiffuseColors, set
// in code), MANUAL_SRGB's cheap encode (the viewer's target is linear) and the current-gen vertex path. Positions are
// the model's own (the viewer's relative position plus its origin). Put after common.wgsl.
//
// Constants (wd.v): 0 DiffuseUVTiling0, 1 DiffuseUVTiling1, 2 DiffuseColor and Opacity, 3 HemiSkyColor and UseUVs,
// 4 HemiGroundColor, 5 USE_DIFFUSETEXTURE0, USE_DIFFUSETEXTURE1, 6 TransitionParameters (set in code: the transition's
// centre, and the dot shading outside and inside its radius), 7 TransitionRadius, MeshParams.w (one over the dot
// shading's height gradient), DotParams.w (its offset) and FogOfWarGlitchTextureParam.x (the pattern's screen scale),
// all set in code, 8 OverlayColor (set in code).
// Textures: t0 DiffuseTexture0, t1 DiffuseTexture1.

// FogOfWar.inc.fx's IsInDotShading: the dot shading's share at a position, by its distance to the transition's centre.
fn wd_driverminimap_is_in_dot_shading(position: vec2f) -> f32 {
    var radius2 = wd.v[7].x;
    radius2 *= radius2;
    let center = wd.v[6].xy;
    let l = position - center;
    let distance2 = dot(l, l);

    let threshold = 400.0;
    let threshold2 = threshold * threshold;
    let u = smoothstep(-threshold2, threshold2, radius2 - distance2);
    return mix(wd.v[6].z, wd.v[6].w, u);
}

// FogOfWar.inc.fx's GetGlobalFadeout: dark beyond the map's edge.
fn wd_driverminimap_global_fadeout(position: vec2f) -> f32 {
    let fade_out_distance = 3400.0;
    let inv_distance2 = 1.0 / (fade_out_distance * fade_out_distance);
    return saturate((1.0 - saturate(dot(position, position) * inv_distance2)) * 4.0);
}

fn wd_shade(input: WdVaryings, front: bool) -> vec4f {
    let diffuse_color = wd.v[2].rgb;
    let opacity_constant = wd.v[2].w;
    let hemi_sky_color = wd.v[3].rgb;
    let use_uvs = on(wd.v[3].w);
    let hemi_ground_color = wd.v[4].rgb;
    let use_diffuse_texture0 = on(wd.v[5].x);
    let use_diffuse_texture1 = on(wd.v[5].y);
    let overlay_color = wd.v[8];
    let screen_pos = input.position.xy;

    // The vertex shader: the colours of both modes at the model's position.
    let position = input.relative + scene.origin.xyz;
    let normal_ws = input.normal;
    let inv_gradient = wd.v[7].y;
    let gradient_offset = wd.v[7].z;
    // The fog of war's noise is the engine's: none.
    let fog_of_war_rand = vec4f(0.0);
    var dot_shading_color = vec3f(saturate(position.z * inv_gradient) + gradient_offset);
    // Darkened by the fog of war times MeshParams.z: nothing, without it.
    dot_shading_color *= 1.0 - fog_of_war_rand.a;
    let world_map_color = diffuse_color;

    let o = vec2f(-4017.729, -5124.037);
    let f = vec2f(4073.523, 5132.181);
    var uvs = (position.xy - o) / (f - o);
    uvs.x = 1.0 - uvs.x + 1.5 / 2048.0;

    // Use only 64x64 texture
    var uv0 = (screen_pos / 64.0) * wd.v[0].xy;
    if (use_uvs) {
        uv0 = uvs;
    }
    // Use only 64x512 texture  8 frames in height direction 64x64*8
    let uv1 = (screen_pos * wd.v[7].w) * wd.v[1].xy;
    // Sampled up front: WGSL samples only where control flow is uniform.
    let diffuse0 = textureSample(wd_t0, wd_sampler, uv0);
    let diffuse1 = textureSample(wd_t1, wd_sampler, uv1);

    // kill if opacity is less than 0.5/255
    if (opacity_constant < 0.002) {
        discard;
    }

    let ambient = mix(hemi_ground_color, hemi_sky_color, normal_ws.z * 0.25 + 0.25);

    // Saturate two lights to give proper shading at every angle
    let light_dir = normalize(vec3f(0.0, -0.5, 0.2));
    let light_dir2 = normalize(vec3f(0.0, 1.0, -0.5));

    // Add the result of the two light together with the ambient
    let is_in_dot_shading = wd_driverminimap_is_in_dot_shading(position.xy);
    let opacity = 1.0 - (1.0 - is_in_dot_shading) * opacity_constant;
    let color = mix(world_map_color, dot_shading_color, is_in_dot_shading);
    var output = color * (ambient + saturate(dot(normal_ws, light_dir)) + saturate(dot(normal_ws, light_dir2)));
    var texture_color = vec3f(1.0);

    if (use_diffuse_texture0) {
        output *= diffuse0.rgb;
    }
    if (use_diffuse_texture1) {
        texture_color = diffuse1.rgb;
    }

    let dot_shading_albedo = saturate(color * texture_color);

    output = mix(output, dot_shading_albedo, is_in_dot_shading) * opacity_constant;

    output = mix(output, overlay_color.rgb, overlay_color.a);

    output *= wd_driverminimap_global_fadeout(position.xy);

    return wd_output(output, opacity);
}
