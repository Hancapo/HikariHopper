using System.Numerics;
using HikariHopper.Core;
using HikariHopper.Rendering;
using HikariHopper.Games.Gta5.Files;

namespace HikariHopper.Games.Gta5.Rendering;

/// <summary>
/// GTA V's timecycle boxes over its world, and the place the camera is in among them:
/// the region boxes the game's code adds over Los Santos for the weather's URBAN region
/// (the game's five, the one place their values are the code's), and the modifier boxes its maps add
/// (CMapData's timeCycleModifiers). Each box is at full strength inside it and fades
/// out over its range around it (three times as fast upwards and downwards), within its hours; a region or a modifier
/// takes its strongest box. The modifiers only interiors take are kept apart, and those for under water left out.
/// </summary>
internal sealed class TimecycleZones
{
    private readonly record struct Box(Vector3 Min, Vector3 Max, float Strength, float Range, float RangeReciprocal, int StartHour, int EndHour, int Modifier);

    /// <summary>The URBAN region's boxes, as the game adds them: each its corners, at full strength, over 750 m.</summary>
    internal static readonly TimecycleBox[] UrbanBoxes =
    [
        new(Urban, new(-1747.178f, -3506.0f, 0), new(1264.279f, 619.43f, 500), 100, 750, 0, 0),
        new(Urban, new(-2517.747f, -3347.342f, 0), new(-1713.271f, -133.549f, 271.342f), 100, 750, 0, 0),
        new(Urban, new(-2017.02f, -282.304f, 0), new(417, 1085, 271.342f), 100, 750, 0, 0),
        new(Urban, new(1254, -2489.396f, 0), new(1444, -197.25f, 267.59f), 100, 750, 0, 0),
        new(Urban, new(1254, -196.606f, 0), new(1756.208f, 112.971f, 267.59f), 100, 750, 0, 0),
    ];

    private const uint Urban = 0x7d7b904f;

    // The modifiers the game leaves out (the street lights', unless a command line asks for them).
    private static readonly uint[] Skipped = [0xA502C509, 0x77F1BF19, 0x2D909E01];

    private readonly Box[] regionBoxes;
    private readonly Box[] modifierBoxes;
    private readonly TimecycleModifier[] modifiers;
    private readonly float[] strengths;
    private readonly List<int> touched = [];

    /// <summary>The boxes of a game with this timecycle, and the modifier boxes of its maps.</summary>
    public TimecycleZones(GameTimecycle timecycle, IEnumerable<TimecycleBox> boxes)
    {
        // The region boxes find their region by name; the game blends no more than two regions, so only the second counts.
        int region = -1;
        for (int i = 0; i < timecycle.Regions.Count; i++)
            if (new CommonFury.Hashing.Hash32(timecycle.Regions[i].Name.ToLowerInvariant()).Value == Urban)
                region = i;
        regionBoxes = region == 1 ? [.. UrbanBoxes.Select(box => Make(box, -1))] : [];
        var used = new List<TimecycleModifier>();
        var numbers = new Dictionary<TimecycleModifier, int>(ReferenceEqualityComparer.Instance);
        var kept = new List<Box>();
        foreach (TimecycleBox box in boxes)
        {
            if (Array.IndexOf(Skipped, box.Name) >= 0 || !timecycle.Modifiers.TryGetValue(box.Name, out TimecycleModifier? modifier)
                || (modifier.Flags & TimecycleModifier.UnderwaterOnly) != 0
                || !(box.Min.X <= box.Max.X && box.Min.Y <= box.Max.Y && box.Min.Z <= box.Max.Z))
                continue;
            if (!numbers.TryGetValue(modifier, out int number))
            {
                numbers[modifier] = number = used.Count;
                used.Add(modifier);
            }
            kept.Add(Make(box, number));
        }
        modifierBoxes = [.. kept];
        modifiers = [.. used];
        strengths = new float[modifiers.Length];
    }

    /// <summary>How many modifier boxes there are.</summary>
    public int ModifierBoxes => modifierBoxes.Length;

    private static Box Make(TimecycleBox box, int modifier)
    {
        // The game's fix-up: a box with hours runs to the end of its last hour.
        int end = box.StartHour != box.EndHour ? (box.EndHour + 1) % 24 : box.EndHour;
        return new Box(box.Min, box.Max, box.Percentage * .01f, box.Range, box.Range == 0 ? 1 : 1 / box.Range, box.StartHour, end, modifier);
    }

    /// <summary>The place a camera at <paramref name="position"/> is in at <paramref name="hours"/> after midnight.</summary>
    public void Evaluate(Vector3 position, float hours, TimecyclePlace place)
    {
        hours = Timecycle.WrapHours(hours);
        int hour = Math.Clamp((int)hours, 0, 23);
        float within = hours - hour;
        float region = 0;
        foreach (Box box in regionBoxes)
        {
            // The region's strength is its boxes' alone (the box's own strength isn't applied to regions).
            float strength = Strength(box, position, hour, within);
            if (strength > 0)
                region = MathF.Max(region, strength);
        }
        place.Region = region;
        place.Modifiers.Clear();
        place.InteriorModifiers.Clear();
        foreach (Box box in modifierBoxes)
        {
            // tcBoxTree's query first: the box grown by its range against the point grown by 0.1 m.
            float range = box.Range + .1f;
            if (position.X < box.Min.X - range || position.X > box.Max.X + range || position.Y < box.Min.Y - range
                || position.Y > box.Max.Y + range || position.Z < box.Min.Z - range || position.Z > box.Max.Z + range)
                continue;
            float strength = Strength(box, position, hour, within) * box.Strength;
            if (strength <= 0)
                continue;
            if (strengths[box.Modifier] == 0)
                touched.Add(box.Modifier);
            strengths[box.Modifier] = MathF.Max(strengths[box.Modifier], strength);
        }
        foreach (int number in touched)
        {
            ((modifiers[number].Flags & TimecycleModifier.InteriorOnly) != 0 ? place.InteriorModifiers : place.Modifiers).Add((modifiers[number], strengths[number]));
            strengths[number] = 0;
        }
        touched.Clear();
        // Applied in the game's order of its modifiers.
        if (place.Modifiers.Count > 1)
            place.Modifiers.Sort(static (a, b) => a.Modifier.Order.CompareTo(b.Modifier.Order));
        if (place.InteriorModifiers.Count > 1)
            place.InteriorModifiers.Sort(static (a, b) => a.Modifier.Order.CompareTo(b.Modifier.Order));
    }

    /// <summary>
    /// The ambient scales, natural and artificial, of a placement outside interiors at <paramref name="position"/> at
    /// <paramref name="hours"/>, as the game works them out for one whose archetype takes them from where it is: natural
    /// one and artificial nought, but where modifier boxes set natural_ambient_multiplier (the lowest wins) or
    /// artificial_int_ambient_multiplier (the highest), each from that default by its box's strength; then the
    /// modifiers flagged to interpolate their ambient blend theirs over that, a box at a time.
    /// </summary>
    public Vector2 AmbientScale(Vector3 position, float hours)
    {
        hours = Timecycle.WrapHours(hours);
        int hour = Math.Clamp((int)hours, 0, 23);
        float within = hours - hour;
        float natural = 1, artificial = 0;
        bool interpolated = false;
        for (int pass = 0; pass < 2; pass++)
        {
            foreach (Box box in modifierBoxes)
            {
                float range = box.Range + .1f;
                if (position.X < box.Min.X - range || position.X > box.Max.X + range || position.Y < box.Min.Y - range
                    || position.Y > box.Max.Y + range || position.Z < box.Min.Z - range || position.Z > box.Max.Z + range)
                    continue;
                float strength = Strength(box, position, hour, within) * box.Strength;
                if (strength <= 0)
                    continue;
                TimecycleModifier modifier = modifiers[box.Modifier];
                if ((modifier.Flags & TimecycleModifier.InteriorOnly) != 0)
                    continue;
                bool interpolates = (modifier.Flags & TimecycleModifier.InterpolateAmbient) != 0;
                interpolated |= interpolates;
                if (interpolates != (pass == 1))
                    continue;
                bool hasNatural = modifier.TryGetValue("natural_ambient_multiplier", out float naturalValue);
                bool hasArtificial = modifier.TryGetValue("artificial_int_ambient_multiplier", out float artificialValue);
                if (pass == 0)
                {
                    if (hasNatural)
                        natural = MathF.Min(natural, (1 - strength) + naturalValue * strength);
                    if (hasArtificial)
                        artificial = MathF.Max(artificial, artificialValue * strength);
                }
                else
                {
                    if (hasNatural)
                        natural += (naturalValue - natural) * strength;
                    if (hasArtificial)
                        artificial += (artificialValue - artificial) * strength;
                }
            }
            if (!interpolated)
                break;
        }
        return new Vector2(natural, artificial);
    }

    // A box's strength: one less the distance outside the box (heights counted three times) over its range, by
    // how far into its hours the time is.
    private static float Strength(in Box box, Vector3 position, int hour, float within)
    {
        Vector3 centre = (box.Min + box.Max) / 2, extent = (box.Max - box.Min) / 2;
        Vector3 outside = Vector3.Max(Vector3.Zero, Vector3.Abs(position - centre) - extent) * new Vector3(1, 1, 3);
        return (1 - box.RangeReciprocal * outside.Length()) * TimeStrength(box.StartHour, box.EndHour, hour, within);
    }

    // A box's strength by the hour: full strength in its hours, fading in over the hour before them and out over the last.
    internal static float TimeStrength(int start, int end, int hour, float within)
    {
        if (start == end)
            return 1;
        if ((hour + 1) % 24 == start)
            return within;
        if (hour == end)
            return 1 - within;
        if (start < end)
            return hour >= start && hour <= end ? 1 : 0;
        return hour >= end && hour < start ? 0 : 1;
    }
}
