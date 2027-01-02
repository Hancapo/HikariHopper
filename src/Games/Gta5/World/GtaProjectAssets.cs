using CommonFury.Hashing;
using FiveFury;
using FiveFury.Assets;
using FiveFury.Ytyp;
using HikariHopper.Core;
using HikariHopper.Rendering.World;

namespace HikariHopper.Games.Gta5.World;

/// <summary>A GTA V mod's files beside the world: its YTYPs' archetypes, its models and its texture dictionaries.</summary>
internal sealed class GtaProjectAssets : ProjectAssets
{
    /// <summary>
    /// One of its files. <paramref name="Version"/> is another for each content a file has had, and never nought, which the
    /// game's own have: what's kept of one isn't taken for the other.
    /// </summary>
    internal sealed record OwnFile(string Path, long Size, int Version, byte[]? Edited = null);

    // How far an object is seen from whose archetype doesn't say, in metres.
    private const float UnsaidDistance = 100;

    private readonly Dictionary<(uint Hash, GameFileType Type), OwnFile> files;
    private readonly Dictionary<uint, string> names;
    private readonly Func<uint, uint[]?> chain;

    /// <summary>Its interiors, by their names' hashes.</summary>
    internal IReadOnlyDictionary<uint, MloArchetypeDef> Interiors { get; private init; } = new Dictionary<uint, MloArchetypeDef>();

    /// <summary>The models of its objects that the game animates by itself.</summary>
    internal IReadOnlyDictionary<WorldAssetKey, WorldMovingObject> Moving { get; private init; } = new Dictionary<WorldAssetKey, WorldMovingObject>();

    private GtaProjectAssets(IReadOnlyList<WorldObject> objects, IReadOnlyDictionary<string, string> problems,
        Dictionary<(uint Hash, GameFileType Type), OwnFile> files, Dictionary<uint, string> names, Func<uint, uint[]?> chain)
        : base(objects, problems) => (this.files, this.names, this.chain) = (files, names, chain);

    /// <summary>Its file of a name and a type; null when it has none.</summary>
    internal OwnFile? File(uint hash, GameFileType type) => files.GetValueOrDefault((hash, type));

    /// <summary>What a file of its is called, by its name's hash.</summary>
    internal string? NameOf(uint hash) => names.GetValueOrDefault(hash);

    public override bool Has(WorldAssetKey key) => Differs(key, null, this);

    /// <summary>
    /// Whether an asset is made of other files with one than with the other; either can be none. One whose dictionaries
    /// aren't known, as it was never read, is said to be when any dictionary differs.
    /// </summary>
    internal static bool Differs(WorldAssetKey key, GtaProjectAssets? before, GtaProjectAssets? after)
    {
        if (GtaWorldIndex.TypeOf(key.Extension) is not { } type)
            return false;
        if (Version(key.Hash, type) is var (was, now) && was != now)
            return true;
        WorldMovingObject? moved = before?.MovesOf(key), moves = after?.MovesOf(key);
        if (moved != moves || moves is { } own && Version(own.Clips, GameFileType.Ycd) is var (old, young) && old != young)
            return true;
        GtaProjectAssets? either = after ?? before;
        if (either is null || !HasTextures(before) && !HasTextures(after))
            return false;
        return either.chain(key.TextureDictionary) is { } dictionaries
            ? dictionaries.Any(dictionary => Version(dictionary, GameFileType.Ytd) is var (a, b) && a != b)
            : (before?.files ?? []).Concat(after?.files ?? []).Any(file => file.Key.Type == GameFileType.Ytd && Version(file.Key.Hash, GameFileType.Ytd) is var (a, b) && a != b);

        (int Was, int Now) Version(uint hash, GameFileType of) => (before?.File(hash, of)?.Version ?? 0, after?.File(hash, of)?.Version ?? 0);
        static bool HasTextures(GtaProjectAssets? assets) => assets?.files.Keys.Any(file => file.Type == GameFileType.Ytd) == true;
    }

    private WorldMovingObject? MovesOf(WorldAssetKey key) => Moving.TryGetValue(key, out WorldMovingObject own) ? own : null;

    /// <summary>Reads a file of its as it now is, whoever has it open: with what's changed in it here, saved or not.</summary>
    internal static byte[] Read(OwnFile file) => file.Edited ?? Read(file.Path);

    private static byte[] Read(string file)
    {
        using var stream = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        var bytes = new byte[stream.Length];
        stream.ReadExactly(bytes);
        return bytes;
    }

    /// <param name="own">The mod's files, each with the name the game knows it by.</param>
    /// <param name="inGame">Whether the game has a model.</param>
    /// <param name="nameOf">The game's name for a hash, for an object no file is named after.</param>
    /// <param name="chain">The dictionaries a model's textures are looked for in, where that's known.</param>
    public static GtaProjectAssets Read(IReadOnlyList<(string Name, ProjectFile File)> own, Func<uint, GameFileType, bool> inGame, Func<uint, string> nameOf, Func<uint, uint[]?> chain)
    {
        var files = new Dictionary<(uint, GameFileType), OwnFile>();
        var names = new Dictionary<uint, string>();
        var problems = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var types = new List<ProjectFile>();
        foreach ((string name, ProjectFile file) in own)
        {
            GameFileType? type = file.Extension switch
            {
                "ydr" => GameFileType.Ydr,
                "yft" => GameFileType.Yft,
                "ydd" => GameFileType.Ydd,
                "ytd" => GameFileType.Ytd,
                "ybn" => GameFileType.Ybn,
                "ycd" => GameFileType.Ycd,
                _ => null,
            };
            if (file.Kind == ProjectFileKind.Archetypes)
                types.Add(file);
            else if (type is { } known)
                files.TryAdd((new Hash32(name).Value, known), new OwnFile(file.Path, file.Stamp.Size, HashCode.Combine(file.Path, file.Stamp) | 1, file.Edited));
            if (type is not null)
                names.TryAdd(new Hash32(name).Value, name);
        }
        var objects = new Dictionary<uint, WorldObject>();
        var interiors = new Dictionary<uint, MloArchetypeDef>();
        var moving = new Dictionary<WorldAssetKey, WorldMovingObject>();
        foreach (ProjectFile file in types)
        {
            Ytyp ytyp;
            try
            {
                ytyp = Ytyp.Read(file.Edited ?? Read(file.Path));
            }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException or InvalidDataException or ArgumentException or NotSupportedException
                or OverflowException or IndexOutOfRangeException)
            {
                Serilog.Log.Warning(error, "Couldn't read the archetype definitions {File}", file.Path);
                problems[file.Path] = error.Message;
                continue;
            }
            // Of two that define one, the first stands.
            foreach (MloArchetypeDef interior in ytyp.Archetypes.OfType<MloArchetypeDef>())
                interiors.TryAdd(interior.Name.Value, interior);
            GtaArchetype[] archetypes = [.. ytyp.Archetypes.Select(value => GtaArchetype.Of(value, file.Path)).OfType<GtaArchetype>()];
            foreach (var (model, moves) in GtaWorldCatalog.Moving(archetypes))
                moving.TryAdd(model, moves);
            foreach (GtaArchetype archetype in archetypes)
                if (GtaWorldIndex.TypeOf(archetype.Asset.Extension) is { } type
                    && (files.ContainsKey((archetype.Asset.Hash, type)) || inGame(archetype.Asset.Hash, type)))
                    objects.TryAdd(archetype.Name, Seen(archetype.Object(names.GetValueOrDefault(archetype.Name) ?? nameOf(archetype.Name))));
        }
        // Many a mod's say nothing of how far they're seen from, leaving it to its maps: placed as they are, they'd never be seen.
        static WorldObject Seen(WorldObject item) => item.Distance > 0 ? item : item with { Distance = UnsaidDistance };
        return new GtaProjectAssets([.. objects.Values.OrderBy(item => item.Name, StringComparer.Ordinal)], problems, files, names, chain) { Interiors = interiors, Moving = moving };
    }
}
