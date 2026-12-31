namespace HikariHopper.Rendering;

/// <summary>
/// A weather's own timecycle, which a view takes by its place (<see cref="TimecyclePlace.Weather"/>) in the stead of
/// the one every view is lit with: its first region and its second, each field at the keyframes.
/// </summary>
internal sealed class TimecycleWeather
{
    public TimecycleWeather(IReadOnlyDictionary<string, float[]> weather, IReadOnlyDictionary<string, float[]>? region = null) =>
        (Values, Region) = Timecycle.Prepare(weather, region);

    internal Dictionary<string, float[]> Values { get; }

    internal Dictionary<string, float[]>? Region { get; }
}
