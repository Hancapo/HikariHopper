// Red Dead Redemption 2's clouds, as its scattering_transmittance_system effect draws them (checked against the game's
// compiled programs):
//   - The weather's map (CS_DensityMap; cs_rdr2_cloud_weather): over 32 km, how much of the two kinds of cloud there is,
//     each from the clouds' noise over the map, drifting with the wind.
//   - The clouds (CS_GatherFarDistance's; cs_rdr2_clouds): each ray marched through the shell they're in, in long steps
//     through the clear air and shorter ones once in a cloud, stepping back to where it begins. A cloud's shape is the
//     map's, by the weather's profile over the height (the cloud type atlas's column), eroded by a noise volume 4 km
//     across, then by one 500 m across, swirled by a noise map. It's lit by the sun or the moon through the air at the
//     clouds' height, by two Henyey-Greenstein lobes, dimmed by what's towards the light a step away and in thin edges
//     (the powder), and by the sky's ambient, less inside. What lies between is hazed by the aerial perspective at the
//     clouds' own distance.
//   - Behind them the cirrus, a texture on a shell 8 km up (CS_ApplyCirrus), and the cirrostratus towards the horizon.
// The game marches a quarter of the frame's pixels and rebuilds the rest over the frames before; here half the frame each
// way is marched, a different part of a step on each frame, and blended over the frames, found where the camera last saw
// them. It's marched before the world is drawn, so as if nothing were in front, and laid over the sky and whatever stands
// farther than the clouds (fs_rdr2_clouds).
// Put after Scene/scene.hlsl, Rdr2/atmosphere.hlsl, Rdr2/sky.hlsl and Rdr2/ambient.hlsl.

struct Rdr2Clouds {
    // The heights the clouds are between, one over the span, the cirrus's height.
    float4 layer;
    // One over the weather map's span in metres; one over the large and the detail noise's; one over the swirl's.
    float4 scales;
    // How far the large noise and the detail and the swirl have drifted; how far the ray goes.
    float4 large_drift;
    float4 detail_drift;
    // How far the two layers of the weather map have drifted, of its span.
    float4 map_drift;
    // The first layer's noise: its least and most, then how far out from the map's middle it begins and is whole; the second's.
    float4 shape[2];
    // How much of the noise's three channels each layer takes, then the density.
    float4 octaves[2];
    // How softly the two layers follow the weather map: from and to, each.
    float4 smooth_type;
    // The large noise's least and how much more it is at the top, then its most the same.
    float4 large_noise;
    // The detail noise's the most by the profile's detail: with none, how much more with all; the swirl's strength the same.
    float4 detail_noise;
    // How much the light is dimmed on its way: the ambient's, the key light's, the powder's; how far towards the light the
    // step is.
    float4 absorption;
    // The way of that step: how far towards the light, how far straight up.
    float4 step_way;
    // The first lobe's anisotropy, the second's strength, how strongly thin cloud scatters back and up to what density.
    float4 phase;
    // The second lobe's share in thin cloud, how much of the cloud's own density doesn't dim its ambient, the ambient's
    // share a way, how thick the haze before the clouds is taken.
    float4 lit;
    // The key light's tint; the power the haze before the clouds is taken to.
    float4 light;
    // The sky's fill; the atlas's column.
    float4 fill;
    // The cirrus's two layers' strength, its anisotropy and the least of its phase; its scale and drift.
    float4 cirrus;
    float4 cirrus_map;
    // The cirrostratus's strength and falloff; the frame's part of a step; how much of the frames before is kept.
    float4 stratus;
    // The camera's forward, right and up ways the frame before, over its field; how far it has moved since.
    float4 before[4];
    // The clouds' size, and one over it.
    float4 size;
    // How much darker their shadow is than the light they stop, and the least of the light left in it.
    float4 shadow;
    // The shadow's map: the corner of the ground it's of, at sea level, and its texels in metres.
    float4 shadow_map;
    // How far towards the light a metre up goes, and how long that is; the first row the clouds all round are marched from.
    float4 shadow_way;
};

ConstantBuffer<Rdr2Clouds> clouds : register(b0, space3);
Texture3D<float4> cloud_noise : register(t1, space3);
Texture2D<float4> cloud_atlas : register(t2, space3);
Texture2D<float4> cloud_swirl : register(t3, space3);
Texture2D<float4> cloud_cirrus : register(t4, space3);
Texture2D<float4> cloud_map_noise : register(t5, space3);
Texture2D<float4> cloud_dither : register(t6, space3);
Texture3D<float4> cloud_air : register(t7, space3);
Texture3D<float4> cloud_haze : register(t8, space3);

Texture2D<float4> cloud_weather : register(t0, space4);
Texture2D<float4> clouds_before : register(t1, space4);
Texture2D<float4> clouds_away_before : register(t2, space4);
RWTexture2D<float4> clouds_out : register(u3, space4);
RWTexture2D<float4> clouds_away_out : register(u4, space4);
RWTexture2D<float4> clouds_high_out : register(u5, space4);

RWTexture2D<float4> cloud_weather_out : register(u0, space4);

static const float RDR2_CLOUD_GROUND = 318000.0;
static const uint RDR2_CLOUD_MAP = 512u;
// What little of the light left is taken as none (misc.fog.transmittance_threshold).
static const float RDR2_CLOUD_CUTOFF = 0.05;
static const int RDR2_CLOUD_STEPS = 220;
static const int RDR2_SHADOW_STEPS = 24;

// A smooth step between two bounds whichever is the greater, as the game's.
float rdr2_cloud_ramp(float from, float to, float at)
{
    float t = saturate((at - from) / (abs(to - from) < 1e-4 ? 1e-4 : to - from));
    return t * t * (3.0 - 2.0 * t);
}

float rdr2_cloud_layer(float2 uv, uint layer, float from_middle)
{
    float3 noise = cloud_map_noise.SampleLevel(dome_wrap, uv, 0.0).zxy;
    float amount = saturate(dot(noise, clouds.octaves[layer].xyz));
    float4 shape = clouds.shape[layer];
    return rdr2_cloud_ramp(shape.x, shape.y, amount) * clouds.octaves[layer].w * rdr2_cloud_ramp(shape.z, shape.w, from_middle);
}

[numthreads(8, 8, 1)]
void cs_rdr2_cloud_weather(uint3 id : SV_DispatchThreadID)
{
    float2 uv = ((float2)id.xy + 0.5) / float(RDR2_CLOUD_MAP);
    float from_middle = length(uv * 2.0 - 1.0);
    float2 kinds = float2(rdr2_cloud_layer(uv + clouds.map_drift.xy, 0u, from_middle), rdr2_cloud_layer(clouds.map_drift.zw - uv, 1u, from_middle));
    // The map's rows run north.
    cloud_weather_out[uint2(id.x, RDR2_CLOUD_MAP - 1u - id.y)] = float4(saturate(kinds), 0.0, 1.0);
}

// How high in the clouds' shell a place relative to the camera's ground point is, nought to one.
float rdr2_cloud_height(float3 place)
{
    float3 outward = place - float3(dome.night.camera.xy, -RDR2_CLOUD_GROUND);
    return saturate((length(outward) - RDR2_CLOUD_GROUND - clouds.layer.x) * clouds.layer.z);
}

// How much cloud the weather puts at a place, before the noises; and how much of the detail's there.
float2 rdr2_cloud_shape(float3 place, float height)
{
    if (height <= 0.0) {
        return (float2)0.0;
    }
    float2 kinds = cloud_weather.SampleLevel(dome_wrap, place.xy * clouds.scales.x + 0.5, 0.0).rg;
    // The atlas's rows run up from its foot.
    float4 profile = cloud_atlas.SampleLevel(dome_sampler, float2(clouds.fill.w, 1.0 - height), 0.0);
    float first = rdr2_cloud_ramp(1.0 - profile.r + clouds.smooth_type.x, 1.0 - profile.r + clouds.smooth_type.y, kinds.x);
    float second = rdr2_cloud_ramp(1.0 - profile.g + clouds.smooth_type.z, 1.0 - profile.g + clouds.smooth_type.w, kinds.y);
    return float2(min(first + second * profile.b, 1.0), profile.a);
}

float rdr2_cloud_noise(float3 at)
{
    return cloud_noise.SampleLevel(dome_wrap, at, 0.0).r;
}

float rdr2_cloud_large(float3 place, float height)
{
    float from = clouds.large_noise.x + clouds.large_noise.y * height;
    float to = clouds.large_noise.z + clouds.large_noise.w * height;
    return saturate((rdr2_cloud_noise((place + clouds.large_drift.xyz) * clouds.scales.y) - from) / (to - from));
}

float rdr2_cloud_eroded(float cover, float3 at, float detail)
{
    float hollow = 1.0 - rdr2_cloud_noise(at);
    return saturate((cover - hollow) / (clouds.detail_noise.x + clouds.detail_noise.y * detail - hollow));
}

float rdr2_cloud_phase(float cosine, float g)
{
    return (1.0 - g * g) / pow(max(1.0 + g * g - 2.0 * g * cosine, 1e-4), 1.5) * RDR2_INVERSE_4PI;
}

// The key light where the clouds are: the sun's or the moon's, through the air from this height, as the light a white
// surface facing it sends on.
float3 rdr2_cloud_key(float height)
{
    Rdr2Night night = dome.night;
    bool sun = night.key_light.w > 0.5;
    float3 toward = (sun ? dome.atmosphere.sun.xyz : night.moon.xyz);
    bool drawn = (sun ? night.flags.x : night.flags.y) > 0.5;
    // Lit a little after the sun has set on the ground: from this high, the horizon is lower.
    float dip = -sqrt(2.0 * max(height, 0.0) / RDR2_GROUND);
    if (!drawn || toward.z < dip) {
        return (float3)0.0;
    }
    return (sun ? dome.atmosphere.sun_sun.rgb : night.moon_sun.rgb)
        * rdr2_key_air(rdr2_view_transmittance(toward, abs(dome.atmosphere.heights.w - height)), night.key_air.zw) * clouds.light.rgb;
}

float3 rdr2_cloud_ambient()
{
    float3 ambient = (float3)0.0;
    for (int face = 1; face < 7; face++) {
        ambient += sky_light.Load<float4>(face * 16).rgb;
    }
    return ambient / 6.0 * 3.14159265 + clouds.fill.rgb;
}

// Where a ray from the camera leaves a shell round the planet, as far along it; less than nought where it misses it.
float2 rdr2_cloud_shell(float3 view, float height)
{
    float outward = dome.night.camera.z + RDR2_CLOUD_GROUND;
    float radius = RDR2_CLOUD_GROUND + height;
    float b = outward * view.z;
    float inside = b * b - (outward - radius) * (outward + radius);
    return (inside < 0.0 ? (float2)-1.0 : float2(-b - sqrt(inside), -b + sqrt(inside)));
}

// The clouds' shadow (CS_DensityShadowMap): how much of the key light they stop, over 10 km round the camera, each texel's
// way up to the light marched through their shell, without the detail's erosion; darkened, lifted and squared as the
// game's lighting reads it. Kept as what's taken of the light, so nothing where there's no map.
[numthreads(8, 8, 1)]
void cs_rdr2_cloud_shadow(uint3 id : SV_DispatchThreadID)
{
    float2 ground = clouds.shadow_map.xy + ((float2)id.xy + 0.5) * clouds.shadow_map.z;
    float rise = (clouds.layer.y - clouds.layer.x) / float(RDR2_SHADOW_STEPS);
    float depth = 0.0;
    for (int i = 0; i < RDR2_SHADOW_STEPS; i++) {
        float up = clouds.layer.x + (float(i) + 0.5) * rise;
        float3 place = float3(ground + clouds.shadow_way.xy * up, up);
        float height = saturate((up - clouds.layer.x) * clouds.layer.z);
        float2 shape = rdr2_cloud_shape(place, height);
        if (shape.x > 0.0) {
            depth += saturate((shape.x * rdr2_cloud_large(place, height) - 0.15) / (clouds.detail_noise.x - 0.15));
        }
    }
    float lit = saturate(exp(-depth * rise * clouds.shadow_way.z) * (1.0 + clouds.shadow.x) - clouds.shadow.x);
    lit = saturate(lit + clouds.shadow.y);
    // Faded out towards the map's edge.
    float2 across = abs(((float2)id.xy + 0.5) / float(RDR2_CLOUD_MAP) * 2.0 - 1.0);
    lit = lerp(lit, 1.0, saturate((max(across.x, across.y) - 0.9) * 10.0));
    clouds_out[id.xy] = float4(1.0 - lit * lit, 0.0, 0.0, 1.0);
}

// The clouds the frame before, between their pixels: a Catmull-Rom filter in five bilinear reads, its corners left out, or
// they'd soften every frame the camera moves.
float4 rdr2_clouds_before(float2 uv)
{
    float2 place = uv * clouds.size.xy;
    float2 middle = floor(place - 0.5) + 0.5;
    float2 f = place - middle;
    float2 w0 = f * (-0.5 + f * (1.0 - 0.5 * f));
    float2 w1 = 1.0 + f * f * (-2.5 + 1.5 * f);
    float2 w2 = f * (0.5 + f * (2.0 - 1.5 * f));
    float2 w3 = f * f * (-0.5 + 0.5 * f);
    float2 w12 = w1 + w2;
    float2 at0 = (middle - 1.0) * clouds.size.zw;
    float2 at12 = (middle + w2 / w12) * clouds.size.zw;
    float2 at3 = (middle + 2.0) * clouds.size.zw;
    float4 sum = clouds_before.SampleLevel(dome_sampler, float2(at12.x, at0.y), 0.0) * (w12.x * w0.y);
    sum += clouds_before.SampleLevel(dome_sampler, float2(at0.x, at12.y), 0.0) * (w0.x * w12.y);
    sum += clouds_before.SampleLevel(dome_sampler, at12, 0.0) * (w12.x * w12.y);
    sum += clouds_before.SampleLevel(dome_sampler, float2(at3.x, at12.y), 0.0) * (w3.x * w12.y);
    sum += clouds_before.SampleLevel(dome_sampler, float2(at12.x, at3.y), 0.0) * (w12.x * w3.y);
    sum /= w12.x * (w0.y + w12.y + w3.y) + w12.y * (w0.x + w3.x);
    return float4(max(sum.rgb, (float3)0.0), saturate(sum.a));
}

// What a ray from the camera meets of the clouds: their light, how much is seen through them, and how far away they are.
struct Rdr2CloudRay {
    float3 colour;
    float through;
    float away;
};

Rdr2CloudRay rdr2_cloud_march(float3 view, float dither)
{
    Rdr2Night night = dome.night;
    float reach = clouds.large_drift.w;
    // Where the ray is in the clouds' shell.
    float2 foot = rdr2_cloud_shell(view, clouds.layer.x);
    float2 top = rdr2_cloud_shell(view, clouds.layer.y);
    float eye_height = night.camera.z;
    float near = 0.0;
    float far = 0.0;
    if (eye_height < clouds.layer.x) {
        near = foot.y;
        far = top.y;
        // The ground's in the way.
        if (view.z < 0.0 && rdr2_cloud_shell(view, min(eye_height - 1.0, 0.0)).x > 0.0) {
            far = 0.0;
        }
    } else if (eye_height < clouds.layer.y) {
        far = (foot.x > 0.0 ? foot.x : top.y);
    } else if (top.x > 0.0) {
        near = top.x;
        far = (foot.x > 0.0 ? foot.x : top.y);
    }
    near = max(near, 0.0);
    far = min(far, reach);

    float3 toward = (night.key_light.w > 0.5 ? dome.atmosphere.sun.xyz : night.moon.xyz);
    float cosine = dot(view, toward);
    float lobe = rdr2_cloud_phase(cosine, clouds.phase.x);
    float wide = rdr2_cloud_phase(cosine, clouds.phase.x * 0.666667) * clouds.phase.y;
    // The step towards the light, partly straight up.
    float3 light_step = normalize(lerp(float3(0.0, 0.0, 1.0), toward, clouds.step_way.x)) * clouds.absorption.w;

    float through = 1.0;
    // The ambient's light, the key light's, and that of the sky round it.
    float3 light = (float3)0.0;
    float away = max(near, 1.0);
    if (far > near) {
        float longest = clouds.step_way.y * (1.0 - 0.5 * saturate((abs(view.z) - 0.5) * 2.0));
        float step = (far - near) / max(round((far - near) / longest), 8.0);
        float grows = 1.0 + 0.02 * (1.0 - min(abs(view.z) * 2.0, 1.0));
        float at = near + dither * step;
        float finer = 1.0;
        int fine = 0;
        int most = 4;
        bool stepped_back = false;
        for (int i = 0; i < RDR2_CLOUD_STEPS && through > RDR2_CLOUD_CUTOFF && at <= far; i++) {
            float3 place = night.camera.xyz + view * at;
            float height = rdr2_cloud_height(place);
            float2 shape = rdr2_cloud_shape(place, height);
            // Far off along the horizon, thin cloud isn't worth the finer steps.
            bool inside = shape.x > min(saturate(1.0 - abs(view.z) * 1.333333), saturate((far - at) * 0.0001)) * 0.2;
            if (inside && fine < most) {
                // Into a cloud: back by most of the step, and on by a finer one.
                finer = 1.0 - 0.5 * through;
                at = max(at - step * (1.0 - finer), step * finer * dither + near);
                step *= finer;
                fine++;
                stepped_back = true;
                continue;
            }
            float cover = 0.0;
            if (shape.x > 0.0) {
                float large = rdr2_cloud_large(place, height);
                float3 swirl_at = (place + clouds.detail_drift.xyz) * clouds.scales.w;
                float3 swirl = cloud_swirl.SampleLevel(dome_wrap, swirl_at.xy, 0.0).xyz * 2.0 - 1.0;
                swirl += cloud_swirl.SampleLevel(dome_wrap, swirl_at.xz, 0.0).xyz * 2.0 - 1.0;
                swirl *= clouds.detail_noise.z + clouds.detail_noise.w * shape.y;
                cover = rdr2_cloud_eroded(shape.x * large, (place + clouds.detail_drift.xyz * 1.5) * clouds.scales.z + swirl, shape.y);
            }
            if (cover > 0.0) {
                // The cloud a step towards the light, before and after the detail's erosion.
                float3 ahead = place + light_step;
                float ahead_height = rdr2_cloud_height(ahead);
                float2 ahead_shape = rdr2_cloud_shape(ahead, ahead_height);
                float solid = (ahead_shape.x > 0.0 ? ahead_shape.x * rdr2_cloud_large(ahead, ahead_height) : 0.0);
                float eroded = rdr2_cloud_eroded(solid, (ahead + clouds.detail_drift.xyz * 1.5) * clouds.scales.z, ahead_shape.y);
                float sum = solid + eroded + cover;
                float key = (1.0 - exp(-sum * clouds.absorption.z)) * exp(-(solid + eroded) * clouds.absorption.y);
                float ambient = exp(-(sum - cover * clouds.lit.y) * clouds.absorption.x);
                float phase = max(lobe, saturate(cover * clouds.phase.w) * clouds.phase.z) + wide * lerp(clouds.lit.x, 1.0, cover);
                float passed = exp(-step * cover);
                light += float3(ambient, key * phase, key) * (1.0 - passed) * through;
                through *= passed;
            }
            // Where the clouds are, by how much is seen of each part.
            float seen = through * through;
            away += seen * seen * (at - away);
            most = (fine > 0 ? most : int((1.0 - at / reach) * 4.0));
            if (!inside && fine > 0 && !stepped_back) {
                // Out of it: long steps again.
                step *= pow(1.0 / finer, float(fine));
                at += dither * step;
                fine = 0;
            } else {
                if (inside && fine > 0) {
                    stepped_back = false;
                }
                step *= (stepped_back ? 1.0 : grows);
                at += step;
            }
        }
    }
    through = saturate((through - RDR2_CLOUD_CUTOFF) / (1.0 - RDR2_CLOUD_CUTOFF));
    float3 ambient_light = rdr2_cloud_ambient() * clouds.lit.z;
    float3 colour = light.x * ambient_light * (1.0 + 0.5 * view.z) * 0.666667 + light.y * rdr2_cloud_key(clouds.layer.y)
        + light.z * sky_light.Load<float4>(9 * 16).rgb * clouds.light.rgb;
    Rdr2CloudRay ray = { colour, through, away };
    return ray;
}

// What's behind them, the cirrus and the cirrostratus: on the sky alone; down to the horizon, below level from up high.
float4 rdr2_cloud_high(float3 view)
{
    Rdr2Night night = dome.night;
    float3 toward = (night.key_light.w > 0.5 ? dome.atmosphere.sun.xyz : night.moon.xyz);
    float cosine = dot(view, toward);
    float eye_height = night.camera.z;
    float3 ambient_light = rdr2_cloud_ambient() * clouds.lit.z;
    float4 high_layer = float4(0.0, 0.0, 0.0, 1.0);
    if ((view.z > 0.0 || rdr2_cloud_shell(view, 0.0).y < 0.0) && eye_height < clouds.layer.w) {
        float narrow = clouds.cirrus.z;
        float cirrus_phase = rdr2_cloud_phase(cosine, narrow);
        float3 high_key = rdr2_cloud_key(clouds.layer.w);
        float rise = max(view.z, 0.0);
        float2 across = (night.camera.xy + view.xy * rdr2_cloud_shell(view, clouds.layer.w).y) * clouds.cirrus_map.x + clouds.cirrus_map.yz;
        float level = max(0.2 - rise, 0.0) * 20.0;
        float which = cloud_cirrus.SampleLevel(dome_wrap, across, level).b;
        float2 strands = cloud_cirrus.SampleLevel(dome_wrap, across * 2.0, level).rg * clouds.cirrus.xy;
        float cirrus = saturate(strands.x * which + (1.0 - which) * strands.y);
        cirrus *= cirrus;
        float lit = max(cirrus_phase + rdr2_cloud_phase(cosine, narrow * 0.666667) * cirrus, clouds.cirrus.w);
        float stratus = clouds.stratus.x * pow(1.0 - rise, clouds.stratus.y);
        high_layer.rgb = cirrus * (lit * high_key + ambient_light) + (1.0 - cirrus) * stratus * (max(cirrus_phase, 0.1) * high_key + ambient_light);
        high_layer.a = (1.0 - cirrus) * (1.0 - stratus);
    }
    return high_layer;
}

[numthreads(8, 8, 1)]
void cs_rdr2_clouds(uint3 id : SV_DispatchThreadID)
{
    if (any(id.xy >= (uint2)clouds.size.xy)) {
        return;
    }
    Rdr2Night night = dome.night;
    float2 uv = ((float2)id.xy + 0.5) * clouds.size.zw;
    float2 ndc = float2(uv.x * 2.0 - 1.0, 1.0 - uv.y * 2.0);
    float3 view = normalize(night.rays[0].xyz + night.rays[1].xyz * ndc.x + night.rays[2].xyz * ndc.y);
    float dither = frac(cloud_dither.Load(int3((int2)id.xy & 63, 0)).r + clouds.stratus.z);
    Rdr2CloudRay ray = rdr2_cloud_march(view, dither);
    float3 colour = ray.colour;
    float through = ray.through, away = ray.away;

    // The air before them, at their distance.
    float covered = 1.0 - through;
    if (covered > 0.0) {
        float cells = 32.0;
        float3 cell = float3((uv * (cells - 1.0) + 0.5) / cells, saturate(away / night.rays[0].w));
        float thick = pow(saturate(covered * clouds.lit.w), clouds.light.w);
        colour = colour * lerp((float3)1.0, cloud_air.SampleLevel(dome_sampler, cell, 0.0).rgb, thick)
            + covered * cloud_haze.SampleLevel(dome_sampler, cell, 0.0).rgb;
    }

    clouds_high_out[id.xy] = min(rdr2_cloud_high(view), (float4)65000.0);

    // Over the frames before, where the camera last saw what's here.
    float4 result = float4(min(colour, (float3)65000.0), through);
    float3 from_before = view * away + clouds.before[3].xyz;
    float ahead_before = dot(from_before, clouds.before[0].xyz);
    float2 ndc_before = float2(dot(from_before, clouds.before[1].xyz), dot(from_before, clouds.before[2].xyz)) / max(ahead_before, 1e-3);
    float2 uv_before = float2(ndc_before.x * 0.5 + 0.5, 0.5 - ndc_before.y * 0.5);
    float kept = (ahead_before <= 0.0 || any(uv_before < (float2)0.0) || any(uv_before > (float2)1.0) ? 0.0 : clouds.stratus.w);
    if (kept > 0.0) {
        result = lerp(result, rdr2_clouds_before(uv_before), kept);
        away = lerp(away, clouds_away_before.SampleLevel(dome_sampler, uv_before, 0.0).r, kept);
    }
    bool4 finite = (result == result) & (abs(result) < (float4)3.0e38);
    clouds_out[id.xy] = select(finite, result, float4(0.0, 0.0, 0.0, 1.0));
    clouds_away_out[id.xy] = float4(min(away, 65000.0), 0.0, 0.0, 1.0);
}

// The clouds all round, as the ambient map takes them in and what's shiny reflects them: over the ways of the reflection's map
// (Rdr2/ambient.hlsl), some rows a frame, with the cirrus behind them; how much of the sky they cover, not how much is seen.
[numthreads(8, 8, 1)]
void cs_rdr2_clouds_round(uint3 id : SV_DispatchThreadID)
{
    uint2 at = id.xy + uint2(0u, uint(clouds.shadow_way.w));
    float3 view = rdr2_reflection_way((float2(at) + 0.5) / RDR2_REFLECTION_TEXELS);
    if (view.z < -0.02) {
        clouds_out[at] = (float4)0.0;
        return;
    }
    Rdr2CloudRay ray = rdr2_cloud_march(view, 0.5);
    // Hazed by as much of the air's light that way as is before them: the grid the frame's are hazed by is the camera's view.
    float height = abs(dome.atmosphere.heights.w - dome.night.camera.z);
    float3 beyond = clamp(rdr2_view_transmittance(float3(view.xy, max(view.z, 0.0)), height), (float3)0.0001, (float3)0.9999);
    float3 before = pow(beyond, (float3)(1.0 - exp(-ray.away * max(view.z, 0.05) / 8000.0)));
    float3 air = rdr2_sky_radiance(normalize(float3(view.xy, max(view.z, 0.0))), height) * (1.0 - before) / (1.0 - beyond);
    float3 colour = ray.colour * before + (1.0 - ray.through) * air;
    float4 high = rdr2_cloud_high(view);
    float4 result = float4((colour + ray.through * high.rgb) / RDR2_AMBIENT_SCALE, 1.0 - ray.through * high.a);
    bool4 finite = (result == result) & (abs(result) < (float4)65000.0);
    clouds_out[at] = select(finite, result, (float4)0.0);
}

Texture2D<float> clouds_depth : register(t9, space3);
Texture2D<float4> clouds_shown : register(t10, space3);
Texture2D<float4> clouds_away_shown : register(t11, space3);
Texture2D<float4> clouds_high_shown : register(t12, space3);

struct Rdr2CloudsVarying {
    float4 position : SV_Position;
    float2 ndc : LOC0;
};

Rdr2CloudsVarying vs_rdr2_clouds(uint index : SV_VertexID)
{
    index += firstVertex;
    float2 corners[3] = { float2(-1.0, -1.0), float2(3.0, -1.0), float2(-1.0, 3.0) };
    Rdr2CloudsVarying result = (Rdr2CloudsVarying)0;
    result.position = float4(corners[index], 0.0, 1.0);
    result.ndc = corners[index];
    return result;
}

// The clouds' light, and how much of what's behind them is seen: all of it where something drawn stands before them.
float4 fs_rdr2_clouds(Rdr2CloudsVarying input) : SV_Target0
{
    float2 uv = float2(input.ndc.x * 0.5 + 0.5, 0.5 - input.ndc.y * 0.5);
    float4 shown = clouds_shown.SampleLevel(dome_sampler, uv, 0.0);
    float depth = clouds_depth.Load(int3((int2)input.position.xy, 0));
    if (depth > 0.0) {
        Rdr2Night night = dome.night;
        float3 ray = night.rays[0].xyz + night.rays[1].xyz * input.ndc.x + night.rays[2].xyz * input.ndc.y;
        float distance = night.rays[2].w / depth * length(ray);
        float before = clouds_away_shown.SampleLevel(dome_sampler, uv, 0.0).r;
        float part = saturate((distance - before) / max(before * 0.02, 20.0));
        if (part <= 0.0) {
            discard;
        }
        shown = lerp(float4(0.0, 0.0, 0.0, 1.0), shown, part);
    } else {
        float4 high = clouds_high_shown.SampleLevel(dome_sampler, uv, 0.0);
        shown = float4(shown.rgb + shown.a * high.rgb, shown.a * high.a);
    }
    return shown;
}
