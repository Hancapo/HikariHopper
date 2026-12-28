using System.Numerics;
using RedFury.Hashing;
using RedFury.Timecycle;

namespace HikariHopper.Games.Rdr2.World;

/// <summary>A room of an interior, in the interior's coordinates.</summary>
/// <param name="Least">The corner of the box round what's in it and its openings, and <paramref name="Most"/> the other.</param>
/// <param name="Timecycle">What it changes of the timecycle, by its name's hash; nought for nothing.</param>
/// <param name="Secondary">What it changes over that.</param>
internal readonly record struct Rdr2Room(Vector3 Least, Vector3 Most, uint Timecycle, uint Secondary);

/// <summary>An interior where a map puts it, with its rooms.</summary>
internal sealed record Rdr2PlacedInterior(Matrix4x4 Transform, Rdr2Room[] Rooms);

/// <summary>
/// The interiors of Red Dead Redemption 2's world, and what the room the camera is in changes of the timecycle: the light
/// its lamps fill it with, how much of what comes in from outside it keeps, and how it's exposed and graded.
/// </summary>
/// <param name="modifiers">The game's timecycle modifiers, by their names' hashes.</param>
internal sealed class Rdr2Interiors(IReadOnlyList<Rdr2PlacedInterior> interiors, IReadOnlyDictionary<uint, IReadOnlyDictionary<string, float>> modifiers)
{
    // How far a room is taken to reach past what's in it.
    private const float Around = .5f;

    private readonly (Matrix4x4 ToLocal, Vector3 Position, Rdr2Room[] Rooms)[] placed = [.. interiors.Where(interior => interior.Rooms.Length > 0)
        .Select(interior => (Matrix4x4.Invert(interior.Transform, out Matrix4x4 back) ? back : default, interior.Transform.Translation, interior.Rooms))];

    private Vector3 last = new(float.NaN);
    private IReadOnlyDictionary<string, float>? found;

    /// <summary>What the room a place is in changes, each field to its value; null outside, or in one that changes nothing.</summary>
    public IReadOnlyDictionary<string, float>? At(Vector3 place)
    {
        if (place == last)
            return found;
        last = place;
        Rdr2Room? within = null;
        float smallest = float.MaxValue;
        foreach (var (toLocal, position, rooms) in placed)
        {
            // None of the game's reach this far.
            if (Vector3.DistanceSquared(place, position) > 150 * 150)
                continue;
            Vector3 local = Vector3.Transform(place, toLocal);
            foreach (Rdr2Room room in rooms)
            {
                Vector3 least = room.Least - new Vector3(Around), most = room.Most + new Vector3(Around), size = most - least;
                // The smallest it's in, where one is round another.
                if (Vector3.Clamp(local, least, most) == local && size.X * size.Y * size.Z < smallest)
                    (within, smallest) = (room, size.X * size.Y * size.Z);
            }
        }
        if (within is not { } own)
            return found = null;
        var fields = new Dictionary<string, float>();
        foreach (uint name in (uint[])[own.Timecycle, own.Secondary])
            if (modifiers.TryGetValue(name, out var values))
                // Not how far is drawn: the world is seen through the windows.
                foreach (var (field, value) in values.Where(field => field.Key != "far_clip"))
                    fields[field] = value;
        return found = fields.Count == 0 ? null : fields;
    }

    /// <summary>The game's timecycle modifiers, from its files; a file it hasn't or that can't be read is left out.</summary>
    public static IReadOnlyDictionary<uint, IReadOnlyDictionary<string, float>> ReadModifiers(Func<string, byte[]?> read)
    {
        var all = new Dictionary<uint, IReadOnlyDictionary<string, float>>();
        for (int file = 1; file <= 8; file++)
            try
            {
                if (read($"common:/data/timecycle/timecycle_mods_{file}.xml") is { } xml)
                    foreach (TimecycleModifier modifier in TimecycleModifierFile.Read(xml).Modifiers)
                        all[Jenkins.Hash(modifier.Name.ToLowerInvariant())] = modifier.Parameters.GroupBy(field => field.Name)
                            .ToDictionary(field => field.Key, field => field.Last().Value.A);
            }
            catch (Exception error) when (error is IOException or InvalidDataException or System.Xml.XmlException or NotSupportedException or ArgumentException)
            {
            }
        return all;
    }
}
