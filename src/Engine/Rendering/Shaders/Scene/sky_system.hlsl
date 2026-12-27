// GTA V's sky, as its sky_system effect draws it (vs/ps_sky_normal_sun) from the constants the game derives from the
// timecycle (SkySystem.cs): the gradient from east to west and from the horizon to the zenith, then the sun's glow
// over it. The game works the gradient out per vertex of its sky dome; here it is per direction. Its fog, dither and
// exposure are left to whoever draws it, as are the clouds, stars, moon and the sun's disc, which are their own
// passes in the game.

struct SkySystem {
    // azimuthEastColor, with azimuthTransitionPosition in w.
    float4 azimuth_east;
    // azimuthWestColor, with hdrIntensity in w.
    float4 azimuth_west;
    // azimuthTransitionColor.
    float4 azimuth_transition;
    // zenithColor.
    float4 zenith;
    // zenithTransitionColor.
    float4 zenith_transition;
    // zenithConstants: the transition's height, its east and west blends, one less the zenith blend's start.
    float4 zenith_constants;
    // sunColorHdr.
    float4 sun_colour;
    // sunConstants: 2g, 1 + gÃ‚Â², the glow's scale, its intensity.
    float4 sun_constants;
    // Unit direction towards the sun.
    float4 towards_sun;
    // What the viewer puts below the horizon, where the game has its world: not part of the sky.
    float4 ground;
};

// The gradient: from east to west through the transition colour by the azimuth blend a (0 east,
// 1 west), and up towards the zenith by the height h above (or below) the horizon, a direction's |z|.
float3 sky_gradient(float3 east, float3 transition, float3 west, float position, float3 zenith, float3 zenith_transition, float4 zc, float a, float h)
{
    float3 azimuth = (float3)0;
    if (a < position) {
        azimuth = lerp(east, transition, a / position);
    } else {
        azimuth = lerp(transition, west, (a - position) / (1.0 - position));
    }
    float blend = lerp(zc.y, zc.z, a);
    float3 toward = azimuth + blend * (zenith_transition - azimuth);
    if (h < zc.x) {
        return azimuth + (h / zc.x) * blend * (zenith_transition - azimuth);
    }
    float up = saturate((h - zc.x) / (1.0 - zc.x));
    return lerp(toward, zenith, saturate(up / zc.w));
}

// The sky's radiance in a unit direction (Z up, +X east).
float3 sky_system(SkySystem sky, float3 d)
{
    float a = sqrt(max(0.5 - 0.5 * d.x, 0.0));
    float3 gradient = sky_gradient(sky.azimuth_east.rgb, sky.azimuth_transition.rgb, sky.azimuth_west.rgb, sky.azimuth_east.w,
        sky.zenith.rgb, sky.zenith_transition.rgb, sky.zenith_constants, a, abs(d.z)) * sky.azimuth_west.w;

    // The sun's glow: a Cornette-Shanks phase function, taken against the way away from the sun with g near -1.
    float4 sc = sky.sun_constants;
    float c = -dot(d, sky.towards_sun.xyz);
    float glow = sc.z * (1.0 + c * c) / pow(abs(sc.y - sc.x * c), 1.5);
    return saturate(1.0 - glow) * gradient + saturate(glow) * sky.sun_colour.rgb * sc.w;
}
