// What The Witness' sea and its pools share: the scene behind them, bent by their waves. Put after Witness/common.wgsl
// and World/water_common.wgsl.

struct WitnessBehind {
    colour: vec3f,
    // How far behind the surface it is, along the view.
    gap: f32,
};

fn witness_screen(input: WitnessVaryings) -> vec2f {
    return input.position.xy / water_viewport();
}

// The view's depth at a place on the screen.
fn witness_depth(screen: vec2f) -> f32 {
    return min(water_view_distance(water_depth_at(vec2i(saturate(screen) * water_viewport()))), 1e5);
}

fn witness_behind(screen: vec2f, normal: vec3f, depth: f32) -> WitnessBehind {
    let slope = vec2f(-dot(normal.xy, scene.up.xy), dot(normal.xy, scene.right.xy));
    var behind = witness_depth(screen);
    var bend = vec2f(0.0);
    for (var i = 0; i < 2; i++) {
        let trial = 0.2 * saturate((behind - depth) / max(0.25 * depth, 4.0)) * slope;
        let there = witness_depth(screen + trial);
        if (there < depth) {
            bend = vec2f(0.0);
        } else {
            bend = trial;
            behind = there;
        }
    }
    return WitnessBehind(water_background_at(vec2i(saturate(screen + bend) * water_viewport())), behind - depth);
}

// What the surface mirrors: the scene on the screen, and the sky past it.
fn witness_mirrored(relative: vec3f, normal: vec3f, ray: vec3f) -> vec3f {
    let up = normalize(vec3f(ray.xy, max(abs(ray.z), 0.01)));
    return water_scene_reflection(relative, vec3f(0.0, 0.0, 1.0), up, witness_sky(up));
}
