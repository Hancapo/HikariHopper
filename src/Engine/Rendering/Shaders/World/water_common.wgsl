// What every game's water reads of the scene behind it (Scene/light.wgsl's water_background and water_depth, copied before
// water is drawn): its distance from the camera along the view, and where a pixel of it is. Put after Scene/scene.wgsl and
// Scene/light.wgsl.

// The view's distance to a point at this depth: the depth is the near plane over it (reversed Z, infinitely far).
fn water_view_distance(depth: f32) -> f32 {
    return light.clock.z / max(depth, 1e-12);
}

fn water_viewport() -> vec2f {
    return max(scene.viewport.zw, vec2f(1.0));
}

// A pixel's point at a depth, relative to the scene's origin.
fn water_point(pixel: vec2f, depth: f32) -> vec3f {
    let ndc = vec2f(pixel.x / water_viewport().x * 2.0 - 1.0, 1.0 - pixel.y / water_viewport().y * 2.0);
    let tan_half = scene.projection.y;
    let direction = scene.forward.xyz + scene.right.xyz * (ndc.x * tan_half * scene.projection.x) + scene.up.xyz * (ndc.y * tan_half);
    return scene.eye.xyz - scene.origin.xyz + direction * water_view_distance(depth);
}

// The copied depth at a pixel, inside the frame.
fn water_depth_at(pixel: vec2i) -> f32 {
    let limit = vec2i(textureDimensions(water_depth)) - vec2i(1);
    return textureLoad(water_depth, clamp(pixel, vec2i(0), limit), 0);
}

fn water_background_at(pixel: vec2i) -> vec3f {
    let limit = vec2i(textureDimensions(water_background)) - vec2i(1);
    return textureLoad(water_background, clamp(pixel, vec2i(0), limit), 0).rgb;
}

// Bounded screen-space ray march with perspective-correct depth and binary hit refinement.
// Off-screen/disoccluded hits fade to the sky. Only opaque scene geometry can be reflected. p and the hit are
// relative to the scene's origin, where the view projection takes them.
fn water_scene_reflection(p: vec3f, n: vec3f, direction: vec3f, fallback: vec3f) -> vec3f {
    // A single-layer screen depth cannot resolve distant thin trees consistently.
    // Fade local reflections before that undersampled regime instead of showing striped
    // silhouettes; the continuous sky reflection remains at every distance.
    let distance_fade = 1.0 - smoothstep(80.0, 180.0, length(p - (scene.eye.xyz - scene.origin.xyz)));
    if (distance_fade <= 0.0) { return fallback; }
    let near = light.clock.z;
    let origin = p + n * 0.08;
    let clip0 = scene.view_projection * vec4f(origin, 1.0);
    let rate = dot(direction, scene.forward.xyz);
    var ray_length = min(200.0, max(40.0, clip0.w * 2.0));
    if (rate < 0.0) { ray_length = min(ray_length, (near - clip0.w) / rate * 0.98); }
    if (ray_length <= 0.1 || clip0.w <= near) { return fallback; }
    let clip1 = scene.view_projection * vec4f(origin + direction * ray_length, 1.0);
    let uv0 = clip0.xy / clip0.w * vec2f(0.5, -0.5) + vec2f(0.5);
    let uv1 = clip1.xy / clip1.w * vec2f(0.5, -0.5) + vec2f(0.5);
    let steps = clamp(ceil(length((uv1 - uv0) * water_viewport()) / 4.0), 1.0, 40.0);
    var previous = 0.0;
    for (var i = 1.0; i <= steps; i += 1.0) {
        let t = i / steps;
        let uv = mix(uv0, uv1, t);
        if (any(uv <= vec2f(0.001)) || any(uv >= vec2f(0.999))) { break; }
        let scene_depth = water_depth_at(vec2i(uv * water_viewport()));
        let ray_distance = 1.0 / mix(1.0 / clip0.w, 1.0 / clip1.w, t);
        if (scene_depth > 0.0 && ray_distance >= water_view_distance(scene_depth)) {
            var lo = previous; var hi = t;
            for (var b = 0; b < 6; b++) {
                let mid = (lo + hi) * 0.5;
                let q = mix(uv0, uv1, mid);
                let d = water_depth_at(vec2i(q * water_viewport()));
                if (d > 0.0 && 1.0 / mix(1.0 / clip0.w, 1.0 / clip1.w, mid) >= water_view_distance(d)) { hi = mid; }
                else { lo = mid; }
            }
            let hit_uv = mix(uv0, uv1, hi);
            let hit_depth = water_depth_at(vec2i(hit_uv * water_viewport()));
            let hit_distance = water_view_distance(hit_depth);
            let gap = 1.0 / mix(1.0 / clip0.w, 1.0 / clip1.w, hi) - hit_distance;
            let hit = water_point(hit_uv * water_viewport(), hit_depth);
            // Do not reflect the riverbed or a discontinuous silhouette as an above-water object.
            if (gap >= 0.0 && gap < max(0.2, hit_distance * 0.002) && dot(hit - origin, n) > 0.08) {
                let edge = min(min(hit_uv.x, hit_uv.y), min(1.0 - hit_uv.x, 1.0 - hit_uv.y));
                let confidence = distance_fade * smoothstep(0.0, 0.08, edge) * (1.0 - smoothstep(0.8, 1.0, hi));
                let colour = water_background_at(vec2i(hit_uv * water_viewport()));
                return mix(fallback, colour, confidence);
            }
            return fallback;
        }
        previous = t;
    }
    return fallback;
}
