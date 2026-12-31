namespace HikariHopper.Rendering.Animation;

/// <summary>What a clip dictionary (.ycd) animates: the objects whose models are at hand, and every clip in it.</summary>
/// <param name="Objects">By name; none for one of characters, vehicles or cutscenes.</param>
internal sealed record AnimationContents(IReadOnlyList<AnimatedObject> Objects, IReadOnlyList<(string Name, float Seconds)> Clips)
{
    /// <summary>
    /// The objects of a dictionary among the models beside it and the game's: those <paramref name="animate"/> has an
    /// animation for, one a name. A model beside it is taken before the game's own.
    /// </summary>
    /// <param name="beside">The models in its folder, by file name.</param>
    /// <param name="game">The game's models it may animate, by the hash of their names: each one's path from the game folder.</param>
    public static IReadOnlyList<AnimatedObject> Match(IEnumerable<string> beside, IEnumerable<KeyValuePair<uint, string>> game, Func<string, uint> hash,
        Func<uint, SceneAnimation?> animate, Func<string, byte[]> read)
    {
        var found = new Dictionary<uint, AnimatedObject>();
        foreach (string file in beside)
            if (hash(Path.GetFileNameWithoutExtension(file)) is var name && !found.ContainsKey(name) && animate(name) is { } own)
                found[name] = new AnimatedObject(file, own);
        foreach (var (name, path) in game)
            if (!found.ContainsKey(name) && animate(name) is { } own)
                found[name] = new AnimatedObject(Path.GetFileName(path), own) { GamePath = path, Read = () => read(path) };
        return [.. found.Values.OrderBy(item => item.File, StringComparer.OrdinalIgnoreCase)];
    }
}

/// <summary>An object a clip dictionary animates, and how.</summary>
/// <param name="File">Its model's file name.</param>
internal sealed record AnimatedObject(string File, SceneAnimation Animation)
{
    /// <summary>Its model's path from the game folder, RPFs as folders; null for one beside the dictionary.</summary>
    public string? GamePath { get; init; }

    /// <summary>Reads its model from the game, on any thread; null for one beside the dictionary.</summary>
    public Func<byte[]>? Read { get; init; }

    public string Name => Path.GetFileNameWithoutExtension(File);
}
