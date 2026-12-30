namespace HikariHopper.Rendering;

/// <summary>
/// One of GTA V's timecycle modifiers, as its file has it: the two values of each field it sets (what the field blends
/// to, and for some fields a multiplier or the top of a range: the game's variable table says which), its user flags,
/// and where it was read among all of them, which is the order the game applies them in.
/// </summary>
internal sealed record TimecycleModifier(int Order, uint Flags, Dictionary<string, (float A, float B)> Fields)
{
    public string Name { get; init; } = "";

    /// <summary>The modifier applies only with the camera under water (the game's first user flag).</summary>
    public const uint UnderwaterOnly = 1;

    /// <summary>The modifier applies only inside an interior (its second).</summary>
    public const uint InteriorOnly = 2;

    /// <summary>The modifier's ambient scales blend over those of the boxes before it rather than join them (its fourth).</summary>
    public const uint InterpolateAmbient = 8;

    /// <summary>The first value of a field it sets.</summary>
    public bool TryGetValue(string name, out float value)
    {
        bool found = Fields.TryGetValue(name, out var values);
        value = values.A;
        return found;
    }
}
