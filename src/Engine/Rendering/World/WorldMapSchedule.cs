using System.Collections.Frozen;

namespace HikariHopper.Rendering.World;

/// <summary>When a game loads one of its maps by itself: at some hours, in some weathers, or both.</summary>
/// <param name="Hours">The hours it's there, a bit each from midnight (<see cref="WorldTimeFlags.AllHours"/> for any).</param>
/// <param name="Weathers">The weathers it's there in, by the hash of their name; null for any.</param>
internal sealed record WorldMapSchedule(uint Hours, IReadOnlyList<uint>? Weathers)
{
    /// <summary>Whether the map is there at <paramref name="hour"/> (0 through 23), in the weather of that hash.</summary>
    public bool OpenAt(int hour, uint weather) => WorldTimeFlags.ActiveAt(Hours, hour) && (Weathers is null || Weathers.Contains(weather));

    /// <summary>The maps that aren't there at that hour and in that weather.</summary>
    public static IReadOnlySet<uint> Closed(IReadOnlyDictionary<uint, WorldMapSchedule> schedules, int hour, uint weather) =>
        schedules.Where(map => !map.Value.OpenAt(hour, weather)).Select(map => map.Key).ToFrozenSet();
}
