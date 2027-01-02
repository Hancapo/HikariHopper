using System.Numerics;
using System.Security.Cryptography;
using HikariHopper.Rendering.World;

namespace HikariHopper.Core;

/// <summary>An object the user placed in one of their maps: which, and where it stands now.</summary>
internal sealed class PlacedObject
{
    internal PlacedObject(WorldObject item, WorldLodNode node, Matrix4x4 transform) => (Item, Node, Transform) = (item, node, transform);

    public WorldObject Item { get; internal set; }

    /// <summary>What the world draws it as: the game's own placement of it, for an object of one of its maps.</summary>
    public WorldLodNode Node { get; internal set; }

    /// <summary>The map it's in; null for one taken out of it, or not placed yet.</summary>
    public EditedMap? Map { get; internal set; }

    /// <summary>What its map's file has of it; null for one placed since.</summary>
    public MapEntity? Entity { get; internal init; }

    /// <summary>Where its map's file has it.</summary>
    public Matrix4x4 Original { get; internal set; }

    /// <summary>Whether it stands somewhere its map's file doesn't have it.</summary>
    public bool Moved => Entity is not null && Transform != Original;

    /// <summary>How far it's seen from, and what else its map says of it.</summary>
    public ObjectValues Values { get; internal set; }

    /// <summary>Those its map's file has.</summary>
    public ObjectValues OriginalValues { get; internal set; }

    /// <summary>Whether its map's file has it otherwise than it is.</summary>
    public bool Changed => Moved || Entity is not null && Values != OriginalValues;

    /// <summary>Whether there's something to draw it with: neither the game nor the mod open has an object only its map knows.</summary>
    public bool Known { get; internal set; } = true;

    /// <summary>Where it stands, turned and scaled as it is.</summary>
    public Matrix4x4 Transform { get; internal set; }

    /// <summary>Its bounding sphere where it stands.</summary>
    public (Vector3 Center, float Radius) Sphere
    {
        get
        {
            float scale = MathF.Sqrt(MathF.Max(MathF.Max(Row(1).LengthSquared(), Row(2).LengthSquared()), Row(3).LengthSquared()));
            return (Vector3.Transform(Item.Center, Transform), Item.Radius * scale);
        }
    }

    /// <summary>How it's turned.</summary>
    public Quaternion Rotation => Quaternion.Normalize(Quaternion.CreateFromRotationMatrix(new Matrix4x4(
        Unit(1).X, Unit(1).Y, Unit(1).Z, 0, Unit(2).X, Unit(2).Y, Unit(2).Z, 0, Unit(3).X, Unit(3).Y, Unit(3).Z, 0, 0, 0, 0, 1)));

    /// <summary>Its scale: one for X and Y together and one for Z, as the maps keep it.</summary>
    public (float XY, float Z) Scale => (Row(1).Length(), Row(3).Length());

    /// <summary>
    /// A transform as the game would have the object stand: some it keeps at their own size
    /// (<see cref="WorldObject.FixedSize"/>).
    /// </summary>
    public Matrix4x4 Allowed(Matrix4x4 to)
    {
        if (!Item.FixedSize)
            return to;
        var turned = new PlacedObject(Item, Node, to);
        return Matrix4x4.CreateFromQuaternion(turned.Rotation) * Matrix4x4.CreateTranslation(to.Translation);
    }

    private Vector3 Row(int row) => row switch
    {
        1 => new(Transform.M11, Transform.M12, Transform.M13),
        2 => new(Transform.M21, Transform.M22, Transform.M23),
        _ => new(Transform.M31, Transform.M32, Transform.M33),
    };

    private Vector3 Unit(int row) => Row(row) is var axis && axis.LengthSquared() > 0 ? Vector3.Normalize(axis) : default;
}

/// <summary>A map of the user's: its name, the objects placed in it, and whether they're saved.</summary>
internal sealed class EditedMap
{
    internal EditedMap(string name) => Name = name;

    /// <summary>Its name, its file's without the extension.</summary>
    public string Name { get; internal set; }

    /// <summary>Its objects, in the order they were placed.</summary>
    public IReadOnlyList<PlacedObject> Objects => objects;

    internal readonly List<PlacedObject> objects = [];

    /// <summary>Whether it has something its file doesn't.</summary>
    public bool Changed { get; internal set; }

    /// <summary>The file it was last saved to, or opened from; null for one of the game's or a new one, until it's saved.</summary>
    public string? File { get; internal set; }

    /// <summary>What it was opened from, as it was then; null for a new one.</summary>
    public byte[]? Data { get; internal init; }

    /// <summary>Whether it was opened from a file of the user's: one of the game's isn't, nor a new one, once saved either.</summary>
    public bool FromFile { get; internal init; }

    /// <summary>Whether it's kept out of the world for now, as if it weren't open; changing it shows it.</summary>
    public bool Hidden { get; internal set; }

    /// <summary>The number the world's placements of it have (<see cref="WorldEntityId.Map"/>), for one of the game's.</summary>
    public uint? Game { get; internal init; }

    /// <summary>How many objects the world's own of it has, those that can't be edited included: a file's is shown in their place.</summary>
    internal int Entities { get; init; }

    /// <summary>What it has in it besides its objects, each kind's together.</summary>
    public IReadOnlyList<MapPart> Parts => parts;

    internal readonly List<MapPart> parts = [];

    /// <summary>Those of its file taken out of it.</summary>
    public IReadOnlyCollection<MapPart> RemovedParts => removedParts;

    internal readonly HashSet<MapPart> removedParts = [];

    /// <summary>
    /// The interiors it places, for the world to have them as it does: a file's, or those of one of the game's that has
    /// them otherwise than the game.
    /// </summary>
    public IEnumerable<MapInterior> Interiors => Inside ? parts.Select(part => part.Interior).OfType<MapInterior>() : [];

    // Whether the interiors are its own to show, and not the game's.
    internal bool Inside => File is not null || removedParts.Any(part => part.Interior is not null) || parts.Any(part => part is { Interior: not null, Changed: true });

    // Whether its grass is its own to show, and not the game's.
    internal bool Planted => File is not null || removedParts.Any(part => part.Content == MapContent.GrassBatches) || parts.Any(part => part is { Content: MapContent.GrassBatches, Changed: true });

    /// <summary>Where something in it is; null when it isn't known.</summary>
    public MapBox? BoxOf(MapPart part) => part.Interior is not { } interior ? part.Box
        : interiorBoxes.TryGetValue(interior, out MapBox box) ? box : MapBox.Around(interior.Position, 5);

    /// <summary>What those opened (<see cref="MapEdits.Furnish"/>) are within.</summary>
    public IReadOnlyDictionary<MapInterior, MapBox> InteriorBoxes => interiorBoxes;

    internal readonly Dictionary<MapInterior, MapBox> interiorBoxes = new(ReferenceEqualityComparer.Instance);

    /// <summary>What it says of itself, when that was changed; null while it's as its file has it.</summary>
    public MapValues? Values { get; internal set; }

    /// <summary>The map with the low-detail models of its entities, by its name's hash; 0 for none.</summary>
    public uint Parent => Values?.Parent ?? parent;

    internal uint parent;

    /// <summary>Whether its name isn't the one its file was opened with.</summary>
    public bool Renamed { get; internal set; }

    /// <summary>
    /// Whether other maps know its objects by their places in it, as they do a map's of low-detail models: none can be
    /// taken out, or they'd know the wrong ones.
    /// </summary>
    public bool KeepsOrder { get; internal init; }

    /// <summary>The objects of its file taken out of it.</summary>
    public IReadOnlyCollection<PlacedObject> Removed => removed;

    internal readonly HashSet<PlacedObject> removed = new(ReferenceEqualityComparer.Instance);

    /// <summary>For its low-detail models, by their places in it: how many of the objects they stand in for were taken away.</summary>
    public IReadOnlyDictionary<int, int> ChildrenGone => childrenGone;

    internal readonly Dictionary<int, int> childrenGone = [];

    /// <summary>
    /// Whether all a low-detail model stands in for was taken away: it's out of sight then too. The game shows one that
    /// stands in for nothing up close as well.
    /// </summary>
    public bool StandsForNothing(MapEntity entity) => entity.Children > 0 && childrenGone.GetValueOrDefault(entity.Index) >= entity.Children;
}

/// <summary>Where a file of the game's is saved in a project: as <paramref name="File"/>; or why it can't be.</summary>
internal sealed record ProjectCopy(Project Project, ProjectFile Source, string File, string? Problem);

/// <summary>A file changed in a tab of its own and not saved: the project's, or one of the game's, of which saving puts a copy in the project.</summary>
internal sealed record UnsavedProjectFile(ProjectFile File, bool FromGame, Func<Task<bool>> Save, Action Show);

/// <summary>
/// The maps the user makes in a game's world, or opens to change: the objects in each, kept for as long as the app runs whichever
/// tab shows the world, and what was done to them, to undo. One for each installation (<see cref="For"/>). For the UI
/// thread; <see cref="Changed"/> tells whatever shows them.
/// </summary>
internal sealed class MapEdits
{
    /// <summary>What a map without a name of its own is called.</summary>
    internal const string DefaultName = "new_map";

    // Looked through as files are saved too, on other threads.
    private static readonly System.Collections.Concurrent.ConcurrentDictionary<string, MapEdits> Shared = new(StringComparer.OrdinalIgnoreCase);

    internal MapEdits(GameEditionInfo edition)
    {
        Edition = edition;
        newFlags = edition.Game.Module.MapFormat(edition)?.NewFlags ?? 0;
    }

    private readonly uint newFlags;

    /// <summary>The edition of the game they're for, whose maps they're saved as.</summary>
    public GameEditionInfo Edition { get; }

    /// <summary>What the last save did, or what stopped it; empty once something changes.</summary>
    public string Note { get; private set; } = "";

    /// <summary>Whether <see cref="Note"/> says what stopped the last save.</summary>
    public bool Failed { get; private set; }

    /// <summary>Every installation's.</summary>
    public static IEnumerable<MapEdits> All => Shared.Values;

    private readonly List<EditedMap> maps = [];

    // Its placements' own maps, as the world tells one map's entities from another's: no game map has this number, and
    // each object placed has the next index in it.
    private const uint Map = 0xFFFFFFF0;
    private int next;

    private EditedMap? current;

    // Every open map's objects, by the placements they're drawn as.
    private readonly Dictionary<WorldEntityId, PlacedObject> byNode = [];

    /// <summary>The maps of the installation of <paramref name="edition"/> at <paramref name="root"/>, the same ones each time.</summary>
    public static MapEdits For(string root, GameEditionInfo edition)
    {
        string key = Path.TrimEndingDirectorySeparator(Path.GetFullPath(root));
        if (!Shared.TryGetValue(key, out MapEdits? edits))
            Shared[key] = edits = new MapEdits(edition) { Root = key };
        return edits;
    }

    /// <summary>The installation's folder; empty for maps of none.</summary>
    public string Root { get; private init; } = "";

    /// <summary>
    /// Where saving a texture dictionary or a model of a game's goes while a project for that game is open: to a copy in
    /// the project, never into the game's files. Null for any other file, which is saved where it is.
    /// </summary>
    public static ProjectCopy? CopyOf(string source) => All.Select(edits => edits.CopyFor(source)).FirstOrDefault(copy => copy is not null);

    /// <summary>As <see cref="CopyOf"/>, for this installation and its project.</summary>
    public ProjectCopy? CopyFor(string source)
    {
        if (Project is not { } project || Root.Length == 0 || !source.StartsWith(Root + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase) || project.Has(source))
            return null;
        ProjectFileKind known = Edition.Game.Module.MapFormat(Edition)?.KindOf(Path.GetExtension(source).ToLowerInvariant()) ?? ProjectFileKind.Other;
        if (known is not (ProjectFileKind.Textures or ProjectFileKind.Drawable or ProjectFileKind.DrawableDictionary or ProjectFileKind.Fragment))
            return null;
        string name = ProjectFile.LeafOf(source), file = Path.Combine(project.FolderOf(known), name);
        bool taken = File.Exists(file) || project.Files.Any(own => own.Kind == known && string.Equals(project.MapName(own), Path.GetFileNameWithoutExtension(name), StringComparison.OrdinalIgnoreCase));
        return new ProjectCopy(project, new ProjectFile(source, known), file, taken ? $"{project.Name} already has one of that name" : null);
    }

    /// <summary>
    /// Writes a texture dictionary or a model where it's saved. In a project it's made for the edition of the file it takes
    /// the place of, or of the project for a new one: a copy of the game's can be from the other.
    /// </summary>
    /// <exception cref="IOException">It can't be written.</exception>
    public static void WriteFile(string path, byte[] data)
    {
        if (All.FirstOrDefault(edits => edits.Project?.Has(path) == true) is { Project: { } project } edits && edits.Edition.Game.Module.MapFormat(edits.Edition) is { } format
            && format.Converts(Path.GetExtension(path).ToLowerInvariant())
            && ((File.Exists(path) ? format.EditionOf(path) : null) ?? project.EditionIn(edits.Edition)) is var edition)
            data = format.Convert(Path.GetFileName(path), data, edition) ?? data;
        CommonFury.IO.AtomicFile.Write(path, data);
    }

    /// <summary>The project's files changed in tabs of their own and not saved, and the game's it's to have a copy of.</summary>
    public IReadOnlyList<UnsavedProjectFile> Files { get; private set; } = [];

    /// <summary>Says which files have changes not saved now.</summary>
    public void SetFiles(IReadOnlyList<UnsavedProjectFile> files)
    {
        bool same = files.Select(file => file.File.Path).SequenceEqual(Files.Select(file => file.File.Path), StringComparer.OrdinalIgnoreCase);
        Files = files;
        if (!same)
            Tell();
    }

    /// <summary>The maps open, in the order they were made.</summary>
    public IReadOnlyList<EditedMap> Maps => maps;

    /// <summary>The mod's folder open, whose maps are among these; none for maps open on their own.</summary>
    public Project? Project
    {
        get => project;
        set
        {
            if (ReferenceEquals(project, value))
                return;
            project?.Dispose();
            project = value;
            Tell();
        }
    }

    private Project? project;

    /// <summary>The project's files are others than they were.</summary>
    public void ProjectRead() => Tell();

    /// <summary>Keeps a map out of the world, or has it back in: its file isn't changed by it.</summary>
    public void Hide(EditedMap map, bool hidden)
    {
        if (map.Hidden == hidden)
            return;
        map.Hidden = hidden;
        Revision++;
        Tell();
    }

    /// <summary>The map objects are placed in; the last one made, unless another is picked. Null with none.</summary>
    public EditedMap? Current
    {
        get => current;
        set
        {
            if (ReferenceEquals(current, value) || value is not null && !maps.Contains(value))
                return;
            current = value;
            Tell();
        }
    }

    /// <summary>A map or an object in one is another than it was.</summary>
    public event Action? Changed;

    private int together;
    private bool untold;

    /// <summary>Makes several changes as one: <see cref="Changed"/> is raised once, after the last.</summary>
    public void Together(Action changes)
    {
        together++;
        try
        {
            changes();
        }
        finally
        {
            if (--together == 0 && untold)
            {
                untold = false;
                Changed?.Invoke();
            }
        }
    }

    private void Tell()
    {
        if (together > 0)
            untold = true;
        else
            Changed?.Invoke();
    }

    /// <summary>Goes up as an object is placed, moved or taken away, or a map closed: what the world draws of them.</summary>
    public long Revision { get; private set; }

    /// <summary>How many maps have something not saved.</summary>
    public int Unsaved => maps.Count(map => map.Changed);

    /// <summary>A new, empty map, objects placed in it from now: called <paramref name="name"/>, or that and a number if there's one.</summary>
    public EditedMap New(string name = DefaultName)
    {
        string own = name;
        for (int number = 2; maps.Any(map => map.Name == own) || HasFile(own, null); number++)
            own = $"{name}_{number}";
        var made = new EditedMap(own);
        maps.Add(made);
        current = made;
        Tell();
        return made;
    }

    /// <summary>
    /// What's wrong with a name for a map, as it's said under the field; null when it can have it. The game finds a map
    /// by its name in lower case, letters, digits and underscores.
    /// </summary>
    public string? NameProblem(EditedMap map, string name)
    {
        if (name.Length == 0)
            return "A map needs a name";
        if (name.Length > 60)
            return "The name is too long";
        if (name.Any(letter => letter is not (>= 'a' and <= 'z' or >= '0' and <= '9' or '_')))
            return "Use a to z, 0 to 9 and _ only";
        if (maps.Any(other => other != map && other.Name == name) || HasFile(name, map.File))
            return "Another map has this name";
        return name != map.Name && maps.Any(other => other != map && other.Parent == HashOf(map.Name)) ? "Other maps have it as their parent" : null;
    }

    // The names typed for maps and dictionaries nothing else knows of.
    private readonly Dictionary<uint, string> typedNames = [];

    /// <summary>What a map or dictionary is known by in a file: its name, or a hash in hexadecimal after 0x.</summary>
    public uint HashOf(string name)
    {
        if (name.StartsWith("0x", StringComparison.OrdinalIgnoreCase) && uint.TryParse(name[2..], System.Globalization.NumberStyles.AllowHexSpecifier, null, out uint number))
            return number;
        name = name.ToLowerInvariant();
        uint hash = CommonFury.Hashing.Jenkins.Hash(name);
        typedNames[hash] = name;
        return hash;
    }

    /// <summary>The name of a map or dictionary: of one open or in the project, as it was typed, or as the world knows it.</summary>
    public string NameOf(uint hash, WorldIndex? index) =>
        typedNames.GetValueOrDefault(hash)
        ?? maps.Select(map => map.Name).Concat(project?.Files.Select(file => file.Name.ToLowerInvariant()) ?? []).FirstOrDefault(name => CommonFury.Hashing.Jenkins.Hash(name) == hash)
        ?? index?.NameOf(hash) ?? $"0x{hash:X8}";

    // What the names in the maps' parts are, as the world open last has them.
    private readonly Dictionary<uint, string> partNames = [];
    private WorldIndex? world;

    /// <summary>What a part of a map is called: the object or the interior it's of.</summary>
    public string NameOf(MapPart part)
    {
        uint hash = part.Named(part.Values);
        if (hash == 0)
            return part.Title;
        if (!partNames.TryGetValue(hash, out string? name))
            partNames[hash] = name = world?.FindObject(hash)?.Name ?? NameOf(hash, world);
        return name;
    }

    /// <summary>Changes what's in the fields of a part of a map, to save.</summary>
    public void Set(EditedMap map, MapPart part, IReadOnlyList<object> values)
    {
        if (MapPart.Same(values, part.Values))
            return;
        part.Values = values;
        map.Hidden = false;
        map.Changed = true;
        Touch();
    }

    /// <summary>What keeps a part from being taken out of its map, as it's said; null when it can be.</summary>
    public string? KeptBecause(EditedMap map, MapPart part) => part.Kept is { } why ? $"{NameOf(part)} can't be deleted: {why}"
        : part.Interior is not null && map.KeepsOrder ? $"Nothing can be deleted from {map.Name}: other maps count on its order" : null;

    /// <summary>Takes a part out of its map; where it was among them.</summary>
    public int Remove(EditedMap map, MapPart part)
    {
        int at = map.parts.IndexOf(part);
        if (at < 0)
            return at;
        map.parts.RemoveAt(at);
        map.removedParts.Add(part);
        map.Hidden = false;
        map.Changed = true;
        Touch();
        return at;
    }

    /// <summary>Has a part taken out of a map back where it was.</summary>
    public void Add(EditedMap map, MapPart part, int at)
    {
        if (!map.removedParts.Remove(part))
            return;
        map.parts.Insert(Math.Clamp(at, 0, map.parts.Count), part);
        map.Hidden = false;
        map.Changed = true;
        Touch();
    }

    /// <summary>Changes what a map says of itself, to save; null has it as its file does.</summary>
    public void Set(EditedMap map, MapValues? values)
    {
        if (values is null ? map.Values is null : map.Values?.Same(values) == true)
            return;
        map.Values = values;
        map.Changed = true;
        Touch();
    }

    // Whether the project has a map's file of a name, other than one's own.
    private bool HasFile(string name, string? but) => project?.Files.Any(file => file.Kind == ProjectFileKind.Map
        && project.MapName(file) == name && !string.Equals(file.Path, but, StringComparison.OrdinalIgnoreCase)) == true;

    /// <summary>
    /// Renames a map; saved next, it's in a file of its new name. Whether it could: one of the game's keeps the name it
    /// knows it by. With <paramref name="fileToo"/>, one saved in the project has its file there renamed: left as it
    /// was, it would be another map of it.
    /// </summary>
    public bool Rename(EditedMap map, string name, bool fileToo = false)
    {
        if (map.Name == name)
            return true;
        if (map.Game is not null || NameProblem(map, name) is not null)
            return false;
        string? renamed = null;
        if (fileToo && project?.Has(map.File) == true && File.Exists(map.File))
        {
            renamed = Path.Combine(Path.GetDirectoryName(map.File)!, name + Path.GetExtension(map.File));
            try
            {
                File.Move(map.File, renamed);
            }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException)
            {
                Say($"Couldn't rename {map.Name}: {error.Message}", failed: true);
                return false;
            }
        }
        map.Name = name;
        map.File = renamed;
        // Its file has its name in it too.
        map.Renamed = map.Data is not null;
        if (renamed is not null && !map.Renamed)
        {
            Tell();
            return true;
        }
        map.Changed = map.Changed || map.Renamed || map.Objects.Count > 0;
        Tell();
        return true;
    }

    /// <summary>Closes a map: its objects leave the world. Its file stays.</summary>
    public void Close(EditedMap map)
    {
        if (!maps.Remove(map))
            return;
        foreach (PlacedObject placed in map.objects)
            byNode.Remove(placed.Node.Id);
        if (ReferenceEquals(current, map))
            current = maps.LastOrDefault();
        Touch();
    }

    /// <summary>An object ready to be placed, in no map yet, at a transform.</summary>
    public PlacedObject Make(WorldObject item, Matrix4x4 at) => Make(item, at, new ObjectValues(item.Distance) { Flags = newFlags, Guid = NewGuid() });

    private PlacedObject Make(WorldObject item, Matrix4x4 at, ObjectValues values) => new(item, NodeOf(item, at, values), at) { Values = values };

    // One no other object of a map is likely to have.
    private static uint NewGuid() => BitConverter.ToUInt32(RandomNumberGenerator.GetBytes(4));

    /// <summary>Another object like one, where it stands, in no map yet: on its own, whatever the first and others stand in for.</summary>
    public PlacedObject Copy(PlacedObject placed)
    {
        ObjectValues values = placed.Values with { Guid = NewGuid(), ChildDistance = 0 };
        return new(placed.Item, NodeOf(placed.Item, placed.Transform, values), placed.Transform) { Values = values, Known = placed.Known };
    }

    /// <summary>Puts an object in a map, last or where it was.</summary>
    public void Add(EditedMap map, PlacedObject placed, int at = int.MaxValue)
    {
        map.Hidden = false;
        map.objects.Insert(Math.Clamp(at, 0, map.objects.Count), placed);
        placed.Map = map;
        byNode[placed.Node.Id] = placed;
        map.Changed = true;
        if (map.removed.Remove(placed))
            Counted(map, placed, -1);
        Touch();
    }

    /// <summary>
    /// What keeps an object from being taken out of its map, as it's said; null when it can be. One another map's
    /// low-detail model stands in for needs that map open too (<see cref="ParentMap"/>), for its count.
    /// </summary>
    public string? KeptBecause(PlacedObject placed)
    {
        if (placed.Entity is not { } entity)
            return null;
        if (entity.Children > 0)
            return $"{placed.Item.Name} can't be deleted: it's what {entity.Children} other {(entity.Children == 1 ? "object looks" : "objects look")} like from afar";
        return placed.Map?.KeepsOrder == true ? $"Nothing can be deleted from {placed.Map.Name}: other maps count on its order" : null;
    }

    /// <summary>The other map whose low-detail model stands in for an object from afar, by its name's hash; null for none.</summary>
    public static uint? ParentMap(PlacedObject placed) => placed.Entity?.Parent is var (map, _) && map != 0 ? map : null;

    // The low-detail model that stands in for an object of a map, in it or in another that's open, counts it no more; or again.
    private void Counted(EditedMap of, PlacedObject placed, int gone)
    {
        if (placed.Entity?.Parent is not var (hash, index) || (hash == 0 ? of : maps.FirstOrDefault(open => open.Game == hash)) is not { } map)
            return;
        int now = map.childrenGone.GetValueOrDefault(index) + gone;
        if (now > 0)
            map.childrenGone[index] = now;
        else
            map.childrenGone.Remove(index);
        map.Changed = true;
    }

    /// <summary>
    /// Opens a map: one of the game's, whose objects are the placements the world has of it
    /// (<paramref name="game"/>, by its number), or a <paramref name="file"/>'s, whose objects are drawn in their place.
    /// Its low-detail models aren't among the objects listed: <paramref name="before"/>, what the game's own of it has,
    /// says what they are.
    /// </summary>
    public EditedMap Open(string name, byte[] data, MapContents contents, WorldIndex index, uint? game, string? file, MapContents? before = null)
    {
        // What the world has of a map of this name: the game's own, or what a file's stands in for.
        uint hash = game ?? 0;
        var own = new Dictionary<int, WorldLodNode>();
        MapContents? here = file is null ? contents : before;
        if (game is not null && here is not null)
            foreach (WorldLodNode node in index.Lod.OfMap(hash))
                if (node.Id.Index < here.Count && node.Instances.Count == 0)
                    own[node.Id.Index] = node;
        var unlisted = new Dictionary<uint, WorldObject>();
        if (file is not null)
        {
            foreach (MapEntity entity in before?.Entities ?? [])
                if (index.FindObject(entity.Hash) is null && own.TryGetValue(entity.Index, out WorldLodNode? node))
                    unlisted.TryAdd(entity.Hash, Unlisted(entity.Hash, node, index.NameOf));
            own.Clear();
        }
        var map = new EditedMap(name)
        {
            Data = data,
            Game = game,
            File = file,
            FromFile = file is not null,
            Entities = Math.Max(contents.Count, here?.Count ?? 0),
            KeepsOrder = game is not null && index.Lod.StandsIn(hash),
            // The world has those of the game's own.
            parent = contents.Parent,
        };
        map.parts.AddRange(contents.Parts);
        partNames.Clear();
        world = index;
        foreach (MapEntity entity in contents.Entities)
        {
            WorldObject? known = index.FindObject(entity.Hash) ?? unlisted.GetValueOrDefault(entity.Hash);
            own.TryGetValue(entity.Index, out WorldLodNode? node);
            if (node is null && file is null)
                continue;
            Matrix4x4 at = node?.Transform ?? entity.Transform;
            WorldObject item = known ?? Unlisted(entity.Hash, node, index.NameOf);
            ObjectValues values = entity.Values(node?.Distance ?? (entity.Distance > 0 ? entity.Distance : item.Distance));
            var placed = new PlacedObject(item, node ?? NodeOf(item, at, values, entity), at)
            {
                Entity = entity, Original = at, Values = values, OriginalValues = values, Known = known is not null || node is not null, Map = map,
            };
            map.objects.Add(placed);
            byNode[placed.Node.Id] = placed;
        }
        // What its low-detail models stood in for that's gone already.
        foreach (PlacedObject gone in maps.SelectMany(open => open.removed))
            if (game is not null && ParentMap(gone) == game)
            {
                int stood = gone.Entity!.Parent!.Value.Index;
                map.childrenGone[stood] = map.childrenGone.GetValueOrDefault(stood) + 1;
                map.Changed = true;
            }
        maps.Add(map);
        current = map;
        Touch();
        return map;
    }

    // An object no list has: one of the models the game's tools made for the distance, or a mod's.
    private static WorldObject Unlisted(uint hash, WorldLodNode? node, Func<uint, string> nameOf)
    {
        if (node is null || !Matrix4x4.Invert(node.Transform, out Matrix4x4 back))
            return new WorldObject(hash, nameOf(hash), default, 1);
        float scale = new Vector3(node.Transform.M11, node.Transform.M12, node.Transform.M13).Length();
        return new WorldObject(hash, nameOf(hash), node.Asset, scale > 0 ? node.Radius / scale : node.Radius)
        {
            Center = Vector3.Transform(node.Center, back),
            Distance = node.Distance,
            Flags = node.ArchetypeFlags,
            TimeFlags = node.TimeFlags,
        };
    }

    /// <summary>
    /// The world is another than its maps were opened in (at another DLC level, say): the objects of the game's maps
    /// are the placements it has of them, or, of those it hasn't, drawn on their own.
    /// </summary>
    public void Show(WorldIndex index)
    {
        partNames.Clear();
        world = index;
        if (maps.All(map => map.Game is null || map.File is not null && map.objects.All(placed => placed.Node.Placed)))
            return;
        HashSet<WorldEntityId> wanted = [.. maps.SelectMany(map => map.objects.Concat(map.removed)).Where(placed => !placed.Node.Placed).Select(placed => placed.Node.Id)];
        var found = new Dictionary<WorldEntityId, WorldLodNode>();
        foreach (WorldLodNode node in index.Lod.Nodes)
            if (wanted.Contains(node.Id))
                found[node.Id] = node;
        foreach (EditedMap map in maps)
            foreach (PlacedObject placed in map.objects.Concat(map.removed))
            {
                if (placed.Node.Placed)
                    continue;
                byNode.Remove(placed.Node.Id);
                placed.Node = found.TryGetValue(placed.Node.Id, out WorldLodNode? node) ? node : NodeOf(placed.Item, placed.Original, placed.OriginalValues, placed.Entity);
                if (placed.Map is not null)
                    byNode[placed.Node.Id] = placed;
            }
    }

    /// <summary>
    /// The mod open beside the world defines other objects than it did (<see cref="WorldIndex.UseProject"/>): those of
    /// the maps open are what the world has of them now, each where its map says such an object stands. What was done to
    /// them stays. Whether any was another.
    /// </summary>
    /// <param name="before">What the mod's files were to the world before; null for none.</param>
    public bool Learn(WorldIndex index, MapFormat format, ProjectAssets? before)
    {
        partNames.Clear();
        world = index;
        bool any = false;
        foreach (EditedMap map in maps)
        {
            // What its file has of each, read again only for an object that stands otherwise than the one before.
            Dictionary<int, MapEntity>? entities = null;
            foreach (PlacedObject placed in map.objects.Concat(map.removed))
            {
                WorldObject? now = index.FindObject(placed.Item.Hash);
                // One that's gone was the mod's: the others not listed are what the game's own maps have.
                if (now is null ? !placed.Known || !placed.Node.Placed || before?.Find(placed.Item.Hash) is null : now == placed.Item && placed.Known)
                    continue;
                any = true;
                WorldObject was = placed.Item;
                (placed.Item, placed.Known) = (now ?? Unlisted(was.Hash, null, index.NameOf), now is not null);
                if (!placed.Node.Placed)
                    continue;
                if (placed.Entity is { } entity)
                {
                    if ((was.Animated, was.FixedSize) != (placed.Item.Animated, placed.Item.FixedSize) && map.Data is { } data)
                    {
                        entities ??= format.Read(data, index.FindObject).Entities.ToDictionary(each => each.Index);
                        if (entities.TryGetValue(entity.Index, out MapEntity? read))
                        {
                            if (!placed.Moved)
                                placed.Transform = read.Transform;
                            placed.Original = read.Transform;
                        }
                    }
                    ObjectValues values = entity.Values(entity.Distance > 0 ? entity.Distance : placed.Item.Distance);
                    if (placed.Values == placed.OriginalValues)
                        placed.Values = values;
                    placed.OriginalValues = values;
                }
                byNode.Remove(placed.Node.Id);
                placed.Node = NodeOf(placed.Item, placed.Entity is null ? placed.Node.Transform : placed.Original, placed.Values, placed.Entity) with { Id = placed.Node.Id };
                if (placed.Map is not null)
                    byNode[placed.Node.Id] = placed;
            }
        }
        if (any)
            Touch();
        return any;
    }

    // What's in the interiors the maps place, of the world and the mod's files they were opened with; and what the world
    // has of the game's maps that's in the place of it.
    private readonly Dictionary<MapInterior, IReadOnlyList<WorldLodNode>> furnished = new(ReferenceEqualityComparer.Instance);
    private readonly HashSet<WorldEntityId> replaced = [];
    private (WorldIndex? Index, ProjectAssets? Assets) furnishedOf;

    // The grass of the maps, each batch with its fields as they were when it was put in the world; none for one that can't be.
    private readonly Dictionary<MapPart, (IReadOnlyList<object> Values, WorldLodNode? Node)> planted = [];

    /// <summary>
    /// Opens the interiors the maps shown place in the world and puts their grass there, and takes out those of the
    /// others: before <see cref="Drawn"/>, which draws them.
    /// </summary>
    public void Furnish(WorldIndex index)
    {
        HashSet<MapInterior> wanted = new(maps.Where(map => !map.Hidden).SelectMany(map => map.Interiors), ReferenceEqualityComparer.Instance);
        bool other = !ReferenceEquals(furnishedOf.Index, index) || !ReferenceEquals(furnishedOf.Assets, index.Project);
        foreach (MapInterior interior in furnished.Keys.Where(interior => other || !wanted.Contains(interior)).ToArray())
        {
            furnishedOf.Index!.CloseInterior(interior);
            furnished.Remove(interior);
        }
        Dictionary<MapPart, EditedMap> grass = [];
        foreach (EditedMap map in maps.Where(map => map is { Hidden: false, Planted: true, Data: not null }))
            foreach (MapPart part in map.Parts.Where(part => part.Content == MapContent.GrassBatches))
                grass[part] = map;
        foreach (var (part, (values, node)) in planted.Where(entry => other || !grass.ContainsKey(entry.Key) || !ReferenceEquals(entry.Value.Values, entry.Key.Values)).ToArray())
        {
            if (node is not null)
                furnishedOf.Index!.CloseGrass(node.Id);
            planted.Remove(part);
        }
        furnishedOf = furnished.Count + planted.Count + wanted.Count + grass.Count == 0 ? default : (index, index.Project);
        foreach (var (part, map) in grass)
            if (!planted.ContainsKey(part))
                planted[part] = (part.Values, index.OpenGrass(map.Data!, part, new WorldEntityId(Map, next++)));
        foreach (MapInterior interior in wanted.Where(interior => !furnished.ContainsKey(interior)))
            furnished[interior] = index.OpenInterior(interior, Map, ref next);
        foreach (EditedMap map in maps.Where(map => !map.Hidden))
            foreach (MapInterior interior in map.Interiors)
                if (furnished[interior] is { Count: > 0 } inside)
                    map.interiorBoxes[interior] = inside.Select(node => MapBox.Around(node.Center, node.Radius)).Aggregate((all, box) => all.With(box));
        // The game's own of a map stay where one can't be opened, as nothing says which of them it is.
        replaced.Clear();
        foreach (EditedMap map in maps.Where(map => !map.Hidden && map.Game is not null && map.Inside))
            if (map.Interiors.All(interior => furnished[interior].Count > 0))
                replaced.UnionWith(index.Lod.OfMap(PlaceOf(map, index)).Where(index.IsInInterior).Select(node => node.Id));
            else
                foreach (MapInterior interior in map.Interiors)
                {
                    index.CloseInterior(interior);
                    furnished[interior] = [];
                }
        foreach (EditedMap map in maps.Where(map => map is { Hidden: false, Game: not null, Planted: true }))
            replaced.UnionWith(index.Lod.OfMap(PlaceOf(map, index)).Where(node => node.Grass is not null).Select(node => node.Id));
    }

    // The map the world has that one is shown in the place of: a file of a map the game has no more, as an update put
    // another in its place, is in that one's.
    private static uint PlaceOf(EditedMap map, WorldIndex index) => map.File is null ? map.Game!.Value : index.InPlaceOf(map.Game!.Value);

    /// <summary>The map shown that places the interior a placement is in; null for one in none of theirs.</summary>
    public EditedMap? FurnishedBy(WorldLodNode node) => !node.Placed ? null
        : maps.FirstOrDefault(map => map.Interiors.Any(interior => furnished.TryGetValue(interior, out var inside) && inside.Contains(node, ReferenceEqualityComparer.Instance)));

    /// <summary>
    /// What the world draws of the user's maps on its own (<see cref="WorldStreamer.SetPlaced"/>): the objects placed,
    /// and the game's own moved from where the world has them, or seen from another distance. Which of the world's
    /// placements it leaves out: those, those taken away, and those a file's map is shown in place of. And the look of
    /// those that have another than the world has for them.
    /// </summary>
    public (List<ShownObject> Shown, HashSet<WorldEntityId> Hidden, Dictionary<WorldLodNode, ObjectLook> Looks) Drawn()
    {
        var shown = new List<ShownObject>();
        var hidden = new HashSet<WorldEntityId>(replaced);
        foreach (WorldLodNode inside in furnished.Values.SelectMany(nodes => nodes))
            shown.Add(new(inside, inside.Transform, inside.Distance));
        shown.AddRange(planted.Values.Select(entry => entry.Node).OfType<WorldLodNode>().Select(node => new ShownObject(node, node.Transform, node.Distance)));
        var looks = new Dictionary<WorldLodNode, ObjectLook>(ReferenceEqualityComparer.Instance);
        foreach (EditedMap map in maps.Where(map => !map.Hidden))
        {
            foreach (PlacedObject placed in map.objects)
            {
                ObjectLook look = placed.Values.Look;
                if (look != (placed.Node.Placed ? new ObjectLook(255, 255, placed.Node.EntityFlags, placed.Node.TintValue) : placed.OriginalValues.Look))
                    looks[placed.Node] = look;
                if (placed.Entity is { } entity && map.StandsForNothing(entity))
                {
                    hidden.Add(placed.Node.Id);
                    continue;
                }
                if (placed.Node.Placed)
                {
                    if (placed.Known)
                        shown.Add(new(placed.Node, placed.Transform, placed.Values.Distance));
                }
                // One that stands in for others from afar comes and goes with them, as the world has it.
                else if ((placed.Moved || placed.Values.Distance != placed.OriginalValues.Distance) && placed.Entity!.Children == 0)
                {
                    shown.Add(new(placed.Node, placed.Transform, placed.Values.Distance));
                    hidden.Add(placed.Node.Id);
                }
            }
            foreach (PlacedObject gone in map.removed)
                hidden.Add(gone.Node.Id);
            if (world is { } index && map is { Game: { } game, File: not null } && map.objects.Concat(map.removed).Any(placed => placed.Node.Placed && placed.Entity is not null))
            {
                uint place = PlaceOf(map, index);
                if (place == game)
                    for (int i = 0; i < map.Entities; i++)
                        hidden.Add(new WorldEntityId(game, i));
                else
                    hidden.UnionWith(index.Lod.OfMap(place).Where(node => node.Grass is null && node.Instances.Count == 0 && !index.IsInInterior(node)).Select(node => node.Id));
            }
        }
        return (shown, hidden, looks);
    }

    private WorldLodNode NodeOf(WorldObject item, Matrix4x4 at, ObjectValues values, MapEntity? entity = null)
    {
        float scale = MathF.Max(new Vector3(at.M11, at.M12, at.M13).Length(), new Vector3(at.M31, at.M32, at.M33).Length());
        return new WorldLodNode(new WorldEntityId(Map, next++), null, item.Asset, at, Vector3.Transform(item.Center, at), item.Radius * scale,
            Math.Clamp(values.Distance, 1, 30000), Math.Max(entity?.ChildDistance ?? 0, 0), entity?.Children ?? 0)
        {
            ArchetypeFlags = item.Flags,
            TimeFlags = item.TimeFlags,
            EntityFlags = values.Flags,
            TintValue = values.Tint,
            Placed = true,
        };
    }

    /// <summary>Takes an object out of its map; where it was in it.</summary>
    public int Remove(PlacedObject placed)
    {
        if (placed.Map is not { } map)
            return -1;
        map.Hidden = false;
        int at = map.objects.IndexOf(placed);
        map.objects.RemoveAt(at);
        placed.Map = null;
        byNode.Remove(placed.Node.Id);
        if (placed.Entity is not null)
        {
            map.removed.Add(placed);
            Counted(map, placed, 1);
        }
        // One never saved, empty again, has nothing to save.
        map.Changed = map.objects.Count > 0 || map.File is not null || map.Data is not null;
        Touch();
        return at;
    }

    /// <summary>Moves an object of the user's; its map has it to save.</summary>
    public void Move(PlacedObject placed, Matrix4x4 to)
    {
        if (placed.Transform == to)
            return;
        placed.Transform = to;
        if (placed.Map is not { } map)
            return;
        map.Hidden = false;
        map.Changed = true;
        Touch();
    }

    /// <summary>Changes what an object's map says of it, to save.</summary>
    public void Set(PlacedObject placed, ObjectValues values)
    {
        if (placed.Values == values)
            return;
        placed.Values = values;
        if (placed.Map is not { } map)
            return;
        map.Hidden = false;
        map.Changed = true;
        Touch();
    }

    /// <summary>The object a placement of the world is, when it's in a map that's open.</summary>
    public PlacedObject? Find(WorldLodNode node) => byNode.GetValueOrDefault(node.Id);

    /// <summary>The game's map of a number (<see cref="WorldEntityId.Map"/>), if it's open.</summary>
    public EditedMap? FindGame(uint map) => maps.FirstOrDefault(open => open.Game == map);

    /// <summary>
    /// Another map open that has to be saved with one, and isn't yet: that of the low-detail model that stands in for an
    /// object deleted from it, whose count changed with it, or the other way round. Null for none.
    /// </summary>
    public EditedMap? GoesWith(EditedMap map) => maps.FirstOrDefault(other => other != map && other.Changed && (Counts(map, other) || Counts(other, map)));

    private static bool Counts(EditedMap map, EditedMap far) => far.Game is { } number && map.removed.Any(gone => ParentMap(gone) == number);

    /// <summary>A map was written to a file, as it is now or, <paramref name="changedSince"/>, as it was.</summary>
    public void Saved(EditedMap map, string file, bool changedSince = false)
    {
        map.File = file;
        map.Changed = changedSince;
        Tell();
    }

    /// <summary>Says what a save did, or with <paramref name="failed"/> what stopped it.</summary>
    public void Say(string note, bool failed)
    {
        (Note, Failed) = (note, failed);
        Tell();
    }

    private void Touch()
    {
        Revision++;
        (Note, Failed) = ("", false);
        Tell();
    }
}
