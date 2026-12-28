// Red Dead Redemption 2's aerial perspective over its world, as its sky system works it out (CS_ComputeAerialLookUp;
// checked against the game's compiled programs) and lays it over what's drawn (PS_ApplyAerialTransmittance):
//   - Over a 32 by 32 grid of the frame, each cell's ray marched out to the far clip in 32 slices, as far apart as each
//     other: at each, the view's transmittance, and the sun's and the moon's light through the air to it (the
//     transmittance table's) plus the light gathered there from every order of the scattering, by the air's Rayleigh
//     and aerosol densities, added up along the ray (trapezoids, as the game's). The game keeps the in-scattered light
//     apart, sun and moon, Rayleigh and Mie, its colours squeezed; here it's put together as the dome lights it, by the
//     phases for the cell's way and the sun's and moon's light, as the cell's way is the same at every slice.
//   - The height fog, as the game's local atmosphere fogs its world (CS_GatherMaterialVolume's global fog, lit by
//     CS_GatherScatteringVolume and added up by CS_AccumulateScatteringVolume): over a 64 by 36 grid of the frame, each
//     cell's ray in 64 slices out to the far clip, finer near the camera; at each, the fog's density, its timecycle
//     density times (1 - saturate((height - its height) / its falloff))^3, lighting it with the key light through
//     Henyey-Greenstein's phase by its anisotropy, less where the sun's shadow falls (the sunbeams between the shadows of
//     hills and trees), and the sky's ambient (its ambient cube's mean) by their tints, plus its fill ambient, or what
//     the ambient map has near the ground; less of all of it lower down, by the timecycle's fog shadow amount; each slice's light added as (S - S T) / density times the transmittance before it.
//     The shadow is the world's (Scene/light.hlsl's cascades), at each slice's middle.
//   - The fog past the far clip, as the game's far fog (CS_GatherFarDistance) marches it on where its volume ends: out
//     to the surface, or to the game's reach of 15 km (the sky's too), its transmittance taken to none once it's under
//     the game's cut-off of 0.05. The global fog's density depends on height alone and the light on it is the same
//     all the way (there's no shadow past the cascades), so it's added up in closed form rather than in steps.
//   - Over the frame: the colour times the transmittance from the camera, then the light scattered in on the way, from
//     the slices its distance falls at: the fog's in front of the air's, then the far fog's. The sky takes the fog
//     alone, as the game fogs it; what's drawn the air and the far haze too.
// In the game's own units, as its world and sky are drawn in. Put after Scene/scene.hlsl, Rdr2/atmosphere.hlsl and
// Rdr2/sky.hlsl; the fog's pass after Scene/light.hlsl too, its light group at group 2.

RWTexture3D<float4> aerial_transmittance_out : register(u0, space4);
RWTexture3D<float4> aerial_inscatter_out : register(u1, space4);
RWTexture3D<float4> fog_transmittance_out : register(u2, space4);
RWTexture3D<float4> fog_inscatter_out : register(u3, space4);

static const uint RDR2_AERIAL_SIZE = 32u;
static const uint3 RDR2_FOG_GRID = uint3(128u, 72u, 64u);
// The fog's slices: the distance at a fraction t of the way out is RDR2_FOG_NEAR ((1 + far / RDR2_FOG_NEAR)^t - 1).
static const float RDR2_FOG_NEAR = 8.0;
// The most a half float holds, which the light scattered in is kept to.
static const float RDR2_HALF_MAX = 65504.0;

float rdr2_fog_distance(float t, float far)
{
    return RDR2_FOG_NEAR * (pow(1.0 + far / RDR2_FOG_NEAR, t) - 1.0);
}

float rdr2_fog_fraction(float distance, float far)
{
    return log(1.0 + distance / RDR2_FOG_NEAR) / log(1.0 + far / RDR2_FOG_NEAR);
}

// The game's far fog's reach in metres and the transmittance it's taken as none below.
static const float RDR2_FOG_REACH = 15000.0;
static const float RDR2_FOG_CUTOFF = 0.05;

// The fog's density a metre at a height in the world.
float rdr2_fog_density(float height)
{
    float4 fog = dome.night.fog[0];
    float thinned = 1.0 - saturate((height - fog.y) * fog.z);
    return fog.x * thinned * thinned * thinned;
}

// (1 - saturate(u))^3 summed up to u: u below the fog's height, a quarter once it's thinned out.
float rdr2_fog_summed(float u)
{
    if (u <= 0.0) {
        return u;
    }
    float rest = 1.0 - min(u, 1.0);
    return 0.25 - rest * rest * rest * rest * 0.25;
}

// The fog's optical depth along a view from a height, between two distances along it.
float rdr2_fog_optical_depth(float height, float up, float near, float far)
{
    float4 fog = dome.night.fog[0];
    float rate = up * fog.z;
    if (abs(rate) < 1e-7) {
        return rdr2_fog_density(height + up * (near + far) * 0.5) * (far - near);
    }
    float start = (height + up * near - fog.y) * fog.z;
    float to = (height + up * far - fog.y) * fog.z;
    return fog.x * (rdr2_fog_summed(to) - rdr2_fog_summed(start)) / rate;
}

// How much of the sun reaches a place relative to the scene's origin, this far along the view: the world's shadow
// there, a single compare in the first cascade that reaches it; all of it outside them, or without shadows.
float rdr2_fog_sun_shadow(float3 place, float distance)
{
    if (light.shadow_parameters.w < 0.5) {
        return 1.0;
    }
    uint cascade = 3u;
    if (distance < light.shadow_splits.z) {
        cascade = 2u;
    }
    if (distance < light.shadow_splits.y) {
        cascade = 1u;
    }
    if (distance < light.shadow_splits.x) {
        cascade = 0u;
    }
    if (distance >= light.shadow_splits.w) {
        return 1.0;
    }
    float4 clip = mul(float4(place, 1.0), light.shadow[cascade]);
    float3 uvz = float3(clip.x * 0.5 + 0.5, 0.5 - clip.y * 0.5, clip.z);
    if (any(uvz.xy <= (float2)0.0) || any(uvz.xy >= (float2)1.0) || uvz.z >= 1.0 || uvz.z <= 0.0) {
        return 1.0;
    }
    return shadow_map.SampleCmpLevelZero(shadow_compare, float3(uvz.xy, int(cascade)), uvz.z);
}

// Henyey-Greenstein's phase, as the game's: (1 - g^2) / (1 + g^2 - 2 g cos)^1.5 over 4 pi.
float rdr2_fog_phase(float cosine, float g)
{
    return (1.0 - g * g) / pow(1.0 + g * g - 2.0 * g * cosine, 1.5) * RDR2_INVERSE_4PI;
}

// The ambient light on the fog at a place: near the ground and the camera, what the ambient map has arriving from all round, by
// how open the place is, so that what's covered stays clear of the sky's haze; from 5 m over the ground, over the next 20,
// the sky's own. Then how open it is, one by the sky's own.
float4 rdr2_fog_ambient(float3 place, float distance, float3 sky)
{
    if (!rdr2_ambient_mapped()) {
        return float4(sky, 1.0);
    }
    float over = 0.0;
    if (rdr2_volume_held(ambient_maps, place.xy)) {
        float ground = volume_base.SampleLevel(ambient_wrap, (place.xy - ambient_maps.world.xy) / RDR2_ATLAS_METRES, 0.0).r;
        over = saturate((place.z - ground - 5.0) * 0.05);
    }
    over = max(over, saturate((distance - 60.0) / 60.0));
    if (over >= 1.0) {
        return float4(sky, 1.0);
    }
    float3 round = ambient_near.SampleLevel(ambient_clamp, float3((place.xy - ambient_maps.near.xy) * ambient_maps.near.z, 0.0), 0.0).rgb
        * (0.886228 * ambient_maps.world.w * RDR2_AMBIENT_SCALE / 3.14159265);
    float open = rdr2_air_openness(place, dome.night.camera.xyz);
    return lerp(float4(round * dome.night.fog[2].rgb * open, open), float4(sky, 1.0), over);
}

[numthreads(8, 8, 1)]
void cs_rdr2_fog(uint3 id : SV_DispatchThreadID)
{
    if (id.x >= RDR2_FOG_GRID.x || id.y >= RDR2_FOG_GRID.y) {
        return;
    }
    Rdr2Night night = dome.night;
    float4 fog[4] = night.fog;
    float across = float(id.x) * 2.0 / float(RDR2_FOG_GRID.x - 1u) - 1.0;
    float down = 1.0 - float(id.y) * 2.0 / float(RDR2_FOG_GRID.y - 1u);
    float3 view = normalize(night.rays[0].xyz + night.rays[1].xyz * across + night.rays[2].xyz * down);
    float far = night.rays[0].w;
    // The key light (the sky's, as the world's lit by it) and the sky's ambient, its cube's mean.
    float3 toward = (night.key_light.w > 0.5 ? dome.atmosphere.sun.xyz : night.moon.xyz);
    float3 key = (sky_light.Load<float4>(8 * 16).rgb * rdr2_fog_phase(dot(view, toward), fog[0].w)
        + sky_light.Load<float4>(9 * 16).rgb) * fog[1].rgb;
    float3 ambient = (float3)0.0;
    for (int face = 1; face < 7; face++) {
        ambient += sky_light.Load<float4>(face * 16).rgb;
    }
    float3 ambient_lit = ambient / 6.0 * fog[2].rgb + fog[3].rgb;
    // Where the slices are relative to the scene's origin, for the sun's shadow.
    float3 eye = night.relative_camera.xyz;
    float along = dot(view, night.rays[0].xyz);
    float transmittance = 1.0;
    float3 inscattered = (float3)0.0;
    float behind = 0.0, opened = 0.0;
    for (uint slice = 0u; slice < RDR2_FOG_GRID.z; slice++) {
        float ahead = rdr2_fog_distance((float(slice) + 1.0) / float(RDR2_FOG_GRID.z), far);
        float middle = (behind + ahead) * 0.5;
        float density = rdr2_fog_density(night.camera.z + view.z * middle);
        float through = exp(-density * (ahead - behind));
        // Lit as at its near end, which is before any surface that's in it: past a wall there's the light behind it.
        float sunlit = rdr2_fog_sun_shadow(eye + view * behind, behind * along);
        float4 around = rdr2_fog_ambient(night.camera.xyz + view * behind, behind, ambient_lit);
        opened += around.a * (ahead - behind);
        float3 lit = key * sunlit + around.rgb;
        // The fog shades itself, the lower the more.
        float shade = 1.0 - sqrt(saturate(1.0 - (night.camera.z + view.z * middle - fog[3].w) * fog[2].w)) * fog[1].w;
        lit *= shade * shade;
        // (S - S T) / density, S the light scattered in a metre: density times what lights it.
        inscattered += lit * (1.0 - through) * transmittance;
        transmittance *= through;
        behind = ahead;
        uint3 cell = uint3(id.xy, slice);
        fog_transmittance_out[cell] = float4((float3)transmittance, 1.0);
        // Kept to half floats' range: towards the sun through thick fog it would pass it (and be infinite).
        // With it, how open the way there is, which the air on it's lit by: a room's isn't in the sun.
        fog_inscatter_out[cell] = float4(min(inscattered, (float3)RDR2_HALF_MAX), opened / ahead);
    }
}

// The densities (Rayleigh, aerosols) at a place above the planet's middle.
float2 rdr2_aerial_density(float3 place)
{
    float height = clamp(length(place + float3(0.0, 0.0, RDR2_GROUND)) - RDR2_GROUND, 0.0, RDR2_DEPTH);
    return exp(-height / dome.atmosphere.heights.yz);
}

// The extinction of optical depths (Rayleigh, aerosols): the Rayleigh scattering, the aerosols' over 0.9, the ozone.
float3 rdr2_aerial_extinction(float2 depth)
{
    Rdr2Atmosphere at = dome.atmosphere;
    return at.rayleigh_mie.xyz * depth.x + at.rayleigh_mie.w * 1.111111 * depth.y + at.ozone.xyz * depth.x;
}

// What a point lit by a light from a way sends on along the view, per unit of each density: the light's transmittance
// to it, and what's gathered there from every order (the Rayleigh's, then the Mie's from its alpha).
struct Rdr2AerialLight {
    float3 rayleigh;
    float3 mie;
};

Rdr2AerialLight rdr2_aerial_light(float3 place, float3 toward, float3 view)
{
    Rdr2Atmosphere at = dome.atmosphere;
    float3 outward = place + float3(0.0, 0.0, RDR2_GROUND);
    float distance = length(outward);
    float height = clamp(distance - RDR2_GROUND, 0.0, RDR2_DEPTH);
    float3 up = outward / distance;
    float mu_s = dot(toward, up);
    float3 transmittance = dome_transmittance.SampleLevel(dome_sampler, float2(rdr2_transmittance_u(mu_s), sqrt(height * at.heights.x / RDR2_DEPTH)), 0.0).rgb;
    float4 gathered = dome_gathered.SampleLevel(dome_sampler, float3(rdr2_transmittance_u(mu_s), sqrt(height / RDR2_DEPTH), dot(toward, view) * 0.5 + 0.5), 0.0);
    float factor = dome.orders.x;
    Rdr2AerialLight light = (Rdr2AerialLight)0;
    light.rayleigh = transmittance + gathered.rgb * factor;
    light.mie = transmittance + rdr2_mie(gathered) * factor;
    return light;
}

[numthreads(8, 8, 1)]
void cs_rdr2_aerial(uint3 id : SV_DispatchThreadID)
{
    if (id.x >= RDR2_AERIAL_SIZE || id.y >= RDR2_AERIAL_SIZE) {
        return;
    }
    Rdr2Night night = dome.night;
    Rdr2Atmosphere at = dome.atmosphere;
    float across = float(id.x) * 2.0 / float(RDR2_AERIAL_SIZE - 1u) - 1.0;
    float down = 1.0 - float(id.y) * 2.0 / float(RDR2_AERIAL_SIZE - 1u);
    float3 view = normalize(night.rays[0].xyz + night.rays[1].xyz * across + night.rays[2].xyz * down);
    float far = night.rays[0].w;
    float3 moon = night.moon.xyz;
    bool moon_drawn = night.flags.y > 0.5;
    // The camera above the game's ground, from the altitude bias.
    float3 start = float3(0.0, 0.0, night.camera.z - at.heights.w);
    float2 density = rdr2_aerial_density(start);
    float3 view_transmittance = (float3)1.0;
    Rdr2AerialLight sun_light = rdr2_aerial_light(start, at.sun.xyz, view);
    Rdr2AerialLight moon_light = rdr2_aerial_light(start, moon, view);
    float3 sun_rayleigh = density.x * sun_light.rayleigh;
    float3 sun_mie = density.y * sun_light.mie;
    float3 moon_rayleigh = density.x * moon_light.rayleigh;
    float3 moon_mie = density.y * moon_light.mie;
    float3 sums[4] = (float3[4])0;
    for (int i = 0; i < 4; i++) {
        sums[i] = (float3)0.0;
    }
    float2 depth = (float2)0.0;
    float3 previous = start;
    float2 phases = rdr2_phases(dot(view, at.sun.xyz));
    float2 moon_phases = rdr2_phases(dot(view, moon));
    for (uint slice = 0u; slice < RDR2_AERIAL_SIZE; slice++) {
        float3 place = start + view * ((float(slice) + 0.5) / float(RDR2_AERIAL_SIZE) * far);
        float step = length(place - previous);
        float2 here = rdr2_aerial_density(place);
        depth += (density + here) * 0.5 * step;
        view_transmittance = exp(-rdr2_aerial_extinction(depth));
        sun_light = rdr2_aerial_light(place, at.sun.xyz, view);
        moon_light = rdr2_aerial_light(place, moon, view);
        float3 next[4] = { here.x * view_transmittance * sun_light.rayleigh, here.y * view_transmittance * sun_light.mie,
            here.x * view_transmittance * moon_light.rayleigh, here.y * view_transmittance * moon_light.mie };
        sums[0] += (sun_rayleigh + next[0]) * 0.5 * step;
        sums[1] += (sun_mie + next[1]) * 0.5 * step;
        sums[2] += (moon_rayleigh + next[2]) * 0.5 * step;
        sums[3] += (moon_mie + next[3]) * 0.5 * step;
        sun_rayleigh = next[0];
        sun_mie = next[1];
        moon_rayleigh = next[2];
        moon_mie = next[3];
        density = here;
        previous = place;
        // The light scattered in, over 4 pi, lit as the dome lights it.
        float3 inscattered = at.rayleigh_mie.xyz * sums[0] * RDR2_INVERSE_4PI * at.sun_sky.rgb * phases.x
            + at.rayleigh_mie.w * sums[1] * RDR2_INVERSE_4PI * at.sun_sun.rgb * phases.y;
        if (moon_drawn) {
            inscattered += at.rayleigh_mie.xyz * sums[2] * RDR2_INVERSE_4PI * night.moon_sky.rgb * moon_phases.x
                + at.rayleigh_mie.w * sums[3] * RDR2_INVERSE_4PI * night.moon_sun.rgb * moon_phases.y;
        }
        uint3 cell = uint3(id.xy, slice);
        aerial_transmittance_out[cell] = float4(view_transmittance, 1.0);
        aerial_inscatter_out[cell] = float4(inscattered, 1.0);
    }
}

Texture2D<float> aerial_depth : register(t10, space2);
Texture3D<float4> aerial_transmittance : register(t11, space2);
Texture3D<float4> aerial_inscatter : register(t12, space2);
Texture3D<float4> fog_transmittance : register(t13, space2);
Texture3D<float4> fog_inscatter : register(t14, space2);

struct Rdr2AerialVarying {
    float4 position : SV_Position;
    float2 ndc : LOC0;
};

Rdr2AerialVarying vs_rdr2_aerial(uint index : SV_VertexID)
{
    index += firstVertex;
    float2 corners[3] = { float2(-1.0, -1.0), float2(3.0, -1.0), float2(-1.0, 3.0) };
    Rdr2AerialVarying result = (Rdr2AerialVarying)0;
    result.position = float4(corners[index], 0.0, 1.0);
    result.ndc = corners[index];
    return result;
}

// Where in the aerial perspective a pixel's surface falls: its cell's coordinates and the slice of its distance over
// the far clip (the last for the sky). And in the fog's grid, and the fog past it.
struct Rdr2AerialCell {
    float3 aerial;
    // How much of the first slice's air a nearer surface has: it holds what's in front of its middle, 156 m off.
    float near;
    float3 fog;
    float drawn;
    // How much of the far haze there is, and the light it takes in.
    float haze;
    float3 haze_light;
    // The fog past the far clip: its transmittance and the light it scatters in.
    float far_transmittance;
    float3 far_inscatter;
};

Rdr2AerialCell rdr2_aerial_cells(Rdr2AerialVarying input)
{
    Rdr2Night night = dome.night;
    float depth = aerial_depth.Load(int3((int2)input.position.xy, 0));
    float along = night.rays[2].w / max(depth, 1e-12);
    float3 ray = night.rays[0].xyz + night.rays[1].xyz * input.ndc.x + night.rays[2].xyz * input.ndc.y;
    float distance = along * length(ray);
    float far = night.rays[0].w;
    Rdr2AerialCell cell = (Rdr2AerialCell)0;
    float size = float(RDR2_AERIAL_SIZE);
    cell.aerial = float3((float2(input.ndc.x * 0.5 + 0.5, 0.5 - input.ndc.y * 0.5) * (size - 1.0) + 0.5) / size, saturate(distance / far));
    cell.near = saturate(distance / far * size * 2.0);
    float2 grid = (float2)RDR2_FOG_GRID.xy;
    // Each slice holds what's in front of its far end.
    float slices = float(RDR2_FOG_GRID.z);
    float slice = (saturate(rdr2_fog_fraction(distance, far)) * slices - 0.5) / slices;
    cell.fog = float3((float2(input.ndc.x * 0.5 + 0.5, 0.5 - input.ndc.y * 0.5) * (grid - 1.0) + 0.5) / grid, slice);
    cell.drawn = (depth <= 0.0 ? 0.0 : 1.0);
    // The far haze, as the game lays it: 1 - (1 - saturate((distance - its start) / its reach))^its power, taking in
    // the sky's ambient (its cube's mean) and the fog's fill by its amount.
    float4 haze = night.far_haze;
    cell.haze = 1.0 - pow(max(1.0 - saturate(max(distance - haze.x, 0.0) * haze.y), 1e-6), haze.z);
    float3 ambient = (float3)0.0;
    for (int face = 1; face < 7; face++) {
        ambient += sky_light.Load<float4>(face * 16).rgb;
    }
    cell.haze_light = (ambient / 6.0 + night.fog[3].rgb / 3.14159265) * haze.w;
    // The fog past the far clip, out to the surface or the game's reach, lit as the slices are past the cascades.
    float3 view = normalize(ray);
    float end = max((depth <= 0.0 ? RDR2_FOG_REACH : min(distance, RDR2_FOG_REACH)), far);
    float through = exp(-rdr2_fog_optical_depth(night.camera.z, view.z, far, end));
    cell.far_transmittance = saturate((through - RDR2_FOG_CUTOFF) / (1.0 - RDR2_FOG_CUTOFF));
    float3 toward = (night.key_light.w > 0.5 ? dome.atmosphere.sun.xyz : night.moon.xyz);
    float3 key = (sky_light.Load<float4>(8 * 16).rgb * rdr2_fog_phase(dot(view, toward), night.fog[0].w)
        + sky_light.Load<float4>(9 * 16).rgb) * night.fog[1].rgb;
    cell.far_inscatter = (key + ambient / 6.0 * night.fog[2].rgb + night.fog[3].rgb) * (1.0 - through);
    return cell;
}

// The colour behind times the transmittance from the camera, through the fog and the air, and less the far haze.
float4 fs_rdr2_aerial_transmittance(Rdr2AerialVarying input) : SV_Target0
{
    Rdr2AerialCell cell = rdr2_aerial_cells(input);
    float3 air = lerp((float3)1.0, aerial_transmittance.SampleLevel(dome_sampler, cell.aerial, 0.0).rgb, cell.near);
    float3 fog = fog_transmittance.SampleLevel(dome_sampler, cell.fog, 0.0).rgb;
    return float4(fog * cell.far_transmittance * lerp((float3)1.0, air * (1.0 - cell.haze), cell.drawn), 1.0);
}

// Then the light scattered in on the way: the fog's, and the air's through it; the far fog's through both (the fog's
// alone for the sky); and the far haze's light through the air.
float4 fs_rdr2_aerial_inscatter(Rdr2AerialVarying input) : SV_Target0
{
    Rdr2AerialCell cell = rdr2_aerial_cells(input);
    float3 air = aerial_inscatter.SampleLevel(dome_sampler, cell.aerial, 0.0).rgb * cell.near;
    float4 fog = fog_inscatter.SampleLevel(dome_sampler, cell.fog, 0.0);
    air *= fog.a;
    float3 through = fog_transmittance.SampleLevel(dome_sampler, cell.fog, 0.0).rgb;
    float3 clear = lerp((float3)1.0, aerial_transmittance.SampleLevel(dome_sampler, cell.aerial, 0.0).rgb, cell.near);
    float3 far = cell.far_inscatter * through * lerp((float3)1.0, clear, cell.drawn);
    return float4(min(fog.rgb + far + (air * through + cell.haze_light * cell.haze * clear) * cell.drawn, (float3)RDR2_HALF_MAX), 1.0);
}
