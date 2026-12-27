// Screen-space ambient occlusion over a world's solid surfaces, as RedFury's viewer works it out (its viewer_post.hlsl's
// fs_gtao and fs_ao_denoise), for both games' worlds:
//   - Ground-truth ambient occlusion (Jimenez et al. 2016): per slice, the two horizon angles found from the depth,
//     and the cosine-weighted visible arc integrated round the projected normal; three slices, four steps each way,
//     XeGTAO's falloff over 1.5 m, the visibility raised to 1.5. A 4 by 4 ordered pattern turns the slices and jitters
//     the steps, and a depth-aware 4 by 4 box takes it out again, without temporal history.
//   - Then taken back out of the frame: the world's solid surfaces wrote the ambient they were lit with, the occlusion
//     already baked into it, their normal and their albedo's luminance (Scene/light.hlsl's occludable_ambient and
//     occludable_normal). The ambient is made over as RedFury's surfaces take it, the baked and screen-space
//     occlusion combined by min and through Jimenez's multi-bounce for the albedo: what the frame holds less what it
//     would, subtracted (by its coverage) from the HDR target.
// The depth is infinite reversed Z. Put after Scene/scene.hlsl.

Texture2D<float> ao_depth : register(t0, space2);
Texture2D<float4> ao_normal : register(t1, space2);
Texture2D<float4> ao_ambient : register(t2, space2);
Texture2D<float4> ao_input : register(t3, space2);

struct AmbientOcclusionSettings {
    // The occlusion's radius in metres, the power its visibility is raised to, the most pixels the radius may cover,
    // and the camera's near plane.
    float4 params;
};
ConstantBuffer<AmbientOcclusionSettings> ao_settings : register(b4, space2);

static const float AO_PI = 3.14159265359;
static const float AO_HALF_PI = 1.57079632679;

float4 vs_ambient_occlusion(uint index : SV_VertexID) : SV_Position
{
    index += firstVertex;
    float2 positions[3] = { float2(-1.0, -1.0), float2(3.0, -1.0), float2(-1.0, 3.0) };
    return float4(positions[index], 0.0, 1.0);
}

float2 ao_size()
{
    return (float2)(dimensions(ao_depth));
}

int2 ao_clamp_pixel(int2 pixel)
{
    return clamp(pixel, (int2)0, (int2)(ao_size()) - (int2)1);
}

// The distance along the view of a depth.
float ao_view_distance(float depth)
{
    return ao_settings.params.w / max(depth, 1e-9);
}

// A pixel's place in view space: x right, y up, -z forward.
float3 ao_view_position(float2 pixel, float depth)
{
    float2 uv = pixel / ao_size();
    float2 ndc = float2(uv.x * 2.0 - 1.0, 1.0 - uv.y * 2.0);
    float distance = ao_view_distance(depth);
    float tan_half = scene.projection.y;
    return float3(ndc.x * scene.projection.x * tan_half * distance, ndc.y * tan_half * distance, -distance);
}

// A pixel centre's place in view space; w is nought for the sky.
float4 ao_load_view_position(int2 pixel)
{
    int2 p = ao_clamp_pixel(pixel);
    float depth = ao_depth.Load(int3(p, 0));
    return float4(ao_view_position((float2)p + 0.5, depth), (depth > 0.0 ? 1.0 : 0.0));
}

float3 ao_world_to_view(float3 v)
{
    return float3(dot(v, scene.right.xyz), dot(v, scene.up.xyz), -dot(v, scene.forward.xyz));
}

// A 4 by 4 ordered pattern in [0, 1), which a 4 by 4 filter takes out exactly.
float ao_bayer4(int2 pixel)
{
    uint2 p = (uint2)pixel & (uint2)3u;
    float table[16] = { 0.0, 8.0, 2.0, 10.0, 12.0, 4.0, 14.0, 6.0, 3.0, 11.0, 1.0, 9.0, 15.0, 7.0, 13.0, 5.0 };
    return table[p.y * 4u + p.x] / 16.0;
}

float4 fs_gtao(float4 frag : SV_Position) : SV_Target0
{
    int2 pixel = (int2)frag.xy;
    float depth = ao_depth.Load(int3(pixel, 0));
    float4 normal_sample = ao_normal.Load(int3(pixel, 0));
    if (depth <= 0.0 || normal_sample.w <= 0.0) {
        return (float4)1.0;
    }
    float3 p = ao_view_position(frag.xy, depth);
    float3 n = normalize(ao_world_to_view(normal_sample.xyz));
    float3 v = normalize(-p);
    float radius = ao_settings.params.x;
    float pixels_per_unit = ao_size().y * 0.5 / (scene.projection.y * -p.z);
    float screen_radius = min(radius * pixels_per_unit, ao_settings.params.z);
    if (screen_radius < 1.5) {
        return (float4)1.0;
    }
    float falloff_range = 0.615 * radius;
    float falloff_mul = -1.0 / falloff_range;
    float falloff_add = (radius - falloff_range) / falloff_range + 1.0;
    float slice_noise = ao_bayer4(pixel);
    float step_noise = frac(slice_noise * 5.0 + 0.5);
    float min_step = 1.3 / screen_radius;
    uint slice_count = 3u;
    uint step_count = 4u;
    float visibility = 0.0;
    for (uint slice = 0u; slice < slice_count; slice++) {
        float phi = (float(slice) + slice_noise) * AO_PI / float(slice_count);
        float3 direction = float3(cos(phi), sin(phi), 0.0);
        // Screen y points down while view y points up.
        float2 omega = float2(direction.x, -direction.y) * screen_radius;
        float3 ortho = direction - dot(direction, v) * v;
        float3 axis = normalize(cross(ortho, v));
        float3 projected = n - axis * dot(n, axis);
        float projected_length = length(projected);
        float cos_n = clamp(dot(projected, v) / max(projected_length, 1e-5), 0.0, 1.0);
        float angle_n = sign(dot(ortho, projected)) * acos(cos_n);
        float low0 = cos(angle_n + AO_HALF_PI);
        float low1 = cos(angle_n - AO_HALF_PI);
        float horizon0 = low0;
        float horizon1 = low1;
        for (uint k = 0u; k < step_count; k++) {
            float t = (float(k) + step_noise) / float(step_count);
            t = t * t + min_step;
            float2 offset = omega * t;
            float4 s0 = ao_load_view_position((int2)(frag.xy + offset));
            float4 s1 = ao_load_view_position((int2)(frag.xy - offset));
            float3 d0 = s0.xyz - p;
            float3 d1 = s1.xyz - p;
            float l0 = max(length(d0), 1e-6);
            float l1 = max(length(d1), 1e-6);
            float w0 = clamp(l0 * falloff_mul + falloff_add, 0.0, 1.0) * s0.w;
            float w1 = clamp(l1 * falloff_mul + falloff_add, 0.0, 1.0) * s1.w;
            horizon0 = max(horizon0, lerp(low0, dot(d0 / l0, v), w0));
            horizon1 = max(horizon1, lerp(low1, dot(d1 / l1, v), w1));
        }
        float h0 = -acos(clamp(horizon1, -1.0, 1.0));
        float h1 = acos(clamp(horizon0, -1.0, 1.0));
        h0 = angle_n + clamp(h0 - angle_n, -AO_HALF_PI, AO_HALF_PI);
        h1 = angle_n + clamp(h1 - angle_n, -AO_HALF_PI, AO_HALF_PI);
        float sin_n = sin(angle_n);
        float arc0 = (cos_n + 2.0 * h0 * sin_n - cos(2.0 * h0 - angle_n)) * 0.25;
        float arc1 = (cos_n + 2.0 * h1 * sin_n - cos(2.0 * h1 - angle_n)) * 0.25;
        visibility += projected_length * (arc0 + arc1);
    }
    visibility = pow(clamp(visibility / float(slice_count), 0.0, 1.0), ao_settings.params.y);
    return (float4)(max(visibility, 0.03));
}

// A depth-aware 4 by 4 box: one sample of each cell of the pattern, so it cancels out.
float4 fs_ao_denoise(float4 frag : SV_Position) : SV_Target0
{
    int2 pixel = (int2)frag.xy;
    float depth = ao_depth.Load(int3(pixel, 0));
    if (depth <= 0.0) {
        return (float4)1.0;
    }
    float distance = ao_view_distance(depth);
    float tolerance = distance * 0.08 + 1e-4;
    float sum = 0.0;
    float weight = 0.0;
    for (int y = -2; y <= 1; y++) {
        for (int x = -2; x <= 1; x++) {
            int2 q = ao_clamp_pixel(pixel + int2(x, y));
            float neighbour = ao_view_distance(ao_depth.Load(int3(q, 0)));
            float w = clamp(1.0 - abs(neighbour - distance) / tolerance, 0.0, 1.0);
            sum += ao_input.Load(int3(q, 0)).r * w;
            weight += w;
        }
    }
    return (float4)(sum / max(weight, 1e-4));
}

// Multi-bounce approximation for ambient occlusion (Jimenez et al. 2016): brighter albedo recovers light a
// single-bounce visibility would lose.
float3 ao_multi_bounce(float visibility, float3 albedo)
{
    float3 a = 2.0404 * albedo - 0.3324;
    float3 b = -4.7951 * albedo + 0.6417;
    float3 c = 2.7552 * albedo + 0.6903;
    return max((float3)visibility, ((visibility * a + b) * visibility + c) * visibility);
}

// What the occlusion takes out of a pixel's ambient: lit with its baked occlusion alone, less lit with that and the
// screen's combined by min. Blended as the HDR target less this, by its coverage.
float4 fs_ao_apply(float4 frag : SV_Position) : SV_Target0
{
    int2 pixel = (int2)frag.xy;
    float4 surface = ao_normal.Load(int3(pixel, 0));
    if (surface.w <= 0.0) {
        return (float4)0.0;
    }
    float4 ambient = ao_ambient.Load(int3(pixel, 0));
    float screen = ao_input.Load(int3(pixel, 0)).r;
    float3 albedo = (float3)surface.w;
    float baked = saturate(ambient.a);
    float3 lost = ao_multi_bounce(baked, albedo) - ao_multi_bounce(min(baked, screen), albedo);
    return float4(max(ambient.rgb * lost, (float3)0.0), 0.0);
}
