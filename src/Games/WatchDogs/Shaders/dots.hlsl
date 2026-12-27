// Watch Dogs' Dots: meta\mesh_dots.fx, the minimap's dot shading points, ported line for line. The game
// works it all out per vertex and adds a grey of that intensity (SrcBlend One, DestBlend One); the viewer works it out
// per pixel, from the same inputs, and adds it. Its intensity falls off with the distance to the camera (out to 10000)
// within the threshold its vertex carries in its position's spare component (positionExtraData, which the viewer's
// vertices lack: one, the full range, stands in), dims beyond the map's edge and is cut where the dot shading is off.
// The minimap modifier the game sets in code (MinimapModifier.fx) stands in as the dot shading on everywhere
// (TransitionParameters.zw one), so the dots show. Left out: the fog of war's noise that moves and dims the dots
// (FogOfWarTexture, FogOfWarTimer and random[] are the engine's), their depth forced to the near plane (drawn on top),
// and alpha to coverage. Unlit and without the scene's exposure, as the game draws it into the minimap. Positions are
// the model's own (the viewer's relative position plus its origin). Put after common.hlsl.
//
// Constants (wd.v): 0 TransitionParameters (set in code: the transition's centre, and the dot shading outside and
// inside its radius), 1 TransitionRadius and DotParams.z (how much the fog of war dims), set in code, and the threshold
// that stands in for positionExtraData / 255.
// Textures: none.

// FogOfWar.inc.fx's IsInDotShading: the dot shading's share at a position, by its distance to the transition's centre.
float wd_dots_is_in_dot_shading(float2 position)
{
    float radius2 = wd.v[1].x;
    radius2 *= radius2;
    float2 center = wd.v[0].xy;
    float2 l = position - center;
    float distance2 = dot(l, l);

    float threshold = 400.0;
    float threshold2 = threshold * threshold;
    float u = smoothstep(-threshold2, threshold2, radius2 - distance2);
    return lerp(wd.v[0].z, wd.v[0].w, u);
}

// FogOfWar.inc.fx's GetGlobalFadeout: dark beyond the map's edge.
float wd_dots_global_fadeout(float2 position)
{
    float fade_out_distance = 3400.0;
    float inv_distance2 = 1.0 / (fade_out_distance * fade_out_distance);
    return saturate((1.0 - saturate(dot(position, position) * inv_distance2)) * 4.0);
}

float4 wd_shade(WdVaryings input, bool front)
{
    float fallof_distance = 10000.0;

    float3 position = input.relative + scene.origin.xyz;

    float is_in_dot_shading = wd_dots_is_in_dot_shading(position.xy);
    // The fog of war's noise is the engine's: none.
    float4 fog_of_war_rand = (float4)0.0;

    float3 position_ws = position + fog_of_war_rand.xyz;
    float3 camera_to_vertex = position_ws - scene.eye.xyz;

    float threshold = saturate(wd.v[1].z);

    float l = saturate(length(camera_to_vertex) / fallof_distance);

    l = pow(l, 0.6);

    float alpha = saturate((threshold - l) / threshold);

    float intensity = alpha * 0.375;

    intensity *= 1.0 - fog_of_war_rand.a * wd.v[1].y;

    intensity *= wd_dots_global_fadeout(position_ws.xy);

    // Kill the vertex if alpha is zero
    alpha *= is_in_dot_shading;

    if (alpha == 0.0) {
        discard;
    }

    return wd_output((float3)intensity, 1.0);
}
