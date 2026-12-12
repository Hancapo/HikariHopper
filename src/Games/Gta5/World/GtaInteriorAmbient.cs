using System.Numerics;
using HikariHopper.Games.Gta5.Files;
using HikariHopper.Rendering.World;

namespace HikariHopper.Games.Gta5.World;

/// <summary>
/// An interior room's ambient (InteriorAmbient) from GTA V's timecycle: the room's timecycle modifiers set it, its
/// secondary one over its primary, over the weather's own interior values.
/// </summary>
internal static class GtaInteriorAmbient
{
    /// <summary>The ambient of a room with these modifiers (by name hash; 0 for none), from the game's timecycle.</summary>
    public static InteriorAmbient For(uint primary, uint secondary, GameTimecycle timecycle)
    {
        float Get(string name)
        {
            if (secondary != 0 && timecycle.Modifiers.TryGetValue(secondary, out var second) && second.TryGetValue(name, out float value))
                return value;
            if (primary != 0 && timecycle.Modifiers.TryGetValue(primary, out var first) && first.TryGetValue(name, out value))
                return value;
            // The weather's interior values are the same at every hour.
            return timecycle.Weather.TryGetValue(name, out float[]? keyframes) && keyframes.Length > 0 ? keyframes[0] : 0;
        }
        Vector3 Colour(string name) => new(Get(name + "_col_r"), Get(name + "_col_g"), Get(name + "_col_b"));
        float multiplier = Get("artificial_int_ambient_multiplier");
        return new InteriorAmbient(Colour("light_artificial_int_down") * Get("light_artificial_int_down_intensity") * multiplier,
            Colour("light_artificial_int_up") * Get("light_artificial_int_up_intensity") * multiplier, Get("natural_ambient_multiplier"));
    }
}
