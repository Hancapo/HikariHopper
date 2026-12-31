namespace HikariHopper.Core;

/// <summary>
/// What a game gives the 3D viewer for one of its models, beyond the file and the dictionaries beside it
/// (<see cref="GameModule.ModelInputs"/>); each null where the game has none for it. A game gives more of its own
/// by deriving from it.
/// </summary>
internal record ModelGameInputs
{
    /// <summary>A game that gives nothing.</summary>
    public static readonly ModelGameInputs None = new();

    /// <summary>The game's dictionaries for a drawable's textures, as the game finds them, each read when the search reaches it.</summary>
    public Task<IReadOnlyList<Rendering.NearbyDictionary>>? Dictionaries { get; init; }

    /// <summary>The game's dictionaries holding a texture of a name, nearest the model first; null when it can't say.</summary>
    public Func<string, IReadOnlyList<Rendering.NearbyDictionary>?>? Holding { get; init; }

    /// <summary>
    /// The game's collision materials, for a collision: its library's catalog of them, which only its model format reads
    /// (<see cref="Rendering.ModelReadInputs.CollisionMaterials"/>).
    /// </summary>
    public Task<object?>? CollisionMaterials { get; init; }

    /// <summary>The animation the game has for the model; none for most.</summary>
    public Task<Rendering.Animation.SceneAnimation?>? Animation { get; init; }

    /// <summary>The sun's and moon's paths across the game's sky.</summary>
    public Task<Rendering.SkyPath>? Sky { get; init; }
}
