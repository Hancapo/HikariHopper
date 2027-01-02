using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace HikariHopper.Core;

/// <summary>
/// What a mod's folder can't say of itself, kept in a file in it that goes with it: the game it's for, the files it uses
/// from elsewhere, and what's shown in the place of what. None of the mod's work is in it, and it doesn't list the
/// folder's files. What it has that this version doesn't know is written back as it was.
/// </summary>
internal sealed record ProjectSettings
{
    public const string Extension = ".hhproj";

    // How the file is laid out: one laid out by a later number isn't read, or written over.
    private const int Version = 1;

    // More than any has: a file of another kind with its extension isn't read whole.
    private const long MostBytes = 1 << 20;

    private static readonly JsonSerializerOptions Layout = new() { WriteIndented = true, Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    // Everything the file has, as it was read.
    private JsonObject Whole { get; init; } = [];

    /// <summary>What the project is called; null for its folder's name.</summary>
    public string? Name { get; init; }

    /// <summary>The edition of the game it's for (<see cref="KeyOf"/>); null for any.</summary>
    public string? Game { get; init; }

    /// <summary>The DLC level the world is shown at for it (<see cref="WorldLevel.Key"/>); null for whichever it's at.</summary>
    public string? Level { get; init; }

    /// <summary>The files from outside its folder, by their paths from it.</summary>
    public IReadOnlyList<string> Outside { get; init; } = [];

    /// <summary>The game's maps some of its maps are shown in the place of, by the maps' paths from the folder: those called otherwise.</summary>
    public IReadOnlyDictionary<string, string> Replaces { get; init; } = new Dictionary<string, string>();

    /// <summary>What an edition of a game is called here: "gta5-enhanced".</summary>
    public static string KeyOf(GameEditionInfo edition) => edition.Id == edition.Game.Id ? edition.Id : $"{edition.Game.Id}-{edition.Id}";

    /// <summary>The edition called <paramref name="game"/> here (<see cref="KeyOf"/>); null for none this version knows.</summary>
    public static GameEditionInfo? EditionOf(string? game) => GameCatalog.Editions.FirstOrDefault(edition => string.Equals(KeyOf(edition), game, StringComparison.OrdinalIgnoreCase));

    /// <summary>Whether a project for <paramref name="game"/> can be opened in an edition: in any of its game's, which show each other's files.</summary>
    public static bool IsFor(string? game, GameEditionInfo edition) => game is null || EditionOf(game)?.Game.Id == edition.Game.Id;

    /// <summary>What a game is called to the user, by its name here.</summary>
    public static string NameOf(string game) => EditionOf(game)?.ShortName ?? game;

    /// <summary>Reads a project's file.</summary>
    /// <exception cref="InvalidDataException">It isn't one, or a later version of HikariHopper made it.</exception>
    /// <exception cref="IOException">It can't be read.</exception>
    public static ProjectSettings Read(string file)
    {
        if (new FileInfo(file).Length > MostBytes)
            throw new InvalidDataException("it isn't a project's file");
        JsonObject whole;
        try
        {
            whole = JsonNode.Parse(File.ReadAllText(file), documentOptions: new JsonDocumentOptions { CommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true }) as JsonObject
                ?? throw new InvalidDataException("it isn't a project's file");
            // Read whole here: a name in it twice is only found as it's looked at.
            _ = whole.Count;
        }
        catch (Exception error) when (error is JsonException or ArgumentException)
        {
            throw new InvalidDataException($"it's damaged ({error.Message})", error);
        }
        if (whole["version"] is JsonValue number && number.TryGetValue(out int version) && version > Version)
            throw new InvalidDataException("a later version of HikariHopper made it");
        return new ProjectSettings
        {
            Whole = whole,
            Name = Text(whole["name"]),
            Game = Text(whole["game"]),
            Level = Text(whole["dlc"]),
            Outside = [.. (whole["outside"] as JsonArray ?? []).Select(Text).OfType<string>()],
            Replaces = (whole["replaces"] as JsonObject ?? []).Where(pair => Text(pair.Value) is not null)
                .ToDictionary(pair => pair.Key, pair => Text(pair.Value)!, StringComparer.OrdinalIgnoreCase),
        };
    }

    /// <summary>The file as it's written.</summary>
    public byte[] Write()
    {
        var made = (JsonObject)Whole.DeepClone();
        made["version"] = Version;
        Put("name", Name);
        Put("game", Game);
        Put("dlc", Level);
        Put("outside", Outside.Count == 0 ? null : new JsonArray([.. Outside.Select(path => (JsonNode)JsonValue.Create(path))]));
        Put("replaces", Replaces.Count == 0 ? null : new JsonObject(Replaces.OrderBy(pair => pair.Key, StringComparer.OrdinalIgnoreCase)
            .Select(pair => KeyValuePair.Create(pair.Key, (JsonNode?)JsonValue.Create(pair.Value)))));
        return Encoding.UTF8.GetBytes(made.ToJsonString(Layout) + Environment.NewLine);

        void Put(string name, JsonNode? value)
        {
            if (value is null)
                made.Remove(name);
            else
                made[name] = value;
        }
    }

    /// <summary>Whether two would be written the same.</summary>
    public bool Same(ProjectSettings other) => Write().AsSpan().SequenceEqual(other.Write());

    private static string? Text(JsonNode? node) =>
        node is JsonValue value && value.TryGetValue(out string? text) && !string.IsNullOrWhiteSpace(text) ? text : null;
}
