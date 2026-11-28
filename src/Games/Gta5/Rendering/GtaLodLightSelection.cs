using System.Numerics;
using HikariHopper.Rendering.World;

namespace HikariHopper.Rendering;

/// <summary>
/// The LOD lights GTA V lights its world with near the camera at night (its LOD-light renderer's visibility pass, as the
/// game does it each frame): cheap diffuse lights where the light of the high-detail model they stand in for isn't in the
/// scene, which Scene/light.wgsl's gta_lod_lights adds to what the game lights deferred, outside interiors.
/// </summary>
internal static class GtaLodLightSelection
{
    /// <summary>The most the game draws at once, and of each type.</summary>
    internal const int Capacity = 6144, PointCapacity = 512, SpotCapacity = 6144, CapsuleCapacity = 384;

    // The bits of a LOD light's time and state flags: corona-only, and its type.
    private const uint CoronaOnly = 1u << 25;

    /// <summary>
    /// How much of a light whose hours are <paramref name="timeFlags"/> is on at <paramref name="hours"/> (game time,
    /// minutes in the fraction), as the game ramps it: whole through its hours, coming on and going off over the last
    /// minute before the hour it changes at.
    /// </summary>
    public static float TimeFade(uint timeFlags, float hours)
    {
        float wrapped = (hours % 24 + 24) % 24;
        int hour = Math.Min((int)wrapped, 23), next = (hour + 1) % 24;
        float minute = (wrapped - hour) * 60;
        bool now = (timeFlags & 1u << hour) != 0, then = (timeFlags & 1u << next) != 0;
        float ramp = Math.Clamp(minute - 59, 0, 1);
        return now && then ? 1 : !now && then ? ramp : now ? 1 - ramp : 0;
    }

    /// <summary>
    /// The LOD lights for a camera at <paramref name="eye"/>, <paramref name="heightAboveGround"/> over the lowest ground
    /// near it, at <paramref name="hours"/>, into <paramref name="into"/> (cleared first), at most
    /// <see cref="Capacity"/>. Left out: by day (the game unloads its LOD-light maps from 07:00 to 19:00), the corona-only
    /// lights, those whose map isn't streamed in, past their category's reach (and the large ones nearer than the medium
    /// ones' corona range), off at the hour, and those whose map light is among <paramref name="sceneLights"/> (the game
    /// matches them by a hash of the light's entity; here by where it is, as the coronas do).
    /// </summary>
    public static void Select(List<LocalLight> into, GtaLodLights lodLights, GtaCoronaVisuals visuals, Vector3 eye, float hours,
        float heightAboveGround, IReadOnlyList<Vector3> sceneLights, float falloffMultiplier = 1, float mediumRangeMultiplier = 1)
    {
        into.Clear();
        int hour = Math.Clamp((int)((hours % 24 + 24) % 24), 0, 23);
        if (hour >= GtaCoronas.LodLightsOff && hour < GtaCoronas.LodLightsOn || lodLights.Count == 0)
            return;
        // Each category's reach: further the higher the camera; the medium ones by lodlight_range_mult too.
        float expansion = visuals.SphereExpansion(heightAboveGround);
        Vector3 reach = visuals.LodLightRange * expansion;
        reach.Y *= mediumRangeMultiplier;
        Vector3 fade = visuals.LodLightFade;
        var taken = GtaCoronas.SceneLightKeys(sceneLights);
        var streamed = new bool[lodLights.Maps.Count];
        for (int map = 0; map < streamed.Length; map++)
        {
            CommonFury.Numerics.Aabb3 box = lodLights.Maps[map];
            streamed[map] = !box.IsEmpty && Vector3.Clamp(eye, box.Minimum, box.Maximum) == eye;
        }
        var near = new List<GtaLodLights.Light>();
        lodLights.Near(eye, reach, near);
        int points = 0, spots = 0, capsules = 0;
        foreach (GtaLodLights.Light light in near)
        {
            if (into.Count >= Capacity)
                break;
            if ((light.TimeAndStateFlags & CoronaOnly) != 0 || light.Map >= 0 && light.Map < streamed.Length && !streamed[light.Map])
                continue;
            int category = light.Category;
            float distance = Vector3.Distance(light.Position, eye);
            float range = reach[category], band = MathF.Max(fade[category], 1e-3f);
            if (distance > range || category == 2 && distance < visuals.LodLightCoronaRange.Y)
                continue;
            // Faded out over the last of its reach; the large ones in too, from the medium ones' reach as it is.
            float distanceFade = 1 - MathF.Sqrt(Math.Clamp((distance - (range - band)) / band, 0, 1));
            if (category == 2)
            {
                float medium = visuals.LodLightRange.Y, mediumBand = MathF.Max(fade.Y, 1e-3f);
                float rise = Math.Clamp((distance - (medium - mediumBand)) / mediumBand, 0, 1);
                distanceFade *= rise * rise;
            }
            float intensity = (light.Rgbi >> 24) * (GtaCoronas.LodIntensityRange / 255f) * TimeFade(light.TimeAndStateFlags & 0xffffff, hours) * distanceFade;
            if (intensity <= 0 || light.Falloff <= 0 || GtaCoronas.IsSceneLight(taken, light.Position))
                continue;
            uint type = (light.TimeAndStateFlags >> 26) & 31;
            Vector3 colour = new((light.Rgbi >> 16) & 255, (light.Rgbi >> 8) & 255, light.Rgbi & 255);
            colour /= 255;
            Vector3 direction = light.Direction.LengthSquared() > 1e-12f ? Vector3.Normalize(light.Direction) : -Vector3.UnitZ;
            float radius = light.Falloff * falloffMultiplier, exponent = light.FalloffExponent > 0 ? light.FalloffExponent : 1e-6f;
            if (!float.IsFinite(radius) || radius <= 0)
                continue;
            switch (type)
            {
                case 1 when points < PointCapacity:
                    points++;
                    into.Add(new LocalLight(LocalLightType.Point, light.Position, colour, intensity, radius, falloffExponent: exponent));
                    break;
                case 2 when spots < SpotCapacity:
                {
                    spots++;
                    float outer = Math.Clamp(light.ConeOuterAngle * (GtaCoronas.LodConeRange / 255f), 1, 89);
                    float inner = Math.Clamp(light.ConeInnerAngle * (GtaCoronas.LodConeRange / 255f), 1, outer - 1);
                    into.Add(new LocalLight(LocalLightType.Spot, light.Position, colour, intensity, radius, direction,
                        MathF.Cos(inner * MathF.PI / 180), MathF.Cos(outer * MathF.PI / 180), exponent));
                    break;
                }
                case 4 when capsules < CapsuleCapacity:
                    capsules++;
                    into.Add(new LocalLight(LocalLightType.Capsule, light.Position, colour, intensity, radius, direction, falloffExponent: exponent,
                        extent: light.ConeOuterAngle * (140f / 255)));
                    break;
            }
        }
    }
}
