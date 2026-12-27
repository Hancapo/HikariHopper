// GTA V's coronas: the glow it draws on its lights, each a camera-facing sprite of graphics.ytd's "corona",
// added over the world after it's drawn, as the game draws them (before the lens flare). One instanced
// draw: each corona's first layer, its second (the next-gen coronas turn the two opposite ways), then its anamorphic
// flare ("flare_animorphic"); four corners each.
//   - What the game registers each corona with (a map light or
//     a LOD light) and how it then sizes, biases towards the camera and fades it
//     are worked out here per vertex from the camera, which the game does on the CPU each
//     frame: the lights' own values come once, as they're bound.
//   - Then the im effect's VS_corona and PS_corona as Enhanced has them: how much of the corona the scene's depth hides round
//     its middle (24 taps of a Poisson disc), its fade at the screen's edges and near the camera, the fog over it (the
//     game's height fog, haze and all), and the texture squared twice.
//   - Left out: Enhanced's second layer of occluders (a depth and its opacity; the scene's depth alone here), the
//     coronas in reflections and under water.
// Put after Scene/scene.hlsl, Scene/sky_system.hlsl and Gta5/sky.hlsl: the fog's constants are the sky's.

struct CoronaFrame {
    // The view's third row (gWorldView[2]), which the game's near fade measures with.
    float4 view_row;
    // The slow and fast rotations, the screen's size in the world a metre away per pixel, m_doNGCoronas.
    float4 rotation;
    // The sprites' size multiplier (2.5 times sprite_size), sprite_brightness, the screen-space expansion, the LOD
    // lights' corona size (times the size multiplier).
    float4 sprite;
    // sizeScaleGlobal, intensityScaleGlobal, the two layers' multipliers.
    float4 scales;
    // The z-bias's clamp, its multiplier far off, and how much of a corona's final size it is.
    float4 zbias;
    // Where the z-bias's multiplier starts and reaches its full, the LOD lights' z-bias, and the sun-lit lights' scale.
    float4 zbias_far;
    // m_scaleRampUp, the cosine of its angle, flareMinAngleDegToFadeIn in radians, screenEdgeMinDistForFade.
    float4 ramp;
    // occlusionSizeScale, occlusionSizeMax, one over the target's width.
    float4 occlusion;
    // dir.mult.fadeoff start and distance, light_falloff_mult, the LOD lights' corona intensity multiplier.
    float4 fade;
    // The small lights' reach and fade range, squared; lodlight.corona.size.
    float4 small;
    // Each LOD light category's corona range, squared.
    float4 corona_range;
    // flareCoronaSizeRatio, its horizontal and vertical screen-centre size multipliers.
    float4 flare;
    float4 flare_shift;
    float4 base_value;
    // How many coronas there are.
    uint4 count;
    float4 spare[3];
};

// A corona as it's registered (GtaCoronaInstance).
struct Corona {
    float3 position;
    // Its flags, then its cone's inner and outer angles in degrees.
    uint packed;
    float3 direction;
    uint colour;
    float size;
    float intensity;
    float falloff;
    float extent;
    uint kind;
    float fade_distance;
    uint light_flags;
    float light_intensity;
    // Its hours and flashiness, which the frame's corona_lights have from it.
    uint time_flags;
    uint flashiness;
    uint2 spare;
};

ConstantBuffer<CoronaFrame> frame : register(b8, space2);
ByteAddressBuffer coronas : register(t9, space2);
Texture2D<float> scene_depth : register(t10, space2);
Texture2D<float4> corona_map : register(t11, space2);
Texture2D<float4> flare_map : register(t12, space2);
static const SamplerState corona_sampler = samplers[samplerIndices1[13]];
// How much of each corona's light is on this frame: its hours and its flashing (GtaCoronas.LightMultipliers).
ByteAddressBuffer corona_lights : register(t14, space2);

// The corona's flags.
static const uint HAS_DIRECTION = 2u;
static const uint DONT_RENDER_FLARE = 16u;
static const uint FADEOFF_DIR_MULT = 32u;
static const uint DONT_ROTATE = 128u;
static const uint DONT_RAMP_UP = 256u;

// What it's registered from (GtaCoronas.Kind*).
static const uint KIND_LOD = 1u;
static const uint KIND_INTERIOR = 8u;
static const uint KIND_FIXED_SIZE = 16u;
static const uint KIND_FROM_SUN = 32u;
static const uint KIND_CORONA_ONLY = 64u;

// The lights' flags its category is read from.
static const uint LIGHT_FAR_LOD_LIGHT = 4194304u;
static const uint LIGHT_FORCE_MEDIUM_LOD_LIGHT = 268435456u;

// The im effect's Poisson disc: two taps a row.
static const float4 POISSON[12] = {
    float4(0.7729676, -0.2221565, 0.5282406, -0.8028475),
    float4(0.2629631, -0.07523455, 0.8237055, -0.5561877),
    float4(0.5696832, 0.121086, 0.3988842, -0.4114171),
    float4(0.4400159, 0.4879902, -0.03464016, 0.176342),
    float4(-0.1203233, -0.5860488, 0.2004656, -0.6874188),
    float4(-0.258614, -0.1630804, -0.6883209, -0.6355559),
    float4(-0.3450861, -0.8480957, -0.3628126, 0.6144199),
    float4(0.06174967, 0.5069199, 0.9773164, 0.2086624),
    float4(0.7894329, 0.4902646, -0.7023129, -0.07146062),
    float4(-0.4953414, 0.233821, 0.1793105, 0.9625847),
    float4(-0.9309751, -0.327397, -0.9129849, 0.2416974),
    float4(-0.2172657, 0.9727083, -0.6971195, 0.5296693),
 };

struct CoronaVarying {
    float4 position : SV_Position;
    float2 uv : LOC0;
    float3 colour : LOC1;
    // One for a flare: its texture, and no base value.
    nointerpolation uint flare : LOC2;
};

CoronaVarying corona_hidden()
{
    CoronaVarying result = (CoronaVarying)0;
    result.position = float4(2.0, 2.0, 0.5, 1.0);
    result.uv = (float2)0.0;
    result.colour = (float3)0.0;
    result.flare = 0u;
    return result;
}

float4 corona_clip(float3 world)
{
    return mul(float4(world - scene.origin.xyz, 1.0), scene.view_projection);
}

// How far a small light's corona has faded with distance, as its LOD light's would.
float small_light_fade(float distance_squared)
{
    return saturate((distance_squared - (frame.small.x - frame.small.y)) / frame.small.y);
}

// The light's category, as the game sorts its lights.
uint light_category(uint kind, float radius, float intensity, float extent, uint flags)
{
    if ((flags & LIGHT_FAR_LOD_LIGHT) != 0u) {
        return 2u;
    }
    float length = radius;
    if (((kind >> 8u) & 255u) == 4u) {
        length = 2.0 * radius + extent;
    }
    if ((flags & LIGHT_FORCE_MEDIUM_LOD_LIGHT) != 0u || (length >= 10.0 && intensity >= 1.0)) {
        return 1u;
    }
    return 0u;
}

// The fog's amount: the height fog, then the haze over what it leaves.
float corona_fog(float3 ray)
{
    return gta_fog_amount(sky.fog, ray);
}

// Whether the scene at a point of the screen (in NDC) is no nearer than depth (near over distance, reversed Z).
float corona_tap(float2 ndc, float depth)
{
    float2 size = (float2)(dimensions(scene_depth));
    float2 uv = ndc * float2(0.5, -0.5) + 0.5;
    int2 texel = (int2)(clamp(floor(uv * size), (float2)0.0, size - 1.0));
    return (scene_depth.Load(int3(texel, 0)) <= depth ? 1.0 : 0.0);
}

CoronaVarying vs_gta_corona(uint vertex : SV_VertexID, uint instance : SV_InstanceID)
{
    vertex += firstVertex;
    instance += firstInstance;
    uint count = max(frame.count.x, 1u);
    uint layer = instance / count;
    Corona c = coronas.Load<Corona>((instance % count) * sizeof(Corona));
    uint flags = c.packed & 65535u;
    float3 eye = scene.eye.xyz;
    float3 to_eye = eye - c.position;
    float distance_squared = dot(to_eye, to_eye);
    float distance = sqrt(distance_squared);
    float fade_out = saturate((distance - frame.fade.x) / frame.fade.y);
    bool spot = (flags & HAS_DIRECTION) != 0u;

    // The corona as the game registers it.
    float size = (float)0;
    float intensity = (float)0;
    float zbias = (float)0;
    if ((c.kind & KIND_LOD) != 0u) {
        uint category = (c.kind >> 1u) & 3u;
        if (!(distance_squared <= frame.corona_range[category])) {
            return corona_hidden();
        }
        intensity = c.intensity * frame.sprite.y * frame.fade.w;
        if (category == 0u) {
            intensity *= 1.0 - small_light_fade(distance_squared);
        }
        if (spot) {
            // Facing away, it isn't registered at all.
            float3 forward = lerp(to_eye / distance, c.direction, fade_out);
            if (!(intensity * dot(c.direction, forward) > 0.0)) {
                return corona_hidden();
            }
        }
        size = frame.sprite.w;
        zbias = frame.zbias_far.z;
    } else {
        bool interior = (c.kind & KIND_INTERIOR) != 0u;
        float light = c.light_intensity * corona_lights.Load<float>((instance % count) * 4);
        if ((c.kind & KIND_FROM_SUN) != 0u) {
            light *= frame.zbias_far.w;
        }
        if (!(light > 0.0)) {
            return corona_hidden();
        }
        float size_multiplier = 2.5;
        float intensity_multiplier = light;
        if (!interior) {
            size_multiplier = frame.sprite.x;
            intensity_multiplier *= frame.sprite.y;
        }
        float radius = c.falloff * (!interior && (c.kind & KIND_CORONA_ONLY) == 0u ? frame.fade.z : 1.0);
        uint category = light_category(c.kind, radius, light, c.extent, c.light_flags);
        if (spot && category > 0u) {
            flags |= FADEOFF_DIR_MULT;
        }
        float light_fade = saturate((c.fade_distance - distance) / 10.0);
        if ((c.kind & KIND_FIXED_SIZE) != 0u) {
            size = c.size * size_multiplier;
            intensity_multiplier *= light_fade;
        } else {
            if (category == 0u) {
                intensity_multiplier *= 1.0 - small_light_fade(distance_squared);
            }
            // Towards the LOD light's size as the map light fades out to it.
            float towards = saturate((light_fade - 0.75) / 0.25);
            size = lerp(frame.small.z, c.size, towards) * size_multiplier;
        }
        zbias = size * frame.zbias.w;
        intensity = c.intensity * intensity_multiplier;
        if (!(intensity > 0.0 && size > 0.0)) {
            return corona_hidden();
        }
    }

    // None for a light off the screen.
    float4 light_clip = corona_clip(c.position);
    if (!(light_clip.w > 0.0 && abs(light_clip.x) <= light_clip.w && abs(light_clip.y) <= light_clip.w)) {
        return corona_hidden();
    }
    float final_intensity = intensity;
    float fade_for_size = 1.0;
    float fade_for_flare = 1.0;
    if (spot) {
        float inner = cos(radians(float((c.packed >> 16u) & 255u)));
        float outer = cos(radians(float(c.packed >> 24u)));
        float facing = dot(c.direction, to_eye / distance);
        fade_for_size = saturate(saturate((facing - inner) / (1.0001 - inner)) + saturate((facing - outer) / (1.0001 - outer)));
        // Its view threshold is one: no remapping.
        float fade_for_intensity = fade_for_size;
        if ((flags & FADEOFF_DIR_MULT) != 0u) {
            fade_for_intensity = lerp(fade_for_intensity, 1.0, fade_out);
            fade_for_size = lerp(fade_for_size, 1.0, fade_out);
        }
        final_intensity *= fade_for_intensity * frame.scales.y;
        fade_for_flare = fade_for_size;
    }
    if (!(final_intensity > 0.0)) {
        return corona_hidden();
    }
    float3 camera_to = c.position - eye;
    float z = dot(camera_to, scene.forward.xyz);
    float final_size = size * frame.scales.x;
    float bias = clamp(zbias, frame.zbias.x, frame.zbias.y) / z;
    bias *= 1.0 + (frame.zbias.z - 1.0) * clamp((z - frame.zbias_far.x) / (frame.zbias_far.y - frame.zbias_far.x), 0.0, 1.0);
    float expansion = lerp(frame.sprite.z, 0.0, fade_out);
    final_size *= z * (expansion * frame.rotation.z + 1.0 / (z + max(0.0, z)));
    final_size *= fade_for_size;
    float3 position = c.position - camera_to * bias;
    final_size -= final_size * bias;
    if (!(final_size > 0.0)) {
        return corona_hidden();
    }
    bool render_flare = spot && fade_for_flare >= frame.ramp.z && (flags & DONT_RENDER_FLARE) == 0u;
    float rotation_blend = 0.0;
    if (spot && (flags & DONT_RAMP_UP) == 0u && frame.rotation.w > 0.5) {
        float along = dot(c.direction, to_eye);
        if (along > 0.0) {
            rotation_blend = clamp((along / distance - frame.ramp.y) / (1.0 - frame.ramp.y), 0.0, 1.0);
            final_size *= lerp(1.0, frame.ramp.x, rotation_blend);
        }
    }

    // Its corners: right and the camera's up as the game has it (screen down), with the texture's corner at each.
    float2 corner = float2(float(vertex & 1u), float(vertex >> 1u)) * 2.0 - 1.0;
    float2 uv = float2(corner.x * 0.5 + 0.5, corner.y * 0.5 + 0.5);
    float3 camera_up = -scene.up.xyz;
    float3 right = scene.right.xyz * final_size;
    float3 up = camera_up * final_size;
    float3 rgb = float3(float(c.colour & 255u), float((c.colour >> 8u) & 255u), float((c.colour >> 16u) & 255u));
    float3 colour = (float3)0;
    uint flare = 0u;
    if (layer == 2u) {
        // Each flare: stretched across the screen the further it is from the middle, sideways or up and down by
        // which quarter it's in, its colour shifted to blue, faded in as it faces the camera.
        if (!render_flare) {
            return corona_hidden();
        }
        flare = 1u;
        float angle = saturate(dot(c.direction, normalize(eye - position)));
        float4 clip = corona_clip(position);
        float2 ndc = clip.xy / clip.w;
        float scalar = saturate(abs(abs(ndc.x) - abs(ndc.y)));
        scalar *= scalar;
        float2 rotated = float2(ndc.x * 0.707 + ndc.y * 0.707, ndc.y * 0.707 - ndc.x * 0.707);
        bool same_sign = ((asuint(rotated.x) ^ asuint(rotated.y)) >> 31u) == 0u;
        float horizontal = 1.0 + (same_sign ? 0.0 : scalar) * (frame.flare.y - 1.0);
        float vertical = 1.0 + (same_sign ? scalar : 0.0) * (frame.flare.z - 1.0);
        right = scene.right.xyz * (final_size * frame.flare.x) * horizontal;
        up = camera_up * (final_size * frame.flare.x) * vertical;
        // A vertical flare's texture turned a quarter.
        if (vertical > 1.0) {
            uv = float2(uv.y, 1.0 - uv.x);
        }
        // The shift goes through the colour's bytes, as the game's Color32 does.
        colour = floor(rgb / 255.0 * frame.flare_shift.rgb * 255.0) / 255.0 * (final_intensity * clamp(angle - frame.ramp.z, 0.0, 1.0));
    } else {
        // Each corona: one layer, or two turning opposite ways for the next-gen coronas.
        bool rotating = !((flags & DONT_ROTATE) != 0u || frame.rotation.w < 0.5);
        if (layer == 1u && !rotating) {
            return corona_hidden();
        }
        if (rotating) {
            float angle = (1.0 - rotation_blend) * frame.rotation.x + rotation_blend * frame.rotation.y;
            float s = (layer == 1u ? -1.0 : 1.0) * sin(angle);
            float k = cos(angle);
            float3 turned = k * right + s * up;
            up = k * up - s * right;
            right = turned;
        }
        colour = rgb / 255.0 * ((layer == 1u ? frame.scales.w : frame.scales.z) * final_intensity);
    }
    float3 world = position + corner.x * right + corner.y * up;

    // VS_corona: how much of it the scene hides round its middle, faded at the screen's edge and close to the camera.
    float half_size = length(world - position) * 0.707106781;
    float near_fade = 1.0;
    if (flare == 0u && length(position - eye) < half_size) {
        float along = dot(frame.view_row.xyz, position - eye);
        if (along > -half_size) {
            near_fade = saturate((1.0 - along / half_size) * 0.5);
        }
    }
    float4 middle_clip = corona_clip(position);
    float4 corner_clip = corona_clip(world);
    float over_w = 1.0 / middle_clip.w;
    float3 middle = middle_clip.xyz * over_w;
    float2 delta = corner_clip.xy * over_w - middle.xy;
    float radius = min(length(delta) * frame.occlusion.x, frame.occlusion.y * 2.0 * frame.occlusion.z);
    float shown = 0.0;
    for (int i = 0; i < 12; i++) {
        float4 taps = middle.xyxy + POISSON[i] * radius;
        shown += corona_tap(taps.xy, middle.z) + corona_tap(taps.zw, middle.z);
    }
    float2 edge = saturate(abs(middle.xy) - frame.ramp.w);
    float edge_fade = 1.0 - saturate(max(edge.x, edge.y) / (1.0001 - frame.ramp.w));
    float visible = shown / 24.0 * edge_fade;
    visible *= visible;
    CoronaVarying result = (CoronaVarying)0;
    result.position = (visible > 0.0 ? corner_clip : middle_clip);
    result.uv = uv;
    result.colour = colour * (near_fade * visible * (1.0 - corona_fog(world - eye)));
    result.flare = flare;
    return result;
}

// PS_corona: the texture's red squared twice, and the base value where it isn't black (none for the flares).
float4 fs_gta_corona(CoronaVarying inputData) : SV_Target0
{
    float glow = corona_map.Sample(corona_sampler, inputData.uv).r;
    float streak = flare_map.Sample(corona_sampler, inputData.uv).r;
    float t = (inputData.flare == 1u ? streak : glow);
    float base = (t < 1.0 / 255.0 ? 0.0 : 1.0);
    float3 base_value = (inputData.flare == 1u ? (float3)0.0 : frame.base_value.rgb);
    float t2 = t * t;
    return float4(t2 * t2 * inputData.colour + base * base_value, base);
}
