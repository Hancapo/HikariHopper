namespace HikariHopper.Core;

/// <summary>
/// Finds a game's objects for the world's shelf, by their names and by what they are: the folders they're in, whose names
/// say it, or the other words those go by.
/// </summary>
internal static class WorldObjectSearch
{
    // What the names of the objects made to be placed anywhere start with; the rest belong to one spot of the map.
    private const string Prop = "prop_";

    // The fewest letters that are the start of a word: fewer are all of it ("tv").
    private const int LeastStart = 3;

    /// <summary>The words of a text, in lower case and with no accents.</summary>
    public static string[] Words(string? text) => (text ?? "").ToLowerInvariant()
        .Replace('á', 'a').Replace('é', 'e').Replace('í', 'i').Replace('ó', 'o').Replace('ú', 'u').Replace('ü', 'u').Replace('ñ', 'n').Replace('’', '\'')
        .Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);

    /// <summary>Where a word of a name starts with <paramref name="word"/>; -1 where none does.</summary>
    public static int At(string name, string word)
    {
        for (int at = 0; (at = name.IndexOf(word, at, StringComparison.OrdinalIgnoreCase)) >= 0; at++)
        {
            int end = at + word.Length;
            if ((at == 0 || !char.IsLetterOrDigit(name[at - 1])) && (word.Length >= LeastStart || end == name.Length || !char.IsLetterOrDigit(name[end])
                || name[end] == 's' && (end + 1 == name.Length || !char.IsLetterOrDigit(name[end + 1]))))
                return at;
        }
        return -1;
    }

    // The fewest letters that a place is looked for by: with fewer, too many start with them.
    private const int LeastPlace = 4;

    /// <summary>
    /// The objects of the places called by the whole of what's looked for, or the start of it ("ammu-n", "contract"): a word
    /// of one's name says little ("Barber shop").
    /// </summary>
    public static HashSet<WorldObject> In(IEnumerable<WorldObjectFolder> folders, string[] words)
    {
        var there = new HashSet<WorldObject>(ReferenceEqualityComparer.Instance);
        string text = string.Join(' ', words);
        if (text.Length >= LeastPlace)
            foreach (WorldObjectFolder place in folders.Where(folder => folder.BySource).SelectMany(folder => folder.Folders))
            {
                string name = string.Join(' ', Words(place.Name));
                if (name.StartsWith(text, StringComparison.Ordinal) || name.StartsWith($"the {text}", StringComparison.Ordinal))
                    there.UnionWith(place.Objects);
            }
        return there;
    }

    /// <summary>What the folders say of a word: the objects in those called by it, and the paths of the folders those are in.</summary>
    internal sealed record Called(HashSet<WorldObject> Objects, HashSet<string> Over);

    // Whether a name is no more than the word, one or several of it: "bin" and "Bins".
    private static bool Is(string name, string word) => name.StartsWith(word, StringComparison.OrdinalIgnoreCase)
        && name.AsSpan(word.Length) is "" or "s" or "es";

    /// <summary>
    /// The objects of the folders called by a word: all of those of one that's called just that ("Bins"), and otherwise the
    /// deepest ones, so of one with some in it that are ("Doors and gates") those alone ("Garage doors"), not all it has.
    /// </summary>
    public static Called Look(IEnumerable<WorldObjectFolder> folders, string word)
    {
        var called = new Called(new(ReferenceEqualityComparer.Instance), new(StringComparer.Ordinal));
        foreach (WorldObjectFolder folder in folders)
            In(folder, folder.Name);
        return called;

        bool In(WorldObjectFolder folder, string path)
        {
            if (Is(folder.Name, word) || folder.Words.Any(other => Is(other, word)))
            {
                called.Objects.UnionWith(folder.Objects);
                return true;
            }
            bool inside = false;
            foreach (WorldObjectFolder deeper in folder.Folders)
                inside |= In(deeper, $"{path}/{deeper.Name}");
            if (inside)
                called.Over.Add(path);
            else if (At(folder.Name, word) < 0 && !folder.Words.Any(other => At(other, word) >= 0))
                return false;
            else
                called.Objects.UnionWith(folder.Objects);
            return true;
        }
    }

    /// <summary>
    /// The objects with every one of <paramref name="words"/> in their names or, as <paramref name="called"/> has them, in
    /// what they're called; all of them for none. Those whose name starts with the first word come first, then those with a
    /// part that does, those only called by it, or in <paramref name="there"/>, and the rest; the props before the
    /// others in each, and otherwise in the order given.
    /// </summary>
    public static IReadOnlyList<WorldObject> Find(IReadOnlyList<WorldObject> objects, string[] words, IReadOnlyList<Called>? called = null, HashSet<WorldObject>? there = null)
    {
        var groups = new List<WorldObject>[8];
        for (int i = 0; i < groups.Length; i++)
            groups[i] = [];
        foreach (WorldObject candidate in objects)
        {
            string name = candidate.Name;
            bool all = true;
            for (int i = 0; all && i < words.Length; i++)
                all = name.Contains(words[i], StringComparison.Ordinal) || called?[i].Objects.Contains(candidate) == true;
            bool placed = there?.Contains(candidate) == true;
            if (!all && !placed)
                continue;
            // A match right after prop_ ranks as a start, even though the tile shows the full identifier.
            bool prop = name.StartsWith(Prop, StringComparison.Ordinal);
            int rank = words.Length == 0 || name.StartsWith(words[0], StringComparison.Ordinal)
                || prop && name.AsSpan(Prop.Length).StartsWith(words[0], StringComparison.Ordinal) ? 0
                : name.Contains("_" + words[0], StringComparison.Ordinal) ? 1
                : placed || called?[0].Objects.Contains(candidate) == true ? 2 : 3;
            groups[rank * 2 + (prop ? 0 : 1)].Add(candidate);
        }
        return [.. groups.SelectMany(group => group)];
    }
}
