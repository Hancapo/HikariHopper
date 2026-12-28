// Red Dead Redemption 2's sky behind its world, as its sky_dome effect draws it (vs/ps_sky_normal_moon_stars, then
// ps_sun_scattering and ps_moon; checked against the game's compiled programs), from the tables Rdr2/sky_tables.hlsl
// builds, on the game's dome (a unit sphere, drawn round the camera at the dome's radius):
//   - The sun's scattering by the cosine to it, between its 8 slices along a cubic B-spline over four of them; the
//     Rayleigh part lit by the sun's intensity times the sky colour, 3/4 (1 + nu^2) its phase; the Mie part, its colour
//     from the Mie alpha by the Rayleigh's, lit by the sun's intensity times the sun colour, Cornette-Shanks its phase
//     times the Mie intensity. Where the moon's drawn, its own the same way, between two slices, lit by its intensity.
//     Together clamped to the sun's and the moon's intensities.
//   - The stars, where they're drawn: turned as the sky turns, the galaxy's band (the stars texture's red, round the
//     sky by its bearing), the dense stars in it (its alpha, on a cube's faces, fading towards the galaxy's poles,
//     twinkling) and the sparse stars everywhere (its green, blinking); faded in above the horizon, through the air
//     along the view, and hidden behind the moon.
//   - The air glow over the dome's coordinates, and the sky's base colour.
//   - The sun's disc, where it's drawn: the transmittance along the view, curved towards the horizon (raised to
//     1 + (1 - mu)^power (multiplier - 1)), lit by the sun's intensity times the sun colour times the disc's multiplier,
//     its limb darkened, at most 50000, added to the dome.
//   - The moon's disc, where it's drawn: its texture on a sphere lit from its phase's way, times its colour and
//     intensity and the same curved transmittance, added to the dome. The viewer's moon is full, as its GTA V sky's
//     is: lit from the camera.
// The game works the scattering out at the dome's vertices and draws the discs as quads; here, each at its pixels, in
// the game's own units, as its world is lit and exposed in them.
// And the sky's light on the world, each frame (cs_rdr2_sky_light): the key light's (the sun's or the moon's
// intensity through the air from the camera, by the timecycle's light_dir tint and multiplier), the sky's ambient cube and
// the light of the sky round the key light, which is taken to come from its way too, as the game's CS_AmbientCubeIBR builds
// them from 64 ways over the upper half of the sky; the cube's ground face is the light a mid-grey ground under it sends
// back up.
// Put after Scene/scene.hlsl and Rdr2/atmosphere.hlsl.

struct Rdr2Night {
    // Whether the sun, the moon and the stars are drawn; the dome's radius in metres.
    float4 flags;
    // The unit way towards the moon, then the tangent of its disc's radius.
    float4 moon;
    // The moon's intensity times the sky colour (what its Rayleigh scattering is lit by), then the cosine of its
    // disc's radius.
    float4 moon_sky;
    // The moon's intensity times its scattering colour (what its Mie scattering is lit by).
    float4 moon_sun;
    // The moon disc's colour times its intensity.
    float4 moon_disc;
    // The stars' layers: the galaxy's (its colour by its intensity, then how it fades towards its poles), the dense
    // stars' (the same), and the sparse stars' (then how they fade towards the poles).
    float4 stars_cloud;
    float4 stars_dense;
    float4 stars_sparse;
    // The dense and the sparse stars' tiling, the twinkling's time, the noise's tiling.
    float4 stars_tiling;
    // One over the heights the stars fade in over and stop twinkling over, then the sparse stars' blink gain and bias.
    float4 stars_fade;
    // How the stars are turned: a way's row times each.
    float4 stars_rotation[3];
    // The air glow's colour by its intensity, then the sky's base colour by its intensity.
    float4 air_glow;
    float4 sky_base;
    // The camera, in the world; then how much the glow right at the key light counts in the light round it, as one of the
    // ways that's from.
    float4 camera;
    // The timecycle's tint of the key light (light_dir_col), then whether the sun is the key light (else the moon).
    float4 key_light;
    // The camera's rays: its forward way, with how far the aerial perspective reaches; its right and up ways at the
    // frame's edge, the latter with the near plane.
    float4 rays[3];
    // The height fog (the local atmosphere's): its density a metre, the height it's thickest below and one over the
    // height it thins out over, its anisotropy; the tint of the key light through it, with how much it shades
    // itself; the tint of the sky's ambient through it, with one over how far up it does; and its fill ambient, with the
    // height it does from.
    float4 fog[4];
    // The camera relative to the scene's origin, where the world's shadow is cast from.
    float4 relative_camera;
    // The far haze: where it starts, one over how far it builds up, its power, how much of the sky's ambient it takes
    // in (over the isotropic phase's divisor).
    float4 far_haze;
    // The way the world's lit from, no lower than the game holds it; the key light's multiplier (light_dir_mult) by its fade.
    float4 key_way;
    // The key light's intensity out of the air; how strongly the sky round it lights the world from its way, and the fog;
    // the cosine of half the cone round it that light's from.
    float4 key_power;
    // How much of the colour the air gives the key light is taken, and of how it dims it: on the world, then in the fog and
    // the clouds.
    float4 key_air;
};

struct Rdr2Dome {
    Rdr2Atmosphere atmosphere;
    float4 orders;
    Rdr2Night night;
};

ConstantBuffer<Rdr2Dome> dome : register(b0, space2);
static const SamplerState dome_sampler = samplers[samplerIndices1[1]];
Texture2D<float4> dome_transmittance : register(t2, space2);
Texture3D<float4> dome_scattering : register(t3, space2);
static const SamplerState dome_wrap = samplers[samplerIndices1[4]];
Texture2D<float4> dome_stars : register(t5, space2);
Texture2D<float4> dome_air_glow : register(t6, space2);
Texture2D<float4> dome_moon : register(t7, space2);
// The light gathered at a point from every order of the scattering, by the multiple scattering's intensity (the game's
// summed gathered light), as the tables' gathered light is laid out.
Texture3D<float4> dome_gathered : register(t9, space2);

struct Rdr2SkyVarying {
    float4 position : SV_Position;
    // The dome's vertex, from its centre at the camera.
    float3 place : LOC0;
    // The air glow's coordinates: the dome's, twice.
    float2 glow : LOC1;
    // The way to the vertex as the stars are turned, then how much they twinkle there.
    float4 stars : LOC2;
};

Rdr2SkyVarying vs_rdr2_sky(float3 place : LOC0, float2 uv : LOC1)
{
    Rdr2Night night = dome.night;
    float radius = night.flags.w;
    float3 world = scene.eye.xyz + place * radius;
    Rdr2SkyVarying result = (Rdr2SkyVarying)0;
    result.position = mul(float4(world - scene.origin.xyz, 1.0), scene.view_projection);
    // Reversed Z: at the far plane, behind everything the world draws over it.
    result.position.z = 0.0;
    result.place = place;
    result.glow = uv * 2.0;
    float3 way = normalize(place);
    float3 turned = way.x * night.stars_rotation[0].xyz + way.y * night.stars_rotation[1].xyz + way.z * night.stars_rotation[2].xyz;
    // A phase from the vertex's coordinates, the twinkle less towards the top of the sky.
    float phase = sin(frac(sin(dot(uv, float2(12.9898, 78.233002))) * 43758.546875) * 3.141593 + night.stars_tiling.z);
    float high = 1.0 - saturate(world.z * night.stars_fade.y);
    result.stars = float4(turned, high * high * (abs(phase) - 1.0) + 1.0);
    return result;
}

// The sun's scattering towards a view from a height, as vs_sky_normal_none reads it: the Rayleigh part in colour, the
// Mie in alpha.
float4 rdr2_scattering(float3 view, float height)
{
    float up = rdr2_view_u(view.z, height);
    float deep = sqrt(height / RDR2_DEPTH);
    float sun_u = rdr2_sun_u(dome.atmosphere.sun.z);
    float to_sun = dot(view, dome.atmosphere.sun.xyz) * 0.5 + 0.5;
    float slice = floor(to_sun * 7.0);
    float t = to_sun * 7.0 - slice;
    float s = 1.0 - t;
    // The cubic B-spline's weights over the slices before, at, after and two after, as the game normalises them.
    float4 weights = float4(s * s * s, 3.0 * t * t * t - 6.0 * t * t + 4.0, 3.0 * s * s * s - 6.0 * s * s + 4.0, t * t * t) / 6.0;
    weights /= weights.x + weights.y + weights.z + weights.w;
    float4 slices = clamp(float4(slice - 1.0, slice, slice + 1.0, slice + 2.0), (float4)0.0, (float4)7.0);
    float4 sum = (float4)0.0;
    for (int i = 0; i < 4; i++) {
        sum += weights[i] * dome_scattering.SampleLevel(dome_sampler, float3((sun_u + slices[i]) * 0.125, up, deep), 0.0);
    }
    return sum;
}

// The moon's, as vs_sky_normal_moon reads it: between the two slices either side.
float4 rdr2_moon_scattering(float3 view, float height, float3 moon)
{
    float up = rdr2_view_u(view.z, height);
    float deep = sqrt(height / RDR2_DEPTH);
    float moon_u = rdr2_sun_u(moon.z);
    float to_moon = dot(view, moon) * 0.5 + 0.5;
    float slice = floor(to_moon * 7.0);
    float4 a = dome_scattering.SampleLevel(dome_sampler, float3((moon_u + slice) * 0.125, up, deep), 0.0);
    float4 b = dome_scattering.SampleLevel(dome_sampler, float3((moon_u + slice + 1.0) * 0.125, up, deep), 0.0);
    return lerp(a, b, to_moon * 7.0 - slice);
}

// The Mie scattering's colour from its alpha, by the Rayleigh's.
float3 rdr2_mie(float4 scattered)
{
    float4 rayleigh = dome.atmosphere.rayleigh_mie;
    return scattered.w * scattered.rgb / max(scattered.r, 0.0001) * (rayleigh.x / rayleigh.xyz);
}

// Rayleigh's phase and the Mie's (Cornette-Shanks, by the Mie intensity) at a cosine.
float2 rdr2_phases(float nu)
{
    float4 phase = dome.atmosphere.phase;
    return float2(0.75 * (1.0 + nu * nu), phase.x * (1.0 + nu * nu) / pow(phase.y * nu + phase.z, 1.5) * phase.w);
}

// What the air lets through of the key light, over pi, with so much of its colour and of its dimming taken.
float3 rdr2_key_air(float3 transmittance, float2 taken)
{
    float3 air = transmittance / 3.14159265;
    float strength = length(air);
    return lerp(1.0, strength, taken.y) * lerp((float3)1.0, air / max(strength, 0.0001), taken.x);
}

// The stars along a turned way, as ps_sky_normal_stars draws them, before they're faded and hidden.
float3 rdr2_stars(float3 turned, float twinkle)
{
    Rdr2Night night = dome.night;
    float3 d = normalize(turned);
    // The galaxy's band, round the sky by its bearing (twice) and up it by its height.
    float bearing = atan2(d.x, d.y);
    float galaxy = dome_stars.SampleLevel(dome_wrap, float2(bearing * 0.318310 + 0.5, d.z * 0.5 + 0.5), 0.0).r;
    // The stars on a cube's faces, its major axis's.
    float3 size = abs(d);
    float3 face = (float3)0;
    if (size.z >= size.x && size.z >= size.y) {
        face = float3(2.0 * d.z, (d.z < 0.0 ? -d.x : d.x), -d.y);
    } else if (size.y >= size.x) {
        face = float3(2.0 * d.y, d.x, (d.y < 0.0 ? -d.z : d.z));
    } else {
        face = float3(2.0 * d.x, (d.x < 0.0 ? d.z : -d.z), -d.y);
    }
    float2 uv = face.yz / abs(face.x) + 0.5;
    float sparse_sample = dome_stars.Sample(dome_wrap, uv * night.stars_tiling.y).g;
    float dense_sample = dome_stars.Sample(dome_wrap, uv * night.stars_tiling.x).a;
    float polar = 1.0 - abs(d.z);
    float blink = saturate(night.stars_fade.z * (2.0 * twinkle - 1.0) + night.stars_fade.w);
    float band = galaxy * saturate(polar * night.stars_cloud.w);
    float sparse = sparse_sample * sparse_sample * (1.0 + sqrt(abs(d.z)) * (night.stars_sparse.w - 1.0)) * blink;
    float dense = dense_sample * dense_sample * saturate(polar * night.stars_dense.w) * twinkle * band;
    return dense * night.stars_dense.rgb + sparse * night.stars_sparse.rgb + band * band * band * night.stars_cloud.rgb;
}

// The transmittance along a view from a height, as the dome and the discs read it.
float3 rdr2_view_transmittance(float3 view, float height)
{
    return dome_transmittance.SampleLevel(dome_sampler, float2(rdr2_transmittance_u(view.z), sqrt(min(height, RDR2_DEPTH) * dome.atmosphere.heights.x / RDR2_DEPTH)), 0.0).rgb;
}

// That transmittance curved towards the horizon, as the discs are dimmed by it.
float3 rdr2_curved(float3 transmittance, float3 view)
{
    float4 disc = dome.atmosphere.disc;
    return pow(transmittance, (float3)(1.0 + pow(1.0 - saturate(view.z), disc.y) * (disc.x - 1.0)));
}

// The sky's radiance along a view, without the stars and discs: the sun's and the moon's scattering, clamped, then the
// air glow (its mean, its smallest mip) and the base colour.
float3 rdr2_sky_radiance(float3 view, float height)
{
    Rdr2Night night = dome.night;
    Rdr2Atmosphere at = dome.atmosphere;
    float4 scattered = rdr2_scattering(view, height);
    float2 phases = rdr2_phases(dot(view, at.sun.xyz));
    float3 colour = scattered.rgb * at.sun_sky.rgb * phases.x + rdr2_mie(scattered) * at.sun_sun.rgb * phases.y;
    if (night.flags.y > 0.5) {
        float4 lit = rdr2_moon_scattering(view, height, night.moon.xyz);
        float2 moon_phases = rdr2_phases(dot(view, night.moon.xyz));
        colour += lit.rgb * night.moon_sky.rgb * moon_phases.x + rdr2_mie(lit) * night.moon_sun.rgb * moon_phases.y;
    }
    colour = clamp(colour, (float3)0.0, (float3)at.sun_sky.w);
    float levels = float(mipCount(dome_air_glow) - 1u);
    return colour + night.air_glow.rgb * dome_air_glow.SampleLevel(dome_wrap, (float2)0.5, levels).r + night.sky_base.rgb;
}

float4 fs_rdr2_sky(Rdr2SkyVarying input) : SV_Target0
{
    Rdr2Night night = dome.night;
    Rdr2Atmosphere at = dome.atmosphere;
    float3 view = normalize(input.place);
    // The camera's height over the game's ground for the sky: from the altitude bias, either way.
    float height = abs(at.heights.w - scene.eye.z);
    float4 scattered = rdr2_scattering(view, height);
    float nu = dot(view, at.sun.xyz);
    float2 phases = rdr2_phases(nu);
    float3 colour = scattered.rgb * at.sun_sky.rgb * phases.x + rdr2_mie(scattered) * at.sun_sun.rgb * phases.y;
    float3 moon = night.moon.xyz;
    float to_moon = dot(view, moon);
    bool moon_drawn = night.flags.y > 0.5;
    if (moon_drawn) {
        float4 lit = rdr2_moon_scattering(view, height, moon);
        float2 moon_phases = rdr2_phases(to_moon);
        colour += lit.rgb * night.moon_sky.rgb * moon_phases.x + rdr2_mie(lit) * night.moon_sun.rgb * moon_phases.y;
    }
    colour = clamp(colour, (float3)0.0, (float3)at.sun_sky.w);
    float3 transmittance = rdr2_view_transmittance(view, height);

    if (night.flags.z > 0.5) {
        float above = saturate(input.place.z * night.flags.w * night.stars_fade.x);
        bool hidden = moon_drawn && to_moon > night.moon_sky.w;
        colour += (hidden ? (float3)0.0 : rdr2_stars(input.stars.xyz, input.stars.w) * above * above * transmittance);
    }
    colour += night.air_glow.rgb * dome_air_glow.Sample(dome_wrap, input.glow).r + night.sky_base.rgb;

    // The sun's disc, where the view is within its radius.
    if (night.flags.x > 0.5 && nu > 0.0) {
        float across = sqrt(max(1.0 - nu * nu, 0.0)) / nu / at.sun.w;
        if (across < 1.0) {
            float limb = saturate(1.0 - at.disc.z * (1.0 - sqrt(1.0 - across * across)));
            colour += min(rdr2_curved(transmittance, view) * limb * at.sun_sun.rgb * at.sun_sun.w, (float3)50000.0);
        }
    }
    // The moon's, a sphere facing the camera lit from it (full): where the view meets the plane across it, by its radius.
    float3 toward = -moon;
    float3 right = normalize(float3(-toward.y, toward.x, 0.0) + float3(1e-6, 0.0, 0.0));
    float3 up = cross(toward, right);
    float3 plane = (view / max(to_moon, 1e-4) - moon) / night.moon.w;
    float a = dot(plane, right);
    float b = dot(plane, up);
    float4 texel = dome_moon.Sample(dome_wrap, float2(a * 0.5 + 0.5, 0.5 - b * 0.5));
    if (moon_drawn && to_moon > 0.0) {
        float r2 = a * a + b * b;
        if (r2 < 1.0) {
            float3 normal = a * right + b * up + sqrt(1.0 - r2) * toward;
            float lit = max(dot(normal, toward), 0.0);
            colour += texel.rgb * night.moon_disc.rgb * lit * texel.a * rdr2_curved(transmittance, view);
        }
    }
    return float4(colour * at.disc.w, 1.0);
}

// What the world is lit with: the key light, with one in w; the ambient cube's faces (+x, -x, +z, +y, -y, -z), each the
// irradiance over pi on what faces it; and the light of the sky round the key light, with the key light's multiplier in w.
// Then what the fog and the clouds are lit with, before their own tint: the key light, and the light round it.
RWByteAddressBuffer sky_light : register(u8, space2);

// Each way's share of the faces it's towards.
groupshared float3 faces[64][6];
// Its light where it's round the key light, and one.
groupshared float4 around[64];

// Which of the ways count in that light, a bit each, and which it's divided among: the game adds up a few of them, most
// high in the sky, over a few more.
static const uint2 RDR2_ROUND_WAYS = uint2(0x00010117u, 0x00000001u);
static const uint2 RDR2_ROUND_SHARES = uint2(0x0003033Fu, 0x00000003u);

float rdr2_way_counts(uint2 ways, uint index)
{
    return float((ways[index >> 5] >> (index & 31u)) & 1u);
}

// Van der Corput's radical inverse in base two, as the game turns its sample's index round the sky.
float rdr2_radical_inverse(uint index)
{
    return float(reversebits(index)) * 2.3283064e-10;
}

[numthreads(64, 1, 1)]
void cs_rdr2_sky_light(uint index : SV_GroupIndex)
{
    Rdr2Night night = dome.night;
    Rdr2Atmosphere at = dome.atmosphere;
    float height = abs(at.heights.w - night.camera.z);
    // A way over the upper half of the sky: evenly up from the horizon, round by the radical inverse.
    float up = 1.0 - (float(index) + 0.5) / 64.0;
    float across = sqrt(1.0 - up * up);
    float bearing = rdr2_radical_inverse(index) * 6.2831853;
    float3 way = float3(across * cos(bearing), across * sin(bearing), up);
    float3 radiance = rdr2_sky_radiance(way, height);
    float3 weights = way * way * 0.046875;
    float3 share[6] = (float3[6])0;
    for (int face = 0; face < 6; face++) {
        share[face] = (float3)0.0;
    }
    share[(way.x <= 0.0 ? 1 : 0)] += weights.x * radiance;
    share[(way.y <= 0.0 ? 4 : 3)] += weights.y * radiance;
    share[2] += weights.z * radiance;
    faces[index] = share;
    float3 toward = (night.key_light.w > 0.5 ? at.sun.xyz : night.moon.xyz);
    around[index] = (dot(way, toward) > night.key_power.w
        ? float4(radiance * rdr2_way_counts(RDR2_ROUND_WAYS, index), rdr2_way_counts(RDR2_ROUND_SHARES, index)) : (float4)0.0);
    GroupMemoryBarrierWithGroupSync();
    if (index != 0u) {
        return;
    }
    float3 cube[6] = (float3[6])0;
    for (int face = 0; face < 6; face++) {
        cube[face] = (float3)0.0;
    }
    float4 glow = (float4)0.0;
    for (int i = 0; i < 64; i++) {
        for (int face = 0; face < 6; face++) {
            cube[face] += faces[i][face];
        }
        glow += around[i];
    }
    float centre = night.camera.w;
    if (centre > 0.0) {
        glow += float4(rdr2_sky_radiance(float3(toward.xy, abs(toward.z)), height), 1.0) * centre;
    }
    glow.rgb /= max(glow.w, 1.0);
    // The key light through the air from the camera, over pi; on the world by the timecycle's tint and twice its
    // multiplier, as the game has it, and through the fog by the sky's own colour of it.
    bool sun = night.key_light.w > 0.5;
    float power = night.key_way.w;
    bool drawn = (sun ? night.flags.x : night.flags.y) > 0.5;
    float3 air = rdr2_view_transmittance(toward, height);
    float3 through = (drawn ? rdr2_key_air(air, night.key_air.xy) : (float3)0.0);
    float3 through_fog = (drawn ? rdr2_key_air(air, night.key_air.zw) : (float3)0.0);
    float3 illuminance = night.key_power.x * through * night.key_light.rgb * (power * power);
    float3 round_it = glow.rgb * (night.key_power.y * power);
    // The ground under it, a mid-grey: what it sends back up from the key light and the sky.
    float3 ground = 0.25 * ((illuminance + round_it) * night.key_way.z / 3.14159265 + cube[2]);
    sky_light.Store<float4>(0 * 16, float4(illuminance, 1.0));
    for (int face = 0; face < 5; face++) {
        sky_light.Store<float4>((face + 1) * 16, float4(cube[face], 0.0));
    }
    sky_light.Store<float4>(6 * 16, float4(ground, 0.0));
    sky_light.Store<float4>(7 * 16, float4(round_it, power));
    sky_light.Store<float4>(8 * 16, float4((sun ? at.sun_sun.rgb : night.moon_sun.rgb) * through_fog, 0.0));
    sky_light.Store<float4>(9 * 16, float4(glow.rgb * night.key_power.z, 0.0));
}
