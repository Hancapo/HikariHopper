namespace HikariHopper.Core;

/// <summary>Finds a game's objects by name, for the world's shelf.</summary>
internal static class WorldObjectSearch
{
    // What the names of the objects made to be placed anywhere start with; the rest belong to one spot of the map.
    private const string Prop = "prop_";

    /// <summary>An object's name as its tile says it, without the start every prop's shares.</summary>
    public static string Short(string name) => name.StartsWith(Prop, StringComparison.Ordinal) && name.Length > Prop.Length ? name[Prop.Length..] : name;

    /// <summary>
    /// The objects with every word of <paramref name="text"/> in their names, all of them for none: those whose name
    /// starts with the first word come first, then those with a part that does, then the rest; the props before the
    /// others in each, and otherwise in the order given.
    /// </summary>
    public static IReadOnlyList<WorldObject> Find(IReadOnlyList<WorldObject> objects, string text)
    {
        string[] words = text.ToLowerInvariant().Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
        var groups = new List<WorldObject>[6];
        for (int i = 0; i < groups.Length; i++)
            groups[i] = [];
        foreach (WorldObject candidate in objects)
        {
            string name = candidate.Name;
            if (!words.All(word => name.Contains(word, StringComparison.Ordinal)))
                continue;
            int rank = words.Length == 0 || name.StartsWith(words[0], StringComparison.Ordinal) || Short(name).StartsWith(words[0], StringComparison.Ordinal) ? 0
                : name.Contains("_" + words[0], StringComparison.Ordinal) ? 1 : 2;
            groups[rank * 2 + (name.StartsWith(Prop, StringComparison.Ordinal) ? 0 : 1)].Add(candidate);
        }
        return [.. groups.SelectMany(group => group)];
    }
}
