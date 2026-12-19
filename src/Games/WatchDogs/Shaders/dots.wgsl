// Watch Dogs' Dots: meta\mesh_dots.fx, the minimap's dot shading points, ported line for line. The game
// works it all out per vertex and adds a grey of that intensity (SrcBlend One, DestBlend One); the viewer works it out
// per pixel, from the same inputs, and adds it. Its intensity falls off with the distance to the camera (out to 10000)
// within the threshold its vertex carries in its position's spare component (positionExtraData, which the viewer's
// vertices lack: one, the full range, stands in), dims beyond the map's edge and is cut where the dot shading is off.
// The minimap modifier the game sets in code (MinimapModifier.fx) stands in as the dot shading on everywhere
// (TransitionParameters.zw one), so the dots show. Left out: the fog of war's noise that moves and dims the dots
// (FogOfWarTexture, FogOfWarTimer and random[] are the engine's), their depth forced to the near plane (drawn on top),
// and alpha to coverage. Unlit and without the scene's exposure, as the game draws it into the minimap. Positions are
// the model's own (the viewer's relative position plus its origin). Put after common.wgsl.
//
// Constants (wd.v): 0 TransitionParameters (set in code: the transition's centre, and the dot shading outside and
// inside its radius), 1 TransitionRadius and DotParams.z (how much the fog of war dims), set in code, and the threshold
// that stands in for positionExtraData / 255.
// Textures: none.

// FogOfWar.inc.fx's IsInDotShading: the dot shading's share at a position, by its distance to the transition's centre.
fn wd_dots_is_in_dot_shading(position: vec2f) -> f32 {
    var radius2 = wd.v[1].x;
    radius2 *= radius2;
    let center = wd.v[0].xy;
    let l = position - center;
    let distance2 = dot(l, l);

    let threshold = 400.0;
    let threshold2 = threshold * threshold;
    let u = smoothstep(-threshold2, threshold2, radius2 - distance2);
    return mix(wd.v[0].z, wd.v[0].w, u);
}

// FogOfWar.inc.fx's GetGlobalFadeout: dark beyond the map's edge.
fn wd_dots_global_fadeout(position: vec2f) -> f32 {
    let fade_out_distance = 3400.0;
    let inv_distance2 = 1.0 / (fade_out_distance * fade_out_distance);
    return saturate((1.0 - saturate(dot(position, position) * inv_distance2)) * 4.0);
}

fn wd_shade(input: WdVaryings, front: bool) -> vec4f {
    let fallof_distance = 10000.0;

    let position = input.relative + scene.origin.xyz;

    let is_in_dot_shading = wd_dots_is_in_dot_shading(position.xy);
    // The fog of war's noise is the engine's: none.
    let fog_of_war_rand = vec4f(0.0);

    let position_ws = position + fog_of_war_rand.xyz;
    let camera_to_vertex = position_ws - scene.eye.xyz;

    let threshold = saturate(wd.v[1].z);

    var l = saturate(length(camera_to_vertex) / fallof_distance);

    l = pow(l, 0.6);

    var alpha = saturate((threshold - l) / threshold);

    var intensity = alpha * 0.375;

    intensity *= 1.0 - fog_of_war_rand.a * wd.v[1].y;

    intensity *= wd_dots_global_fadeout(position_ws.xy);

    // Kill the vertex if alpha is zero
    alpha *= is_in_dot_shading;

    if (alpha == 0.0) {
        discard;
    }

    return wd_output(vec3f(intensity), 1.0);
}
