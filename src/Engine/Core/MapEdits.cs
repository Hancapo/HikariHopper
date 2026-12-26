using System.Numerics;
using System.Security.Cryptography;
using HikariHopper.Rendering.World;

namespace HikariHopper.Core;

/// <summary>An object the user placed in one of their maps: which, and where it stands now.</summary>
internal sealed class PlacedObject
{
    internal PlacedObject(WorldObject item, WorldLodNode node, Matrix4x4 transform) => (Item, Node, Transform) = (item, node, transform);

    public WorldObject Item { get; }

    /// <summary>What the world draws it as, the same for as long as it's open.</summary>
    public WorldLodNode Node { get; }

    /// <summary>Where it stands, turned and scaled as it is.</summary>
    public Matrix4x4 Transform { get; internal set; }

    /// <summary>The number a map tells it from its other objects by.</summary>
    public uint Guid { get; } = BitConverter.ToUInt32(RandomNumberGenerator.GetBytes(4));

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

    /// <summary>The file it was last saved to; null before it is.</summary>
    public string? File { get; internal set; }
}

/// <summary>
/// The maps the user makes in a game's world: the objects placed in each, kept for as long as the app runs whichever
/// tab shows the world, and what was done to them, to undo. One for each installation (<see cref="For"/>). For the UI
/// thread; <see cref="Changed"/> tells whatever shows them.
/// </summary>
internal sealed class MapEdits
{
    /// <summary>What a map without a name of its own is called.</summary>
    internal const string DefaultName = "new_map";

    private static readonly Dictionary<string, MapEdits> Shared = new(StringComparer.OrdinalIgnoreCase);

    internal MapEdits(GameEditionInfo edition) => Edition = edition;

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

    /// <summary>The maps of the installation of <paramref name="edition"/> at <paramref name="root"/>, the same ones each time.</summary>
    public static MapEdits For(string root, GameEditionInfo edition)
    {
        string key = Path.TrimEndingDirectorySeparator(Path.GetFullPath(root));
        if (!Shared.TryGetValue(key, out MapEdits? edits))
            Shared[key] = edits = new MapEdits(edition);
        return edits;
    }

    /// <summary>The maps open, in the order they were made.</summary>
    public IReadOnlyList<EditedMap> Maps => maps;

    /// <summary>The map objects are placed in; the last one made, unless another is picked. Null with none.</summary>
    public EditedMap? Current
    {
        get => current;
        set
        {
            if (ReferenceEquals(current, value) || value is not null && !maps.Contains(value))
                return;
            current = value;
            Changed?.Invoke();
        }
    }

    /// <summary>A map or an object in one is another than it was.</summary>
    public event Action? Changed;

    /// <summary>Goes up as an object is placed, moved or taken away, or a map closed: what the world draws of them.</summary>
    public long Revision { get; private set; }

    /// <summary>How many maps have something not saved.</summary>
    public int Unsaved => maps.Count(map => map.Changed);

    /// <summary>A new, empty map, objects placed in it from now: called <paramref name="name"/>, or that and a number if there's one.</summary>
    public EditedMap New(string name = DefaultName)
    {
        string own = name;
        for (int number = 2; maps.Any(map => map.Name == own); number++)
            own = $"{name}_{number}";
        var made = new EditedMap(own);
        maps.Add(made);
        current = made;
        Changed?.Invoke();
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
        return maps.Any(other => other != map && other.Name == name) ? "Another map has this name" : null;
    }

    /// <summary>Renames a map; saved next, it's in a file of its new name. Whether it could.</summary>
    public bool Rename(EditedMap map, string name)
    {
        if (map.Name == name)
            return true;
        if (NameProblem(map, name) is not null)
            return false;
        map.Name = name;
        map.File = null;
        map.Changed = map.Changed || map.Objects.Count > 0;
        Changed?.Invoke();
        return true;
    }

    /// <summary>Closes a map: its objects leave the world. Its file stays.</summary>
    public void Close(EditedMap map)
    {
        if (!maps.Remove(map))
            return;
        if (ReferenceEquals(current, map))
            current = maps.LastOrDefault();
        Touch();
    }

    /// <summary>An object ready to be placed, in no map yet, at a transform.</summary>
    public PlacedObject Make(WorldObject item, Matrix4x4 at)
    {
        var node = new WorldLodNode(new WorldEntityId(Map, next++), null, item.Asset, at, Vector3.Transform(item.Center, at), item.Radius,
            Math.Clamp(item.Distance, 1, 30000), 0, 0)
        {
            ArchetypeFlags = item.Flags,
            TimeFlags = item.TimeFlags,
            Placed = true,
        };
        return new PlacedObject(item, node, at);
    }

    /// <summary>Puts an object in a map, last or where it was.</summary>
    public void Add(EditedMap map, PlacedObject placed, int at = int.MaxValue)
    {
        map.objects.Insert(Math.Clamp(at, 0, map.objects.Count), placed);
        map.Changed = true;
        Touch();
    }

    /// <summary>Takes an object out of its map; where it was in it.</summary>
    public int Remove(PlacedObject placed)
    {
        if (MapOf(placed) is not { } map)
            return -1;
        int at = map.objects.IndexOf(placed);
        map.objects.RemoveAt(at);
        // One never saved, empty again, has nothing to save.
        map.Changed = map.objects.Count > 0 || map.File is not null;
        Touch();
        return at;
    }

    /// <summary>Moves an object of the user's; its map has it to save.</summary>
    public void Move(PlacedObject placed, Matrix4x4 to)
    {
        if (placed.Transform == to)
            return;
        placed.Transform = to;
        if (MapOf(placed) is not { } map)
            return;
        map.Changed = true;
        Touch();
    }

    /// <summary>The object a placement of the world is, when it's one of the user's.</summary>
    public PlacedObject? Find(WorldLodNode node) => !node.Placed ? null
        : maps.SelectMany(map => map.objects).FirstOrDefault(placed => ReferenceEquals(placed.Node, node));

    /// <summary>The map an object is in; null for one taken away.</summary>
    public EditedMap? MapOf(PlacedObject placed) => maps.FirstOrDefault(map => map.objects.Contains(placed));

    /// <summary>A map was written to a file, as it is now or, <paramref name="changedSince"/>, as it was.</summary>
    public void Saved(EditedMap map, string file, bool changedSince = false)
    {
        map.File = file;
        map.Changed = changedSince;
        Changed?.Invoke();
    }

    /// <summary>Says what a save did, or with <paramref name="failed"/> what stopped it.</summary>
    public void Say(string note, bool failed)
    {
        (Note, Failed) = (note, failed);
        Changed?.Invoke();
    }

    private void Touch()
    {
        Revision++;
        (Note, Failed) = ("", false);
        Changed?.Invoke();
    }
}
