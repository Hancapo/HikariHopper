// What every game's water reads of the scene behind it (Scene/light.hlsl's water_background and water_depth, copied before
// water is drawn): its distance from the camera along the view, and where a pixel of it is. Put after Scene/scene.hlsl and
// Scene/light.hlsl.

// The view's distance to a point at this depth: the depth is the near plane over it (reversed Z, infinitely far).
float water_view_distance(float depth)
{
    return light.clock.z / max(depth, 1e-12);
}

float2 water_viewport()
{
    return max(scene.viewport.zw, (float2)1.0);
}

// A pixel's point at a depth, relative to the scene's origin.
float3 water_point(float2 pixel, float depth)
{
    float2 ndc = float2(pixel.x / water_viewport().x * 2.0 - 1.0, 1.0 - pixel.y / water_viewport().y * 2.0);
    float tan_half = scene.projection.y;
    float3 direction = scene.forward.xyz + scene.right.xyz * (ndc.x * tan_half * scene.projection.x) + scene.up.xyz * (ndc.y * tan_half);
    return scene.eye.xyz - scene.origin.xyz + direction * water_view_distance(depth);
}

// The copied depth at a pixel, inside the frame.
float water_depth_at(int2 pixel)
{
    int2 limit = (int2)(dimensions(water_depth)) - (int2)1;
    return water_depth.Load(int3(clamp(pixel, (int2)0, limit), 0));
}

float3 water_background_at(int2 pixel)
{
    int2 limit = (int2)(dimensions(water_background)) - (int2)1;
    return water_background.Load(int3(clamp(pixel, (int2)0, limit), 0)).rgb;
}

// Bounded screen-space ray march with perspective-correct depth and binary hit refinement.
// Off-screen/disoccluded hits fade to the sky. Only opaque scene geometry can be reflected. p and the hit are
// relative to the scene's origin, where the view projection takes them.
float3 water_scene_reflection(float3 p, float3 n, float3 direction, float3 fallback)
{
    // A single-layer screen depth cannot resolve distant thin trees consistently.
    // Fade local reflections before that undersampled regime instead of showing striped
    // silhouettes; the continuous sky reflection remains at every distance.
    float distance_fade = 1.0 - smoothstep(80.0, 180.0, length(p - (scene.eye.xyz - scene.origin.xyz)));
    if (distance_fade <= 0.0) { return fallback; }
    float near = light.clock.z;
    float3 origin = p + n * 0.08;
    float4 clip0 = mul(float4(origin, 1.0), scene.view_projection);
    float rate = dot(direction, scene.forward.xyz);
    float ray_length = min(200.0, max(40.0, clip0.w * 2.0));
    if (rate < 0.0) { ray_length = min(ray_length, (near - clip0.w) / rate * 0.98); }
    if (ray_length <= 0.1 || clip0.w <= near) { return fallback; }
    float4 clip1 = mul(float4(origin + direction * ray_length, 1.0), scene.view_projection);
    float2 uv0 = clip0.xy / clip0.w * float2(0.5, -0.5) + (float2)0.5;
    float2 uv1 = clip1.xy / clip1.w * float2(0.5, -0.5) + (float2)0.5;
    float steps = clamp(ceil(length((uv1 - uv0) * water_viewport()) / 4.0), 1.0, 40.0);
    float previous = 0.0;
    for (float i = 1.0; i <= steps; i += 1.0) {
        float t = i / steps;
        float2 uv = lerp(uv0, uv1, t);
        if (any(uv <= (float2)0.001) || any(uv >= (float2)0.999)) { break; }
        float scene_depth = water_depth_at((int2)(uv * water_viewport()));
        float ray_distance = 1.0 / lerp(1.0 / clip0.w, 1.0 / clip1.w, t);
        if (scene_depth > 0.0 && ray_distance >= water_view_distance(scene_depth)) {
            float lo = previous; float hi = t;
            for (int b = 0; b < 6; b++) {
                float mid = (lo + hi) * 0.5;
                float2 q = lerp(uv0, uv1, mid);
                float d = water_depth_at((int2)(q * water_viewport()));
                if (d > 0.0 && 1.0 / lerp(1.0 / clip0.w, 1.0 / clip1.w, mid) >= water_view_distance(d)) { hi = mid; }
                else { lo = mid; }
            }
            float2 hit_uv = lerp(uv0, uv1, hi);
            float hit_depth = water_depth_at((int2)(hit_uv * water_viewport()));
            float hit_distance = water_view_distance(hit_depth);
            float gap = 1.0 / lerp(1.0 / clip0.w, 1.0 / clip1.w, hi) - hit_distance;
            float3 hit = water_point(hit_uv * water_viewport(), hit_depth);
            // Do not reflect the riverbed or a discontinuous silhouette as an above-water object.
            if (gap >= 0.0 && gap < max(0.2, hit_distance * 0.002) && dot(hit - origin, n) > 0.08) {
                float edge = min(min(hit_uv.x, hit_uv.y), min(1.0 - hit_uv.x, 1.0 - hit_uv.y));
                float confidence = distance_fade * smoothstep(0.0, 0.08, edge) * (1.0 - smoothstep(0.8, 1.0, hi));
                float3 colour = water_background_at((int2)(hit_uv * water_viewport()));
                return lerp(fallback, colour, confidence);
            }
            return fallback;
        }
        previous = t;
    }
    return fallback;
}
