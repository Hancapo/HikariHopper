// GTA V's fog over its world, as the game's post-process draws it once the world's solid surfaces and decals are
// drawn (the same arithmetic in Enhanced's shaders):
//   - The fog rays (pp_fogray, PS_FogRays): at half the frame's size, how much of each pixel's ray from the camera the
//     sun reaches, eight shadow samples along it, each pixel of a three by three cell
//     starting a ninth of a step further, jittered past 800 metres; kept with its depth along the view.
//   - Blurred across and then down (pp_GaussBlurBilateral_Hor and _Ver, 9 by 9 in three bilinear taps a side), each tap
//     weighed by how near its depth is.
//   - The fog itself (pp_depthfx, PS_DepthEffects): a triangle over the frame takes each pixel's depth back to its
//     point and blends the fog along the ray to it (Gta5/fog.hlsl, with the haze) over it, by the fog's amount, into
//     colour only; its colour taken by the fog rays, from the four map pixels round it, the one of nearest depth
//     unless all are near.
// The sky, which nothing covers, fogs itself (Gta5/sky.hlsl); the water and blended surfaces drawn after this fog
// themselves (Gta5/world_fog.hlsl), the water by its own surface, as the game's pass would over it.
//   - The game skips what's nearer than the fog's start with a depth test against a plane there; nothing there has any
//     fog, so here it's simply drawn over. Its fog rays read a smaller copy of its shadow map; here the shadow's own
//     cascades.
// Put after Scene/scene.hlsl, Scene/light.hlsl, Gta5/fog.hlsl and Gta5/world_fog.hlsl.

// The world's depth (reversed Z, infinitely far), read where it's attached.
Texture2D<float> fog_depth : register(t0, space2);

// The fog rays' map being blurred, and how it's read.
Texture2D<float4> blur_source : register(t0, space2);
static const SamplerState blur_sampler = samplers[samplerIndices1[1]];

// Where a sky's depth is kept in the map: past any fog ray's reach (a half float's range).
static const float FOG_RAY_FAR = 65000.0;
// PS_FogRays' samples along each ray.
static const int FOG_RAY_SAMPLES = 8;
// Where the rays' starts are jittered over.
static const float FOG_RAY_JITTER_START = 800.0;
static const float FOG_RAY_JITTER_END = 1100.0;

float4 vs_gta_world_fog(uint index : SV_VertexID) : SV_Position
{
    index += firstVertex;
    float2 corner = float2(float((index << 1u) & 2u), float(index & 2u));
    return float4(corner * 2.0 - 1.0, 0.0, 1.0);
}

// The ray through a point of the frame (0 to 1 across, down), one metre along the view.
float3 fog_view_ray(float2 uv)
{
    float2 ndc = float2(uv.x * 2.0 - 1.0, 1.0 - uv.y * 2.0);
    float tan_half = scene.projection.y;
    return scene.forward.xyz + scene.right.xyz * (ndc.x * tan_half * scene.projection.x) + scene.up.xyz * (ndc.y * tan_half);
}

// A random float, nought to one.
float fog_ray_random(float2 uv)
{
    float noise = frac(sin(dot(uv, float2(12.9898, 78.233) * 2.0)) * 43758.5453);
    return abs(noise + noise) - 1.0;
}

// How much of the sun reaches the points from p, a step of d apart, each in the first
// cascade it's inside (short of a filter's width of its edge), lit where it's in none; p and d relative to the scene's
// origin.
float fog_ray_shadow(float3 p, float3 d)
{
    float range = 1.0 - 1.5 * 2.0 / light.shadow_parameters.z;
    float4 at[4] = { mul(float4(p, 1.0), light.shadow[0]), mul(float4(p, 1.0), light.shadow[1]), mul(float4(p, 1.0), light.shadow[2]),
        mul(float4(p, 1.0), light.shadow[3]) };
    float4 step[4] = { mul(float4(d, 0.0), light.shadow[0]), mul(float4(d, 0.0), light.shadow[1]), mul(float4(d, 0.0), light.shadow[2]),
        mul(float4(d, 0.0), light.shadow[3]) };
    float sum = 0.0;
    for (int i = 0; i < FOG_RAY_SAMPLES; i++) {
        float lit = 1.0;
        for (int c = 0; c < 4; c++) {
            float4 clip = at[c];
            if (max(abs(clip.x), abs(clip.y)) < range) {
                if (clip.z > 0.0 && clip.z < 1.0) {
                    float2 uv = float2(clip.x * 0.5 + 0.5, 0.5 - clip.y * 0.5);
                    lit = shadow_map.SampleCmpLevelZero(shadow_compare, float3(uv, c), clip.z);
                }
                break;
            }
        }
        sum += lit;
        for (int c = 0; c < 4; c++) {
            at[c] += step[c];
        }
    }
    return sum / float(FOG_RAY_SAMPLES);
}

float4 fs_gta_fog_rays(float4 position : SV_Position) : SV_Target0
{
    // The farthest of the four depths under the pixel.
    int2 full = (int2)(dimensions(fog_depth));
    int2 corner = (int2)position.xy * 2;
    int2 limit = full - (int2)1;
    float z = min(min(fog_depth.Load(int3(min(corner, limit), 0)), fog_depth.Load(int3(min(corner + int2(1, 0), limit), 0))),
        min(fog_depth.Load(int3(min(corner + int2(0, 1), limit), 0)), fog_depth.Load(int3(min(corner + int2(1, 1), limit), 0))));
    float2 uv = position.xy / (float2)((full + (int2)1) / 2);
    float depth = (z > 0.0 ? min(light.clock.z / z, FOG_RAY_FAR) : FOG_RAY_FAR);
    float3 to_point = fog_view_ray(uv) * depth;
    float eye_distance = length(to_point);
    float jitter = lerp(0.0, 0.5 * fog_ray_random(uv),
        saturate((eye_distance - FOG_RAY_JITTER_START) / (FOG_RAY_JITTER_END - FOG_RAY_JITTER_START)));
    // Each pixel of a three by three cell starts a ninth of a step further along.
    float2 cell = position.xy - floor(position.xy / 3.0) * 3.0;
    float offset = cell.x + cell.y * 3.0;
    float3 delta = to_point / float(FOG_RAY_SAMPLES + 1);
    float3 start = scene.eye.xyz - scene.origin.xyz + delta * offset / 9.0 + jitter * delta;
    float ray = fog_ray_shadow(start, delta);
    // Faded out towards the shadow's reach, over the last cascade's, by the timecycle's fades (only the fade's length
    // counts, as the game's shader takes it).
    float last = light.shadow_splits.w - light.shadow_splits.z;
    float fade = saturate(eye_distance / max(last * (world_fog.rays.z - world_fog.rays.y), 1e-3));
    ray = lerp(ray, 1.0, fade);
    return float4(ray, depth, 0.0, 0.0);
}

// PS_GaussBlur9x9Bilateral_H and _V: the map blurred one way, by depth.
float4 fog_ray_blur(float2 position, float2 axis)
{
    float2 texel = 1.0 / (float2)(dimensions(blur_source));
    float2 uv = position * texel;
    float2 centre = blur_source.SampleLevel(blur_sampler, uv, 0.0).xy;
    float offsets[3] = { 0.0, 1.38462, 3.23077 };
    float weights[3] = { 0.22703, 0.31622, 0.07027 };
    float sum = centre.x * weights[0];
    float total = weights[0];
    for (int i = 1; i < 3; i++) {
        float2 a = blur_source.SampleLevel(blur_sampler, uv + axis * offsets[i] * texel, 0.0).xy;
        float2 b = blur_source.SampleLevel(blur_sampler, uv - axis * offsets[i] * texel, 0.0).xy;
        float wa = exp(-10.0 * abs(a.y - centre.y) / centre.y) * weights[i];
        float wb = exp(-10.0 * abs(b.y - centre.y) / centre.y) * weights[i];
        sum += a.x * wa + b.x * wb;
        total += wa + wb;
    }
    return float4(sum / total, centre.y, 0.0, 0.0);
}

float4 fs_gta_fog_rays_across(float4 position : SV_Position) : SV_Target0
{
    return fog_ray_blur(position.xy, float2(1.0, 0.0));
}

float4 fs_gta_fog_rays_down(float4 position : SV_Position) : SV_Target0
{
    return fog_ray_blur(position.xy, float2(0.0, 1.0));
}

// The depth effects' fog rays: the four map pixels round this one, the one of nearest depth, or their mean where all
// are within a hundredth of it.
float fog_ray_upsampled(float2 position, float2 size, float depth)
{
    float2 low = size * 0.5;
    float2 centre = round(position / size * low) / low;
    float4 rays = fog_ray_map.GatherRed(reflection_sampler, centre);
    float4 depths = fog_ray_map.GatherGreen(reflection_sampler, centre);
    float4 differences = select(depths > (float4)0.0, abs((depths - depth) / depths), (float4)0.0);
    float2 best = float2(rays.x, differences.x);
    if (differences.y < best.y) {
        best = float2(rays.y, differences.y);
    }
    if (differences.z < best.y) {
        best = float2(rays.z, differences.z);
    }
    if (differences.w < best.y) {
        best = float2(rays.w, differences.w);
    }
    return (all(differences < (float4)0.01) ? dot(rays, (float4)0.25) : best.x);
}

float4 fs_gta_world_fog(float4 position : SV_Position) : SV_Target0
{
    float z = fog_depth.Load(int3((int2)position.xy, 0));
    // The sky: nothing was drawn there.
    if (z == 0.0) {
        discard;
    }
    // The pixel's point: along its ray, as far along the view as the depth says (the near plane over it).
    float2 size = (float2)(dimensions(fog_depth));
    float depth = light.clock.z / z;
    float4 fog = gta_fog(world_fog.fog, fog_view_ray(position.xy / size) * depth, 1.0);
    float strength = gta_fog_ray_strength();
    if (strength > 0.0) {
        fog = float4(fog.rgb * saturate(lerp(1.0, fog_ray_upsampled(position.xy, size, depth), strength)), fog.a);
    }
    return fog;
}
