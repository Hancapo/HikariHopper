// GTA V's distant LOD lights: each light of its medium and large distlodlights_* maps a camera-facing sprite of
// graphics.ytd's "distant_light", added over the world after its blended surfaces and before the coronas, tested against
// the scene's depth and writing none, as the im effect's VS_DistantLights3d and PS_DistantLights draw them (checked
// against Enhanced's).
//   - Size: distantlights.size across twice, doubled once the camera is distantlights.sizeDist above sizeDistStart;
//     never drawn smaller than sizeMin times sizeUpscale over 1024 of the half screen's width, its light spread over
//     what it grew by.
//   - Where: from the category's corona range out (lodlight.medium.corona.range, lodlight.large.corona.range), with a
//     hard cut, the coronas being nearer; as far as the game has the light's map streamed in (which lights are drawn).
//     The traffic's (GtaTrafficLights) from 400 m, fading in over the next 600 m.
//   - Light: its colour (as stored, linear) by its intensity byte, by the hour's fade (the street lights' hours or the
//     others'), by distantlights.streetlight.HDRIntensity and sprite_brightness, by what the fog leaves of it (the
//     coronas' fog), and brighter far off, up to sixteen times by 2.5 km; then the texture's red to the fourth power,
//     the flicker and the twinkle (graphics.ytd's "waternoise", per metre and per 512 m patch, slowly moving).
//   - Left out: Enhanced's second layer of occluders (a depth and its opacity), as the coronas leave it out, and the
//     sprites in water reflections.
// Put after Scene/scene.hlsl, Scene/sky_system.hlsl, Gta5/fog.hlsl and Gta5/sky.hlsl: the fog's constants are the sky's.

struct DistantFrame {
    // The camera's right, then the sprites' size across.
    float4 right;
    // The camera's up, then how much a sprite grows by per metre of view depth to stay its smallest.
    float4 up;
    // The camera's forward, then the HDR intensity (streetlight.HDRIntensity by sprite_brightness).
    float4 forward;
    // The camera in the world, then the noise's time (game milliseconds by twinkleSpeed over 256).
    float4 eye;
    // Where the traffic's lights start (x), each category's corona range (medium in y, large in z), then the flicker's depth.
    float4 near;
    // The hour's fade as a byte's worth (0 to 255) for the others and for the street lights, then the twinkle's depth
    // (twinkleAmount by sprite_distant_light_twinkle).
    float4 alpha;
    // The traffic's fade-in (refMipBlurParams): on, from where, over how far; off for the LOD lights.
    float4 fade_in;
};

// A light as GtaDistantLights.Light lays it out.
struct DistantLight {
    float3 position;
    // 0xIIRRGGBB.
    uint rgbi;
    // Its category in the low four bits, then whether it is a street light.
    uint kind;
    uint spare0;
    uint spare1;
    uint spare2;
};

ConstantBuffer<DistantFrame> distant : register(b1, space2);
ByteAddressBuffer distant_lights : register(t2, space2);
Texture2D<float4> distant_map : register(t3, space2);
Texture2D<float4> water_noise : register(t4, space2);
static const SamplerState distant_sampler = samplers[samplerIndices1[5]];
static const SamplerState noise_sampler = samplers[samplerIndices1[6]];

struct DistantVarying {
    float4 position : SV_Position;
    float3 colour : LOC0;
    float2 uv : LOC1;
    // The light's place across the ground, where the noise is read.
    nointerpolation float2 place : LOC2;
};

DistantVarying vs_distant_light(uint vertex : SV_VertexID, uint instance : SV_InstanceID)
{
    vertex += firstVertex;
    instance += firstInstance;
    DistantVarying output = (DistantVarying)0;
    DistantLight light = distant_lights.Load<DistantLight>(instance * sizeof(DistantLight));
    // The strip's corners: (1, 0), (0, 0), (1, 1), (0, 1).
    float2 corner = float2(((vertex & 1u) == 1u ? 0.0 : 1.0), (vertex >= 2u ? 1.0 : 0.0));
    float3 ray = light.position - distant.eye.xyz;
    float distance = length(ray);
    // Never smaller than its smallest: grown by the view depth, its light spread over what it grew by.
    float grow = max(1.0, dot(ray, distant.forward.xyz) * distant.up.w);
    uint category = light.kind & 15u;
    float near = (category == 3u ? distant.near.x : (category == 2u ? distant.near.z : distant.near.y));
    float shown = (distance >= near ? 1.0 : 0.0);
    float fade = ((light.kind & 16u) != 0u ? distant.alpha.y : distant.alpha.x);
    // The intensity byte by the hour's, as the game packs it again.
    float intensity = floor(float(light.rgbi >> 24u) * fade / 255.0);
    float alpha = shown / (grow * grow) * (1.0 - gta_fog_amount(sky.fog, ray));
    if (distant.fade_in.x != 0.0) {
        alpha *= saturate((distance - distant.fade_in.y) / distant.fade_in.z);
    }
    float boost = 1.0 + 15.0 * saturate((distance - 500.0) / 2000.0);
    float3 rgb = float3(float((light.rgbi >> 16u) & 255u), float((light.rgbi >> 8u) & 255u), float(light.rgbi & 255u)) / 255.0;
    output.colour = rgb * (intensity / 255.0) * distant.forward.w * alpha * boost;
    // Gone to a point where nothing of it shows.
    float size = (alpha > 0.0 && intensity > 0.0 ? distant.right.w * grow : 0.0);
    float3 place = light.position + (distant.right.xyz * (corner.x - 0.5) + distant.up.xyz * (corner.y - 0.5)) * size;
    output.position = mul(float4(place - scene.origin.xyz, 1.0), scene.view_projection);
    output.uv = corner;
    output.place = light.position.xy;
    return output;
}

float4 fs_distant_light(DistantVarying input) : SV_Target0
{
    float t = distant_map.Sample(distant_sampler, input.uv).r;
    float t2 = t * t;
    float time = distant.eye.w;
    float flicker = lerp(1.0 - distant.near.w, 1.0, water_noise.Sample(noise_sampler, input.place + time).g);
    float twinkle = lerp(1.0 - distant.alpha.z, 1.0, water_noise.Sample(noise_sampler, input.place / 512.0 + time).g);
    return float4(input.colour * flicker * twinkle * t2 * t2, 1.0);
}
