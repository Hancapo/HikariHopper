// Watch Dogs' DriverMinimap: meta\mesh_driverminimap.fx, the minimap's buildings and ground, drawn unlit by
// its own hemisphere ambient and two fixed lights, opaque (AlphaBlendEnable False) and without the scene's exposure, as
// the game draws it into the minimap; ported line for line, with its variations as flags rather than defines
// (Rendering/WatchDogs/DriverMinimap.cs says which). The minimap modifier the game sets in code (MinimapModifier.fx)
// stands in as the world map, no transition running: TransitionParameters, TransitionRadius, the dot shading's gradient
// (MeshParams.w, DotParams.w) and OverlayColor are constants the mapping fills (TransitionParameters.zw nought: no dot
// shading). Left out: the fog of war's noise and its glitch (USE_FOGOFWARGLITCH: FogOfWarTexture, FogOfWarGlitchTexture,
// FogOfWarTimer and random[] are the engine's), the buildings' colours by ID (MODIFY_COLOR: BuildingIDDiffuseColors, set
// in code), MANUAL_SRGB's cheap encode (the viewer's target is linear) and the current-gen vertex path. Positions are
// the model's own (the viewer's relative position plus its origin). Put after common.hlsl.
//
// Constants (wd.v): 0 DiffuseUVTiling0, 1 DiffuseUVTiling1, 2 DiffuseColor and Opacity, 3 HemiSkyColor and UseUVs,
// 4 HemiGroundColor, 5 USE_DIFFUSETEXTURE0, USE_DIFFUSETEXTURE1, 6 TransitionParameters (set in code: the transition's
// centre, and the dot shading outside and inside its radius), 7 TransitionRadius, MeshParams.w (one over the dot
// shading's height gradient), DotParams.w (its offset) and FogOfWarGlitchTextureParam.x (the pattern's screen scale),
// all set in code, 8 OverlayColor (set in code).
// Textures: t0 DiffuseTexture0, t1 DiffuseTexture1.

// FogOfWar.inc.fx's IsInDotShading: the dot shading's share at a position, by its distance to the transition's centre.
float wd_driverminimap_is_in_dot_shading(float2 position)
{
    float radius2 = wd.v[7].x;
    radius2 *= radius2;
    float2 center = wd.v[6].xy;
    float2 l = position - center;
    float distance2 = dot(l, l);

    float threshold = 400.0;
    float threshold2 = threshold * threshold;
    float u = smoothstep(-threshold2, threshold2, radius2 - distance2);
    return lerp(wd.v[6].z, wd.v[6].w, u);
}

// FogOfWar.inc.fx's GetGlobalFadeout: dark beyond the map's edge.
float wd_driverminimap_global_fadeout(float2 position)
{
    float fade_out_distance = 3400.0;
    float inv_distance2 = 1.0 / (fade_out_distance * fade_out_distance);
    return saturate((1.0 - saturate(dot(position, position) * inv_distance2)) * 4.0);
}

float4 wd_shade(WdVaryings input, bool front)
{
    float3 diffuse_color = wd.v[2].rgb;
    float opacity_constant = wd.v[2].w;
    float3 hemi_sky_color = wd.v[3].rgb;
    bool use_uvs = on(wd.v[3].w);
    float3 hemi_ground_color = wd.v[4].rgb;
    bool use_diffuse_texture0 = on(wd.v[5].x);
    bool use_diffuse_texture1 = on(wd.v[5].y);
    float4 overlay_color = wd.v[8];
    float2 screen_pos = input.position.xy;

    // The vertex shader: the colours of both modes at the model's position.
    float3 position = input.relative + scene.origin.xyz;
    float3 normal_ws = input.normal;
    float inv_gradient = wd.v[7].y;
    float gradient_offset = wd.v[7].z;
    // The fog of war's noise is the engine's: none.
    float4 fog_of_war_rand = (float4)0.0;
    float3 dot_shading_color = (float3)(saturate(position.z * inv_gradient) + gradient_offset);
    // Darkened by the fog of war times MeshParams.z: nothing, without it.
    dot_shading_color *= 1.0 - fog_of_war_rand.a;
    float3 world_map_color = diffuse_color;

    float2 o = float2(-4017.729, -5124.037);
    float2 f = float2(4073.523, 5132.181);
    float2 uvs = (position.xy - o) / (f - o);
    uvs.x = 1.0 - uvs.x + 1.5 / 2048.0;

    // Use only 64x64 texture
    float2 uv0 = (screen_pos / 64.0) * wd.v[0].xy;
    if (use_uvs) {
        uv0 = uvs;
    }
    // Use only 64x512 texture  8 frames in height direction 64x64*8
    float2 uv1 = (screen_pos * wd.v[7].w) * wd.v[1].xy;
    // Sample before branching so the texture gradients are defined.
    float4 diffuse0 = wd_t0.Sample(wd_sampler, uv0);
    float4 diffuse1 = wd_t1.Sample(wd_sampler, uv1);

    // kill if opacity is less than 0.5/255
    if (opacity_constant < 0.002) {
        discard;
    }

    float3 ambient = lerp(hemi_ground_color, hemi_sky_color, normal_ws.z * 0.25 + 0.25);

    // Saturate two lights to give proper shading at every angle
    float3 light_dir = normalize(float3(0.0, -0.5, 0.2));
    float3 light_dir2 = normalize(float3(0.0, 1.0, -0.5));

    // Add the result of the two light together with the ambient
    float is_in_dot_shading = wd_driverminimap_is_in_dot_shading(position.xy);
    float opacity = 1.0 - (1.0 - is_in_dot_shading) * opacity_constant;
    float3 color = lerp(world_map_color, dot_shading_color, is_in_dot_shading);
    float3 output = color * (ambient + saturate(dot(normal_ws, light_dir)) + saturate(dot(normal_ws, light_dir2)));
    float3 texture_color = (float3)1.0;

    if (use_diffuse_texture0) {
        output *= diffuse0.rgb;
    }
    if (use_diffuse_texture1) {
        texture_color = diffuse1.rgb;
    }

    float3 dot_shading_albedo = saturate(color * texture_color);

    output = lerp(output, dot_shading_albedo, is_in_dot_shading) * opacity_constant;

    output = lerp(output, overlay_color.rgb, overlay_color.a);

    output *= wd_driverminimap_global_fadeout(position.xy);

    return wd_output(output, opacity);
}
