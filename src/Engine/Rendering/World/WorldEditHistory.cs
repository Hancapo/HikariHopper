using System.Numerics;
using HikariHopper.Core;
using HikariHopper.Rendering.World;

namespace HikariHopper.Rendering;

/// <summary>What an edit did.</summary>
internal enum WorldEditKind
{
    Moved,

    /// <summary>One of the user's objects was put in its map.</summary>
    Placed,

    /// <summary>One of the user's objects was taken out of its map.</summary>
    Removed,

    /// <summary>What its map says of one of the user's objects was changed (<see cref="WorldEdit.Values"/>).</summary>
    Changed,

    /// <summary>What a map says of itself was changed (<see cref="WorldEdit.OfMap"/>): no placement's.</summary>
    Map,

    /// <summary>A part of a map was changed or taken out (<see cref="WorldEdit.OfPart"/>): no placement's.</summary>
    Part,
}

/// <summary>
/// A placement moved in the session: which (its node and instance, -1 for none), where it stood before (null for its
/// map's transform) and where it stands after. Or an object of the user's placed or taken away (<see cref="Kind"/>).
/// </summary>
internal sealed record WorldEdit(WorldLodNode Node, int Instance, Matrix4x4? Before, Matrix4x4? After)
{
    public WorldEditKind Kind { get; init; }

    /// <summary>What its map said of the object before, and says after, for one changed.</summary>
    public (ObjectValues Before, ObjectValues After)? Values { get; init; }

    /// <summary>A map, and what it said of itself before and says after.</summary>
    public (EditedMap Map, MapValues? Before, MapValues? After)? OfMap { get; init; }

    /// <summary>
    /// A part of a map, its place among them, and what was in its fields before and is after; none after for one taken out.
    /// </summary>
    public (EditedMap Map, MapPart Part, int At, IReadOnlyList<object> Before, IReadOnlyList<object>? After)? OfPart { get; init; }

    /// <summary>A change to a part of a map.</summary>
    public static WorldEdit To(EditedMap map, MapPart part, int at, IReadOnlyList<object> before, IReadOnlyList<object>? after) =>
        new(null!, -1, null, null) { Kind = WorldEditKind.Part, OfPart = (map, part, at, before, after) };

    /// <summary>A change to what a map says of itself.</summary>
    public static WorldEdit To(EditedMap map, MapValues? before, MapValues? after) => new(null!, -1, null, null) { Kind = WorldEditKind.Map, OfMap = (map, before, after) };

    /// <summary>One of the user's: the object, the map it's in, and its place in it. Null for the game's.</summary>
    public (EditedMap Map, PlacedObject Object, int At)? Own { get; init; }
}

/// <summary>
/// The session's edits to the world, in the order made, for undo and redo: undoing one puts its placement back where it
/// stood before, redoing it where it stood after. Edits made together (to several placements) are undone together. A new
/// edit forgets what was undone.
/// </summary>
internal sealed class WorldEditHistory
{
    private readonly List<IReadOnlyList<WorldEdit>> done = [];
    private readonly List<IReadOnlyList<WorldEdit>> undone = [];

    /// <summary>Whether there's an edit to undo.</summary>
    public bool CanUndo => done.Count > 0;

    /// <summary>Whether there's an edit undone to make again.</summary>
    public bool CanRedo => undone.Count > 0;

    /// <summary>Keeps edits just made together, in the order made; what was undone can't be redone after them.</summary>
    public void Add(params IReadOnlyList<WorldEdit> edits)
    {
        if (edits.Count == 0)
            return;
        done.Add(edits);
        undone.Clear();
    }

    /// <summary>
    /// The last edits made together, to be taken back from the last to the first: each placement goes where it stood
    /// before. None when there's nothing to undo.
    /// </summary>
    public IReadOnlyList<WorldEdit>? Undo() => Take(done, undone);

    /// <summary>The last edits undone, to be made again: each placement goes where it stood after. None when there's nothing to redo.</summary>
    public IReadOnlyList<WorldEdit>? Redo() => Take(undone, done);

    private static IReadOnlyList<WorldEdit>? Take(List<IReadOnlyList<WorldEdit>> from, List<IReadOnlyList<WorldEdit>> to)
    {
        if (from.Count == 0)
            return null;
        IReadOnlyList<WorldEdit> edits = from[^1];
        from.RemoveAt(from.Count - 1);
        to.Add(edits);
        return edits;
    }

    /// <summary>Forgets the edits to maps that aren't open any more.</summary>
    public void Keep(IReadOnlyList<EditedMap> open)
    {
        foreach (List<IReadOnlyList<WorldEdit>> steps in new[] { done, undone })
        {
            for (int i = 0; i < steps.Count; i++)
                if (steps[i].Any(Closed))
                    steps[i] = [.. steps[i].Where(edit => !Closed(edit))];
            steps.RemoveAll(edits => edits.Count == 0);
        }
        bool Closed(WorldEdit edit) => (edit.Own?.Map ?? edit.OfMap?.Map ?? edit.OfPart?.Map) is { } map && !open.Contains(map);
    }

    /// <summary>Forgets every edit, with the world they were made in.</summary>
    public void Clear()
    {
        done.Clear();
        undone.Clear();
    }
}
