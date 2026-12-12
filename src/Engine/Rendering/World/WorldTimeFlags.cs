namespace HikariHopper.Rendering.World;

/// <summary>
/// A timed archetype's time flags, as both games' time archetypes have them: bits 0-23 one per hour of the day (lights'
/// time flags use the same hour bits), and bit 24 letting the entity switch while it's on screen.
/// </summary>
internal static class WorldTimeFlags
{
    /// <summary>Bits 0-23: one per hour of the day.</summary>
    public const uint AllHours = 0xFFFFFF;

    /// <summary>Bit 24: the entity may switch while on screen; otherwise it waits until out of view.</summary>
    public const uint FlipWhileVisible = 1u << 24;

    /// <summary>Tests the hour bit of time flags; the hour must be 0 through 23.</summary>
    public static bool ActiveAt(uint timeFlags, int hour)
    {
        if ((uint)hour >= 24)
            throw new ArgumentOutOfRangeException(nameof(hour));
        return (timeFlags & (1u << hour)) != 0;
    }
}
