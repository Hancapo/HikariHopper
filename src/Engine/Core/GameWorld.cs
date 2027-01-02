using System.Collections.Concurrent;
using System.Collections.Frozen;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using HikariHopper.Rendering.World;

namespace HikariHopper.Core;

/// <summary>
/// A game's world, as HikariHopper shows it: its index (its maps, every placement in them and their levels of detail),
/// built in the background the first time (a minute or two, saying how far it has got) and cached on disk until the
/// game's archives change, then read back in a few seconds. Each game's module builds its own (GameModule.BuildWorld);
/// both feed the world's LOD graph (WorldLodGraph), which the one streamer
/// and renderer draw. One per game folder, shared by its tabs; GTA V's at the DLC level chosen for the folder
/// (<see cref="SetLevel"/>), each level indexed and cached on its own.
/// </summary>
internal sealed class GameWorld
{
    private static readonly Serilog.ILogger Logger = Serilog.Log.ForContext<GameWorld>();

    private static readonly ConcurrentDictionary<string, GameWorld> Shared = new(StringComparer.OrdinalIgnoreCase);

    private readonly string root;
    private readonly ArchiveKeys keys;
    private readonly object gate = new();
    private WorldProgress progress = new("", null);
    private WorldDlcLevel level;
    private IReadOnlyList<WorldLevel> levels = [];
    // The build of the index being made, cancelled when another level is chosen meanwhile.
    private CancellationTokenSource? building;
    // The changes to its archives under way (LetGo), and what an index asked for meanwhile waits for: the last to end.
    private int changes;
    private TaskCompletionSource? changed;

    internal GameWorld(string root, ArchiveKeys keys)
    {
        (this.root, this.keys) = (root, keys);
        level = WorldLevel.Parse(AppSettings.GetString(LevelKey));
    }

    /// <summary>The world of the game at <paramref name="root"/>, shared by every caller.</summary>
    public static GameWorld ForGame(string root, ArchiveKeys keys) =>
        Shared.GetOrAdd(Normalized(root), path => new GameWorld(path, keys));

    /// <summary>Whether the world of the game at <paramref name="root"/> was started already, by a tab that showed it.</summary>
    public static bool Started(string root) => Shared.ContainsKey(Normalized(root));

    private static string Normalized(string root) => Path.TrimEndingDirectorySeparator(Path.GetFullPath(root));

    /// <summary>Forgets every shared instance; for tests.</summary>
    internal static void ForgetAll() => Shared.Clear();

    /// <summary>
    /// Builds the index from the game's archives, by the game its keys are for; tests replace it. Given the game folder,
    /// its keys, the DLC level (GTA V's), a report of how far it has got, and a cancellation.
    /// </summary>
    internal static Func<string, ArchiveKeys, WorldDlcLevel, Action<WorldProgress>, CancellationToken, WorldIndex> Builder { get; set; } = Build;

    // By the module of the game the keys are for (GameModule.BuildWorld).
    private static WorldIndex Build(string root, ArchiveKeys keys, WorldDlcLevel level, Action<WorldProgress> report, CancellationToken cancellation)
    {
        foreach (GameModule module in GameCatalog.Modules)
            if (module.BuildWorld(root, keys, level, report, cancellation) is { } index)
                return index;
        throw new NotSupportedException("This game has no world HikariHopper shows yet.");
    }

    // How long a change to an archive waits for the worlds that read it: a streamer finishes the assets it's reading, a
    // build the maps. One that holds on longer is left, and the change says the file is in use.
    private static readonly TimeSpan LetGoTimeout = TimeSpan.FromSeconds(10);

    /// <summary>
    /// Has the worlds that read what's at <paramref name="path"/> (a game's archive, or a folder of them) close their
    /// archives, as Windows doesn't replace, rename or delete an open file. Their indexes go, no longer the game's as it
    /// is: a tab that shows the world has it made again once what this returns is disposed, the others when they show it.
    /// </summary>
    public static IDisposable LetGo(string path)
    {
        string full = Normalized(path);
        List<GameWorld> reading = [.. Shared.Values.Where(world => world.Reads(full))];
        Task[] closing = [.. reading.Select(world => world.Drop())];
        using QuietWait.Scope quiet = QuietWait.Here();
        if (!Task.WaitAll(closing, LetGoTimeout))
            Logger.Warning("The world still reads {Path}, which is about to change", full);
        return new Change(reading);
    }

    // A change to archives under way: once it's over, the worlds that read them can be made again.
    private sealed class Change(List<GameWorld> worlds) : IDisposable
    {
        public void Dispose()
        {
            foreach (GameWorld world in worlds)
                world.EndChange();
            worlds.Clear();
        }
    }

    // Whether what's at path is one of the game's archives, or a folder with some of them.
    private bool Reads(string path)
    {
        if (IsWithin(root, path))
            return true;
        return IsWithin(path, root) && (ArchiveFormat.IsArchive(path) || Directory.Exists(path)
            && Directory.EnumerateFiles(path, "*", new EnumerationOptions { RecurseSubdirectories = true }).Any(ArchiveFormat.IsArchive));
    }

    private static bool IsWithin(string path, string folder) => path.StartsWith(folder, StringComparison.OrdinalIgnoreCase)
        && (path.Length == folder.Length || path[folder.Length] == Path.DirectorySeparatorChar);

    // Lets its index go, made or being made, and makes none until the change is over: done once its archives are closed.
    private Task Drop()
    {
        Task<WorldIndex>? dropped;
        lock (gate)
        {
            changes++;
            changed ??= new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            dropped = index;
            if (dropped is null)
                return Task.CompletedTask;
            building?.Cancel();
            if (dropped.IsCompletedSuccessfully)
                dropped.Result.Retire();
            index = null;
            progress = new WorldProgress("", null);
        }
        IndexChanged?.Invoke();
        // One still being made is let go of as it ends (Load).
        return dropped.ContinueWith(made => made.IsCompletedSuccessfully ? made.Result.WhenClosed : Task.CompletedTask, TaskScheduler.Default).Unwrap();
    }

    private void EndChange()
    {
        lock (gate)
        {
            if (--changes > 0)
                return;
            changed?.SetResult();
            changed = null;
        }
    }

    /// <summary>Whether it has no index, nor one being made: it was never asked for, or was let go of (<see cref="LetGo"/>).</summary>
    public bool IsIdle
    {
        get
        {
            lock (gate)
                return index is null;
        }
    }

    /// <summary>The game folder.</summary>
    public string Root => root;

    /// <summary>Where the index has got, while it's being made; raised on the thread making it.</summary>
    public event Action<WorldProgress>? ProgressChanged;

    /// <summary>Raised when the index is done (or failed), and when another level or a change to its archives drops it; on any thread.</summary>
    public event Action? IndexChanged;

    /// <summary>The DLC level the world is shown at (GTA V's): the base game unless another was chosen for the folder.</summary>
    public WorldDlcLevel Level
    {
        get
        {
            lock (gate)
                return level;
        }
    }

    /// <summary>The levels the world can be shown at, as the last index made found them; none before.</summary>
    public IReadOnlyList<WorldLevel> Levels
    {
        get
        {
            // The index shown's own as soon as it's ready, before its completion has kept them.
            lock (gate)
                return index is { IsCompletedSuccessfully: true } done ? done.Result.Levels : levels;
        }
    }

    /// <summary>
    /// Shows the world at another DLC level, kept for the folder: the index of the level shown goes (its archives close
    /// once nothing streams from it), and the new level's is made, or read from its cache, in the background.
    /// </summary>
    public void SetLevel(WorldDlcLevel value)
    {
        lock (gate)
        {
            if (value == level)
                return;
            level = value;
            AppSettings.SetString(LevelKey, WorldLevel.Key(value));
            building?.Cancel();
            if (index is { IsCompletedSuccessfully: true } shown)
                shown.Result.Retire();
            index = null;
            progress = new WorldProgress("", null);
        }
        IndexChanged?.Invoke();
        Load();
    }

    // The level chosen for the folder.
    private string LevelKey => $"worldLevels/{Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(root.ToUpperInvariant())))[..16]}";

    /// <summary>Where the index has got.</summary>
    public WorldProgress Progress
    {
        get
        {
            lock (gate)
                return progress;
        }
    }

    private Task<WorldIndex>? index;

    /// <summary>The index, once it's ready: null before, or when it couldn't be made.</summary>
    public WorldIndex? Index => index is { IsCompletedSuccessfully: true } done ? done.Result : null;

    /// <summary>Why the index couldn't be made; null while it's being made, or once it is.</summary>
    public string? Failure => index is { IsFaulted: true } failed ? failed.Exception!.GetBaseException().Message : null;

    /// <summary>Starts making or reading the index, reusing a running build or a current index.</summary>
    public Task<WorldIndex> Load()
    {
        Task<WorldIndex>? made = null;
        WorldIndex? previous = null;
        lock (gate)
        {
            if (index is not null)
            {
                if (!index.IsCompletedSuccessfully || index.Result.IsCurrent)
                    return index;
                previous = index.Result;
                progress = new WorldProgress("", null);
            }
            var cancellation = building = new CancellationTokenSource();
            WorldDlcLevel at = level;
            void Report(WorldProgress value)
            {
                lock (gate)
                {
                    if (index != made)
                        return;
                    progress = value;
                }
                ProgressChanged?.Invoke(value);
            }
            Task ready = changed?.Task ?? Task.CompletedTask;
            made = Task.Run(async () =>
            {
                await ready.WaitAsync(cancellation.Token);
                return Builder(root, keys, at, Report, cancellation.Token);
            }, cancellation.Token);
            index = made;
            made.ContinueWith(done =>
            {
                lock (gate)
                {
                    if (index != done)
                    {
                        // Another level was chosen while this one was made, or its archives are being changed.
                        if (done.IsCompletedSuccessfully)
                            done.Result.Retire();
                        return;
                    }
                    if (done.IsCompletedSuccessfully)
                        levels = done.Result.Levels;
                }
                if (done.IsFaulted)
                    Logger.Error(done.Exception!.GetBaseException(), "Couldn't prepare the world of {Root}", root);
                else if (done.IsCompletedSuccessfully)
                    Logger.Information("Prepared the world of {Root} at {Level}", root, at);
                IndexChanged?.Invoke();
            }, TaskScheduler.Default);
        }
        if (previous is not null)
        {
            previous.Retire();
            IndexChanged?.Invoke();
        }
        return made;
    }

    /// <summary>
    /// What a cache must be made with to be read: HikariHopper's own format (<paramref name="version"/>), and every RPF
    /// of the game as it is.
    /// </summary>
    internal static string Fingerprint(string root, string version) =>
        Fingerprint(root, version, Directory.EnumerateFiles(root, "*", SearchOption.AllDirectories).Where(ArchiveFormat.IsArchive));

    internal static string Fingerprint(string root, string version, IEnumerable<string> archives)
    {
        var input = new StringBuilder(version);
        foreach (string path in archives.Order(StringComparer.OrdinalIgnoreCase))
        {
            var file = new FileInfo(path);
            input.Append('\n').Append(Path.GetRelativePath(root, path).ToUpperInvariant()).Append('|').Append(file.Length).Append('|')
                .Append(file.LastWriteTimeUtc.Ticks);
        }
        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(input.ToString())));
    }

    /// <summary>
    /// Where a game's index is cached: beside the texture tables, which the settings' cache size and deletion cover; by
    /// the game folder, and a name of the game's.
    /// </summary>
    internal static string CachePath(string root, string name) =>
        Path.Combine(AppCache.Folder, Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(root.ToUpperInvariant())))[..16] + $"-{name}.bin");
}

/// <summary>
/// A game's world, made: its maps' placements and their levels of detail, and how its assets are read, its grass
/// expanded and its files found. The streamer's workers read through it one thing at a time, under <see cref="Gate"/>,
/// unless it reads assets on several threads at once (<see cref="LoadsConcurrently"/>).
/// </summary>
internal abstract class WorldIndex(string root, int mapCount, WorldLodGraph lod) : Rendering.World.IPictureModels
{
    /// <summary>The game folder.</summary>
    public string Root { get; } = root;

    /// <summary>Checked when a tab reopens a world that is already in memory.</summary>
    internal virtual bool IsCurrent => true;

    /// <summary>The maps the index read.</summary>
    public int MapCount { get; } = mapCount;

    /// <summary>Their placements and their levels of detail.</summary>
    public WorldLodGraph Lod { get; } = lod;

    /// <summary>Every placement in it: an entity, or one of a batch's instances.</summary>
    public long Placements { get; } = lod.Nodes.Sum(node => (long)Math.Max(1, node.Instances.Count));

    /// <summary>
    /// Works out the timecycle's place for a camera, <paramref name="aspect"/> times as wide as it's high, at
    /// <paramref name="hours"/> into <paramref name="place"/>, from the timecycle's boxes over the world and the
    /// interiors the camera is in or sees; false for a world whose timecycle doesn't change with place.
    /// </summary>
    internal virtual bool PlaceTimecycle(Rendering.OrbitCamera camera, float aspect, float hours, Rendering.TimecyclePlace place) => false;

    /// <summary>Held while the game's archives are read: by whichever streamer reads them, and for finding files.</summary>
    public object Gate { get; } = new();

    // Held by its world while it's the one shown, and by each streamer streaming it; the last to let go closes it.
    private int holds = 1;
    private int retired;
    private readonly TaskCompletionSource closed = new(TaskCreationOptions.RunContinuationsAsynchronously);

    /// <summary>Done once nothing holds it and the game's archives are closed.</summary>
    internal Task WhenClosed => closed.Task;

    /// <summary>Holds the index open for a streamer; false once it's closed.</summary>
    public bool Hold()
    {
        for (int seen = Volatile.Read(ref holds); seen > 0; seen = Volatile.Read(ref holds))
            if (Interlocked.CompareExchange(ref holds, seen + 1, seen) == seen)
                return true;
        return false;
    }

    /// <summary>Its world's hold let go of, once: it isn't the one shown any more.</summary>
    internal void Retire()
    {
        if (Interlocked.Exchange(ref retired, 1) == 0)
            Release();
    }

    /// <summary>Lets go of a hold: the last closes the game's archives (<see cref="Close"/>).</summary>
    public void Release()
    {
        if (Interlocked.Decrement(ref holds) != 0)
            return;
        try
        {
            Close();
        }
        finally
        {
            closed.TrySetResult();
        }
    }

    /// <summary>Closes what the index reads from, once nothing holds it.</summary>
    protected virtual void Close()
    {
    }

    /// <summary>The DLC levels its world can be shown at (GTA V's), newest first; none for a world without them.</summary>
    public virtual IReadOnlyList<WorldLevel> Levels => [];

    /// <summary>
    /// Whether <see cref="LoadAsset"/> can be called from several threads at once, taking <see cref="Gate"/> itself only
    /// while it reads the archives; otherwise it's called under the gate.
    /// </summary>
    public virtual bool LoadsConcurrently => false;

    /// <summary>Its game, whose material families its assets are drawn with, compiled as its world is shown; none for none.</summary>
    public virtual GameModule? Module => null;

    /// <summary>
    /// Reads an asset the LOD graph names and makes it ready for the GPU. Under <see cref="Gate"/>, unless
    /// <see cref="LoadsConcurrently"/>.
    /// </summary>
    /// <exception cref="FileNotFoundException">The game has no such asset.</exception>
    /// <exception cref="NotSupportedException">An asset this can't read.</exception>
    public abstract WorldAsset LoadAsset(WorldAssetKey key);

    // The streamer owns the prepared layout until it gives it to the viewport or drops it.
    public virtual WorldAsset PrepareAsset(WorldAssetKey key) => LoadAsset(key);

    /// <summary>Every object the game's maps can place, by name; none for a game whose objects aren't listed yet.</summary>
    public virtual IReadOnlyList<WorldObject> Objects => [];

    /// <summary>The object a map names by a hash: the mod's open beside the world, or the game's; null for one that isn't listed.</summary>
    public WorldObject? FindObject(uint hash) => Project?.Find(hash) ?? FindGameObject(hash);

    /// <summary>The game's object of a hash, whatever a mod has in its place; null for one that isn't listed.</summary>
    protected WorldObject? FindGameObject(uint hash) => (objectsByHash ??= Objects.ToDictionary(item => item.Hash)).GetValueOrDefault(hash);

    private Dictionary<uint, WorldObject>? objectsByHash;

    /// <summary>What the files of the mod open beside the world are to it; null for none.</summary>
    public ProjectAssets? Project => project;

    bool Rendering.World.IPictureModels.Passing(WorldAssetKey key) => Project?.Has(key) == true;

    private volatile ProjectAssets? project;

    /// <summary>
    /// Reads what a mod's files are to this world, each with the name the game knows it by; null for a game whose world
    /// only shows its own. On any thread: <see cref="UseProject"/> then has them.
    /// </summary>
    public virtual ProjectAssets? ReadProject(IReadOnlyList<(string Name, ProjectFile File)> files) => null;

    /// <summary>
    /// Has a mod's files beside the game's, in the place of those of the same name, or none. Which of the assets read
    /// before are others now: they're to be read again.
    /// </summary>
    public Func<WorldAssetKey, bool> UseProject(ProjectAssets? assets)
    {
        ProjectAssets? before = project;
        project = assets;
        return key => Differs(key, before, assets);
    }

    /// <summary>Whether an asset is made of other files with a mod's files than with another's, or none.</summary>
    protected virtual bool Differs(WorldAssetKey key, ProjectAssets? before, ProjectAssets? after) => false;

    /// <summary>
    /// Has an interior that a map of the user's places in the world, until <see cref="CloseInterior"/>: what's in it,
    /// each a placement of <paramref name="map"/> numbered from <paramref name="next"/> on. None of one that isn't the
    /// mod's open beside the world.
    /// </summary>
    public virtual IReadOnlyList<WorldLodNode> OpenInterior(MapInterior interior, uint map, ref int next) => [];

    /// <summary>
    /// Has a batch of a map's grass in the world, as its fields now are, until <see cref="CloseGrass"/>: the placement of
    /// it, whose plants are read from the map's file when it's wanted. None where there's nothing to draw it with.
    /// </summary>
    public virtual WorldLodNode? OpenGrass(byte[] map, MapPart batch, WorldEntityId id) => null;

    /// <summary>Takes a batch of grass of a map of the user's out of the world.</summary>
    public virtual void CloseGrass(WorldEntityId id)
    {
    }

    /// <summary>Takes an interior a map of the user's placed out of the world.</summary>
    public virtual void CloseInterior(MapInterior interior)
    {
    }

    /// <summary>
    /// The file of one of its maps, as the world has it, by the number its placements know it by
    /// (<see cref="WorldEntityId.Map"/>); null when it has none of its own.
    /// </summary>
    public virtual byte[]? ReadMap(uint map) => null;

    /// <summary>The number of its map of a name; null when it has none.</summary>
    public virtual uint? FindMap(string name) => null;

    /// <summary>
    /// The map the world has in the place of one of the game's an update put another in the place of; the map itself for
    /// the others.
    /// </summary>
    public virtual uint InPlaceOf(uint map) => map;

    /// <summary>Those objects in folders, by what they're for or where they're from; none for a game whose objects aren't listed.</summary>
    public virtual IReadOnlyList<WorldObjectFolder> ObjectFolders => [];

    /// <summary>
    /// How large one of its objects is, as <see cref="WorldObjectFilter.SizeOf"/> has it, and what it has, as far as that's
    /// known without reading its model.
    /// </summary>
    public virtual (int Size, ObjectTraits Traits) TraitsOf(WorldObject item) =>
        // About its longest side, of the sphere around it.
        (WorldObjectFilter.SizeOf(item.Radius * 1.5f), (KindOf(item.Asset) == ObjectModelKind.Fragment ? ObjectTraits.Breaks : 0) | (item.TimeFlags != WorldTimeFlags.AllHours ? ObjectTraits.Hours : 0));

    /// <summary>What the index was made from (<see cref="GameWorld.Fingerprint(string, string)"/>), for what else is kept of it; empty for none.</summary>
    public virtual string Fingerprint => "";

    /// <summary>Reads an asset as a model of its own, for its picture (<see cref="Rendering.World.ObjectPictures"/>). On any thread.</summary>
    /// <exception cref="FileNotFoundException">The game has no such asset.</exception>
    /// <exception cref="NotSupportedException">An asset this can't read, or a game whose objects aren't listed yet.</exception>
    public virtual Rendering.DrawableScene LoadScene(WorldAssetKey key) => throw new NotSupportedException($"No model of {key}.");

    /// <summary>The tints an asset's model has, read from its files; none for a game whose maps don't say one. On any thread.</summary>
    /// <exception cref="FileNotFoundException">The game has no such asset.</exception>
    public virtual ObjectTints Tints(WorldAssetKey key) => ObjectTints.None;

    /// <summary>What kind of file an object's model is in; null for a game that doesn't say.</summary>
    public virtual ObjectModelKind? KindOf(WorldAssetKey key) => null;

    /// <summary>What expands grass batches, for a streamer's worker; null for a game whose grass isn't drawn yet.</summary>
    public abstract Func<WorldLodNode, CancellationToken, WorldLodNode>? CreateGrass();

    /// <summary>Where an asset or map is among the game's files; null when it isn't found. Under <see cref="Gate"/>.</summary>
    public abstract WorldFile? Locate(uint hash, byte extension);

    /// <summary>The names and file links for a picked placement. The default uses RAGE dictionaries and maps.</summary>
    public virtual (string Name, string Source, WorldFile? Model, WorldFile? Map) PlacementFiles(WorldAssetKey asset, uint mapHash)
    {
        WorldFile? model = Locate(asset.Hash, asset.Extension);
        WorldFile? map = Locate(mapHash, 73);
        string name = asset.Member != 0 ? NameOf(asset.Member) : model?.Title ?? NameOf(asset.Hash);
        return (name, map?.Name ?? $"{NameOf(mapHash)}.ymap", model, map);
    }

    /// <summary>A name the game is known to use for a hash, or the hash itself as the explorer writes it.</summary>
    public abstract string NameOf(uint hash);

    /// <summary>The ambient scales, natural and artificial, of a placement inside an interior; null for one outside, or a game without them.</summary>
    public virtual System.Numerics.Vector2? AmbientOf(WorldLodNode node) => null;

    /// <summary>
    /// A placement's ambient scales, natural and artificial, at <paramref name="hours"/>: whole unless the game sets
    /// them. With <paramref name="own"/>, a map open to change has these for it (<see cref="ObjectValues"/>).
    /// </summary>
    public virtual System.Numerics.Vector2 AmbientScaleOf(WorldLodNode node, float hours, (byte Natural, byte Artificial)? own = null) => System.Numerics.Vector2.One;

    /// <summary>Whether a placement is an object that can move, not part of the map that stays where it is: some lights cast shadows of only one of them.</summary>
    public virtual bool IsMovable(WorldLodNode node) => false;

    /// <summary>
    /// What a placement is in its map, as the right-click menu says it (after the map's name), for one that isn't simply
    /// one of the map's entities (a GTA V interior's); null for those that are.
    /// </summary>
    public virtual string? PlacementDetail(WorldLodNode node) => null;

    /// <summary>The weathers its world can be shown in, in the game's order; none for a game that shows it in one.</summary>
    public virtual IReadOnlyList<WorldWeather> Weathers => [];

    /// <summary>The one of them it's shown in to begin with.</summary>
    public virtual WorldWeather? Weather => null;

    /// <summary>
    /// The game's maps that aren't there at an hour (0 through 23) and in a weather, by its name in the game's files (null
    /// for the one the world starts in): those it loads by itself only at other hours or in other weathers, and those of
    /// the groups that aren't shown (<see cref="MapGroups"/>).
    /// </summary>
    public virtual IReadOnlySet<uint> ClosedMaps(int hour, string? weather) => FrozenSet<uint>.Empty;

    /// <summary>The game's maps that are left out until they're asked for, in the groups they're asked for by.</summary>
    public virtual IReadOnlyList<WorldMapGroup> MapGroups => [];

    /// <summary>The groups shown, by what they're called in the settings; another set each time they change.</summary>
    public IReadOnlySet<string> ShownMaps { get; private set; } = FrozenSet<string>.Empty;

    /// <summary>Shows these of <see cref="MapGroups"/>, and no other.</summary>
    public void ShowMaps(IEnumerable<string> groups)
    {
        FrozenSet<string> shown = groups.ToFrozenSet();
        if (ShownMaps.SetEquals(shown))
            return;
        ShownMaps = shown;
        MapsShown();
    }

    /// <summary>Other groups of maps are shown.</summary>
    protected virtual void MapsShown()
    {
    }

    /// <summary>
    /// What the game draws around its world (its sky, and what it draws over it), which starts reading it from the game's
    /// files: one for each streaming of the world.
    /// </summary>
    public abstract Rendering.World.WorldEnvironment CreateEnvironment();

    /// <summary>Whether a placement is inside an interior.</summary>
    public virtual bool IsInInterior(WorldLodNode node) => false;
}

/// <summary>Some of a game's maps, shown or left out together.</summary>
/// <param name="Id">What the settings call it.</param>
/// <param name="Name">What it shows, as the Inspector says it.</param>
internal sealed record WorldMapGroup(string Id, string Name, string Tip);

/// <summary>Where a world's index has got: its stage, as the loading screen says it, and how far, 0 to 1, when that's known.</summary>
internal sealed partial record WorldProgress(string Stage, double? Fraction)
{
    [GeneratedRegex(@"^Discovering maps (\d+)/(\d+)")]
    private static partial Regex Discovering();

    /// <summary>The game's report while it reads the maps ("Discovering maps 640/7303 · …"), as a stage and how far.</summary>
    public static WorldProgress From(string message)
    {
        if (Discovering().Match(message) is { Success: true } match
            && int.TryParse(match.Groups[1].Value, CultureInfo.InvariantCulture, out int done)
            && int.TryParse(match.Groups[2].Value, CultureInfo.InvariantCulture, out int total) && total > 0)
            return new WorldProgress("Reading the maps", Math.Clamp(done / (double)total, 0, 1));
        return new WorldProgress("Reading the maps", null);
    }
}
