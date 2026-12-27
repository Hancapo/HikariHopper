// GTA V's sky in its world, as the game draws it (its sky_system effect, the same in Enhanced): the sky dome
// (vs/ps_sky_normal_*), the moon and the sun's disc over it (vs/ps_moon, vs/ps_sun), and the cloud noise the dome's
// clouds are made from, drawn first each frame. The constants are those the game derives from the
// timecycle (GtaSky.cs); the dome and its textures are the game's own (models/skydome.ydd, textures/skydome.ytd).
//   - The dome is the game's model, 20 km across, centred under the camera at the water's level. Its gradient and fog
//     are worked out per vertex, as the game's are; the sun's glow, the clouds, their light, the stars and the dither
//     per pixel.
//   - Fog is the game's height fog without its haze (Gta5/fog.hlsl's gta_fog_no_haze), as the sky's passes take it.
//   - The game draws the sky after the world, at the far plane, where nothing else was; here it goes first and the world
//     over it. Its alpha says how much of the sun and moon shows through (the horizon and the clouds hide them); once
//     they're drawn the sky covers the frame, which the tone map then takes whole.
//   - Left out: the sky plane under the horizon (the ocean covers it) and the fog rays. The cloud hats, the game's own
//     models drawn after the sky, are Gta5/cloud_hats.hlsl's.
// Put after Scene/scene.hlsl, Scene/sky_system.hlsl and Gta5/fog.hlsl.

struct GtaSky {
    // azimuthEastColor, with azimuthTransitionPosition in w.
    float4 azimuth_east;
    // azimuthWestColor, with hdrIntensity in w.
    float4 azimuth_west;
    // azimuthTransitionColor, with horizonLevel (the water's) in w.
    float4 azimuth_transition;
    // zenithColor, with starfieldIntensity in w.
    float4 zenith;
    // zenithTransitionColor, with moonIntensity in w.
    float4 zenith_transition;
    // zenithConstants: the transition's height, its east and west blends, one less the zenith blend's start.
    float4 zenith_constants;
    // sunColor, with the sun's disc radius in metres at the dome in w.
    float4 sun_colour;
    // sunColorHdr, with the moon's disc radius in w.
    float4 sun_colour_hdr;
    // sunDiscColorHdr.
    float4 sun_disc_colour_hdr;
    // sunConstants: 2g, 1 + gÃ‚Â², the glow's scale, its intensity.
    float4 sun_constants;
    // sunDirection and moonDirection, as the game sets them: where each is on the dome, from the world's origin.
    float4 sun_direction;
    float4 moon_direction;
    // sunPosition and moonPosition: where each is on the dome.
    float4 sun_position;
    float4 moon_position;
    // cloudBaseMinusMidColour, cloudMidColour, cloudShadowMinusBaseColourTimesShadowStrength.
    float4 cloud_base_minus_mid;
    float4 cloud_mid;
    float4 cloud_shadow_minus_base;
    // cloudDetailConstants: the edge detail's strength and scale, the overall detail's strength and scale.
    float4 cloud_detail;
    // cloudConstants1: base strength, density multiplier, density bias, fade out.
    float4 cloud_constants1;
    // cloudConstants2: shadow strength, offset, overall colour strength, HDR intensity.
    float4 cloud_constants2;
    // smallCloudConstants: detail scale, detail strength, density multiplier, density bias.
    float4 small_cloud;
    // smallCloudColorHdr.
    float4 small_cloud_colour;
    // effectsConstants: the sun's influence radius and scatter intensity, the moon's.
    float4 effects;
    // speedConstants: the small clouds', the overall detail's and the edge detail's offsets.
    float4 speed;
    // The lunar cycle: where the moon's light comes from, across its disc.
    float4 lunar_cycle;
    // moonColor.
    float4 moon_colour;
    // The cloud noise: noiseFrequency, noiseScale, noiseThreshold, noiseSoftness; then noiseDensityOffset and
    // noisePhase.
    float4 noise;
    float4 noise_phase;
    // Which of the game's passes are on: the sun, the moon, the clouds, the stars (one or nought each).
    float4 passes;
    // The fog (Gta5/fog.hlsl), as the game sets it.
    GtaFog fog;
    // The camera, in the world.
    float4 camera;
};

ConstantBuffer<GtaSky> sky : register(b0, space2);
static const SamplerState sky_wrap = samplers[samplerIndices1[1]];
static const SamplerState sky_clamp = samplers[samplerIndices1[2]];
Texture2D<float4> perlin_map : register(t3, space2);
Texture2D<float4> high_detail_map : register(t4, space2);
Texture2D<float4> dither_map : register(t5, space2);
Texture2D<float4> star_map : register(t6, space2);
Texture2D<float4> moon_map : register(t7, space2);

// The dome's and the sun's and moon's distance (DOME_RADIUS), and the distance their fog is taken at.
static const float DOME_RADIUS = 20000.0;
static const float DISC_FOG_DISTANCE = 25000.0;

// A clip position at the far plane (depth nought in reversed Z), as the game forces the sky's depth to it.
float4 sky_clip(float3 world)
{
    float4 clip = mul(float4(world - scene.origin.xyz, 1.0), scene.view_projection);
    return float4(clip.xy, 0.0, clip.w);
}

// sphericalWarpOffset.
float2 spherical_warp_offset(float2 uv, float2 offset)
{
    float2 t = 2.0 * uv - 1.0;
    return offset * (1.0 - dot(t, t));
}

// From the east (0) to the west (1) by how far a direction faces west.
float azimuth_blend(float3 d)
{
    return sqrt(max(-d.x * 0.5 + 0.5, 0.0));
}

// ---------------------------------------------------------------------------------------------------------------------
// The cloud noise: three octaves of the base noise, one per channel, as the game draws it into its
// 512 by 512 map each frame.

struct PerlinVarying {
    float4 position : SV_Position;
    float2 uv : LOC0;
};

ConstantBuffer<GtaSky> perlin_sky : register(b0, space2);
static const SamplerState perlin_wrap = samplers[samplerIndices1[1]];
Texture2D<float4> noise_map : register(t2, space2);

PerlinVarying vs_gta_perlin(uint index : SV_VertexID)
{
    index += firstVertex;
    float2 corner = float2(float((index << 1u) & 2u), float(index & 2u));
    PerlinVarying result = (PerlinVarying)0;
    result.position = float4(corner * 2.0 - 1.0, 0.0, 1.0);
    // vs_perlin: the map's top-left is (0, 0).
    result.uv = float2(corner.x, 1.0 - corner.y);
    return result;
}

float4 fs_gta_perlin(PerlinVarying inputData) : SV_Target0
{
    float4 n = perlin_sky.noise;
    float2 p = ((inputData.uv - 0.5) * n.y + 0.5) / 128.0 + perlin_sky.noise_phase.yz;
    float total = 0.0;
    float amplitude = 1.0;
    for (int i = 0; i < 3; i++) {
        float3 value = (noise_map.Sample(perlin_wrap, p).xyz - 0.5) * 2.0;
        total += value[i] * amplitude;
        p *= n.x;
        amplitude *= 0.5;
    }
    float noise = total / 1.75 * 0.5 + 0.5;
    float low = n.z - n.w;
    float high = n.z + n.w;
    float offset = perlin_sky.noise_phase.x;
    return float4(smoothstep(low, high, noise), smoothstep(low + offset, high + offset, noise), noise, 0.0);
}

// ---------------------------------------------------------------------------------------------------------------------
// The dome.

struct DomeIn {
    float3 position : LOC0;
    float2 uv0 : LOC1;
    float2 uv1 : LOC2;
};

struct DomeVarying {
    float4 position : SV_Position;
    // The clouds' coordinates, and the base layer's, pushed away from the sun.
    float4 uv : LOC0;
    // Where the vertex is in the world, and how far above the horizon (the sun and moon fade below it).
    float4 world : LOC1;
    // The gradient, by the sky's brightness.
    float3 colour : LOC2;
    // The edge detail's coordinates, then the overall detail's.
    float4 detail : LOC3;
    // The dither's, then the small clouds'.
    float4 dither_small : LOC4;
    float2 stars : LOC5;
    float4 fog : LOC6;
};

DomeVarying vs_gta_sky(DomeIn inputData)
{
    // The dome under the camera, at the water's level: the sun's height on it doesn't change with the camera's.
    float3 camera = sky.camera.xyz;
    float3 centre = float3(camera.xy, sky.azimuth_transition.w);
    float3 world = centre + inputData.position * DOME_RADIUS;
    DomeVarying result = (DomeVarying)0;
    result.position = sky_clip(world);
    result.fog = gta_fog_no_haze(sky.fog, world - camera);
    float3 view = normalize(world - centre);
    result.colour = sky_gradient(sky.azimuth_east.rgb, sky.azimuth_transition.rgb, sky.azimuth_west.rgb, sky.azimuth_east.w,
        sky.zenith.rgb, sky.zenith_transition.rgb, sky.zenith_constants, azimuth_blend(view), abs(view.z)) * sky.azimuth_west.w;
    result.world = float4(world, saturate(saturate(dot(normalize(world), float3(0.0, 0.0, 1.0))) / 0.2));
    float2 offset = (sky.cloud_constants2.y / 10.0) * (sky.sun_direction.xyz - view).xy;
    result.uv = float4(inputData.uv0, inputData.uv0 + spherical_warp_offset(inputData.uv0, -offset));
    result.detail = float4(((inputData.uv0 - 0.5) + sky.speed.z) * sky.cloud_detail.y, ((inputData.uv0.yx - 0.5) + sky.speed.y) * sky.cloud_detail.w);
    result.dither_small = float4(inputData.uv1 * 64.0, ((inputData.uv0 - 0.5) + sky.speed.x) * sky.small_cloud.x);
    result.stars = inputData.uv1 * 12.0;
    return result;
}

float4 fs_gta_sky(DomeVarying inputData) : SV_Target0
{
    float2 perlin = perlin_map.Sample(sky_wrap, inputData.uv.xy).xz;
    float2 offset_perlin = perlin_map.Sample(sky_wrap, inputData.uv.zw).xy;
    float detail_overall = high_detail_map.Sample(sky_wrap, inputData.detail.zw).x - 0.5;
    float2 detail_edge = float2(high_detail_map.Sample(sky_wrap, inputData.detail.xy).x, high_detail_map.Sample(sky_wrap, inputData.dither_small.zw).x) - 0.5;
    float dither = dither_map.Sample(sky_wrap, inputData.dither_small.xy).x - 0.5;
    float3 stars = star_map.Sample(sky_wrap, inputData.stars).rgb;

    float3 view = normalize(inputData.world.xyz);
    float moon_angle = dot(view, sky.moon_direction.xyz);

    // The sun's glow, over the gradient rather than added to it.
    float4 sc = sky.sun_constants;
    float cos_theta = dot(view, -sky.sun_direction.xyz);
    float phase = (1.0 + cos_theta * cos_theta) / pow(sc.y - sc.x * cos_theta, 1.5) * sc.z;
    float3 colour = inputData.colour * saturate(1.0 - phase) + sky.sun_colour_hdr.rgb * saturate(phase) * sc.w;
    float sun_cos = saturate(-cos_theta);

    // The clouds: the large ones in x, the small filler ones in y.
    float4 c1 = sky.cloud_constants1;
    float4 c2 = sky.cloud_constants2;
    float4 cd = sky.cloud_detail;
    float4 sm = sky.small_cloud;
    float base = offset_perlin.x + detail_overall * c2.z * cd.z;
    base = base * c1.x * perlin.x;
    float2 detail = float2(detail_overall, 1.0 - perlin.y) * float2(cd.z, sm.y);
    detail += detail_edge * float2(cd.x, sm.y) * saturate(1.0 - base * 2.0) * perlin.y;
    float2 cloud = float2(perlin.x, 0.0) + detail;
    float2 density = saturate(float2(c1.y, sm.z) * cloud - float2(c1.z, sm.w));
    float2 amount = density * density * saturate(view.z * 5.0 - c1.w);
    float shadow = offset_perlin.y + detail.x;
    float3 cloud_colour = base * (shadow * sky.cloud_shadow_minus_base.rgb + sky.cloud_base_minus_mid.rgb) + sky.cloud_mid.rgb;
    bool clouds_on = sky.passes.z > 0.5;
    amount = (clouds_on ? amount : (float2)0.0);
    float dimming = (clouds_on ? amount.x + amount.y * 0.3 * saturate(1.0 - amount.x) : 0.0);
    float noise = (clouds_on ? cloud.x : perlin.x);
    colour = lerp(colour, sky.small_cloud_colour.rgb, amount.y);
    colour = lerp(colour, cloud_colour * c2.w, amount.x);

    // The sun's and moon's light through the clouds near them (calcEffectsData*).
    float2 influence = 1.0 - saturate((1.0 - float2(sun_cos, moon_angle)) / sky.effects.xz * 100.0);
    float2 scatter = influence * dimming * saturate(1.0 - noise);
    scatter *= scatter;
    scatter *= scatter;
    scatter *= float2(sky.effects.y, sky.effects.w * (sky.lunar_cycle.y * 0.5 + 0.5)) * sky.passes.xy;
    colour += sky.sun_colour.rgb * scatter.x + sky.moon_colour.rgb * scatter.y;

    // The stars, but not on the moon's disc nor behind clouds.
    float moon_disc = step(0.00054475, 1.0 - moon_angle);
    colour += saturate(stars * 2.0 - 0.1) * sky.zenith.w * moon_disc * (1.0 - dimming) * sky.passes.w;

    colour = lerp(colour, inputData.fog.rgb, inputData.fog.a);
    colour += dither * 0.0001;
    return float4(colour, saturate(inputData.world.w - (amount.x + amount.y)));
}

// ---------------------------------------------------------------------------------------------------------------------
// The moon and the sun: discs on the dome facing the camera, upright, each a fan of 88 triangles as the game's
// (a triangle fan), made here from the vertex's number.

static const uint DISC_SIDES = 88u;

// A corner of the disc's fan: its place across the disc, in the disc's radii.
float2 disc_corner(uint index)
{
    uint tri = index / 3u;
    uint corner = index % 3u;
    if (corner == 0u) {
        return (float2)0.0;
    }
    float angle = float(tri + corner - 1u) * 6.2831853 / float(DISC_SIDES);
    return float2(cos(angle), sin(angle));
}

// Where a corner of a disc of this radius at this place on the dome is: turned to face the camera, kept upright.
float3 disc_world(float3 place, float radius, float2 corner)
{
    float3 towards = normalize(sky.camera.xyz - place);
    float3 across = normalize(cross(float3(0.0, 0.0, 1.0), towards));
    float3 up = cross(towards, across);
    return place + across * corner.x * radius + up * corner.y * radius;
}

struct MoonVarying {
    float4 position : SV_Position;
    float2 uv : LOC0;
    // How much of the moon shows: not where the fog or the horizon hides it.
    float shown : LOC1;
};

MoonVarying vs_gta_moon(uint index : SV_VertexID)
{
    index += firstVertex;
    float2 corner = disc_corner(index);
    float3 world = disc_world(sky.moon_position.xyz, sky.sun_colour_hdr.w, corner);
    MoonVarying result = (MoonVarying)0;
    result.position = sky_clip(world);
    // The fan's coordinates (half its radius across the map), flipped as vs_moon flips them.
    float2 uv = corner * 0.5 + 0.5;
    result.uv = float2(uv.x, 1.0 - uv.y);
    float fogged = saturate(1.0 - gta_fog_no_haze(sky.fog, normalize(world - sky.camera.xyz) * DISC_FOG_DISTANCE).a);
    result.shown = fogged * saturate(saturate(dot(normalize(world), float3(0.0, 0.0, 1.0))) / 0.2);
    return result;
}

float4 fs_gta_moon(MoonVarying inputData) : SV_Target0
{
    float4 brightness = moon_map.Sample(sky_clamp, inputData.uv);
    // Lit as a sphere would be, by the lunar cycle's light.
    float2 across = (inputData.uv - 0.5) * 2.0;
    float3 normal = normalize(float3(across.x, sqrt(max(1.0 - dot(across, across), 0.0)), across.y));
    float light = max(0.0, dot(normal, normalize(sky.lunar_cycle.xyz)));
    float3 moon = brightness.rgb * sky.moon_colour.rgb * light * sky.zenith_transition.w;
    return float4(moon * brightness.a * inputData.shown, 1.0);
}

struct SunVarying {
    float4 position : SV_Position;
    float4 fog : LOC0;
};

SunVarying vs_gta_sun(uint index : SV_VertexID)
{
    index += firstVertex;
    float3 world = disc_world(sky.sun_position.xyz, sky.sun_colour.w, disc_corner(index));
    SunVarying result = (SunVarying)0;
    result.position = sky_clip(world);
    result.fog = gta_fog_no_haze(sky.fog, normalize(world - sky.camera.xyz) * DISC_FOG_DISTANCE);
    return result;
}

float4 fs_gta_sun(SunVarying inputData) : SV_Target0
{
    return float4(lerp(sky.sun_disc_colour_hdr.rgb, inputData.fog.rgb, inputData.fog.a), 1.0);
}

// Once the sun and moon are drawn: the sky covers the frame.
float4 vs_gta_sky_cover(uint index : SV_VertexID) : SV_Position
{
    index += firstVertex;
    float2 corner = float2(float((index << 1u) & 2u), float(index & 2u));
    return float4(corner * 2.0 - 1.0, 0.0, 1.0);
}

float4 fs_gta_sky_cover() : SV_Target0
{
    return float4(0.0, 0.0, 0.0, 1.0);
}
