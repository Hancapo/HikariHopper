namespace HikariHopper.Core;

/// <summary>A tint an object's model has, as a map says which one it takes.</summary>
/// <param name="Value">What the map says for it.</param>
/// <param name="Bands">The colours it gives the model, as 0xRRGGBB, and how much of the model each covers, the most first.</param>
internal sealed record ObjectTint(uint Value, IReadOnlyList<(uint Colour, float Share)> Bands);

/// <summary>The tints that tell an object's model apart: none for one that looks the same whatever a map says.</summary>
/// <param name="choices">Each that looks like no other.</param>
/// <param name="looks">Which of them each value looks like, from 0: negative for one that isn't a tint.</param>
internal sealed class ObjectTints(IReadOnlyList<ObjectTint> choices, IReadOnlyList<int> looks)
{
    public static ObjectTints None { get; } = new([], []);

    public IReadOnlyList<ObjectTint> Choices => choices;

    /// <summary>Which of them a value looks like: one past the last is the last. Negative for none.</summary>
    public int IndexOf(uint value) => looks.Count == 0 ? -1 : looks[(int)Math.Min(value, (uint)looks.Count - 1)];
}
