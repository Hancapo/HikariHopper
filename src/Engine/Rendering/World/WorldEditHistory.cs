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
}

/// <summary>
/// A placement moved in the session: which (its node and instance, -1 for none), where it stood before (null for its
/// map's transform) and where it stands after. Or an object of the user's placed or taken away (<see cref="Kind"/>).
/// </summary>
internal sealed record WorldEdit(WorldLodNode Node, int Instance, Matrix4x4? Before, Matrix4x4? After)
{
    public WorldEditKind Kind { get; init; }

    /// <summary>One of the user's: the object, the map it's in, and its place in it. Null for the game's.</summary>
    public (EditedMap Map, PlacedObject Object, int At)? Own { get; init; }
}

/// <summary>
/// The session's edits to the world, in the order made, for undo and redo: undoing one puts its placement back where it
/// stood before, redoing it where it stood after. A new edit forgets what was undone.
/// </summary>
internal sealed class WorldEditHistory
{
    private readonly List<WorldEdit> done = [];
    private readonly List<WorldEdit> undone = [];

    /// <summary>Whether there's an edit to undo.</summary>
    public bool CanUndo => done.Count > 0;

    /// <summary>Whether there's an edit undone to make again.</summary>
    public bool CanRedo => undone.Count > 0;

    /// <summary>Keeps an edit just made; what was undone can't be redone after it.</summary>
    public void Add(WorldEdit edit)
    {
        done.Add(edit);
        undone.Clear();
    }

    /// <summary>The last edit, taken back: its placement goes where it stood before. None when there's nothing to undo.</summary>
    public WorldEdit? Undo()
    {
        if (done.Count == 0)
            return null;
        WorldEdit edit = done[^1];
        done.RemoveAt(done.Count - 1);
        undone.Add(edit);
        return edit;
    }

    /// <summary>The last edit undone, made again: its placement goes where it stood after. None when there's nothing to redo.</summary>
    public WorldEdit? Redo()
    {
        if (undone.Count == 0)
            return null;
        WorldEdit edit = undone[^1];
        undone.RemoveAt(undone.Count - 1);
        done.Add(edit);
        return edit;
    }

    /// <summary>Forgets the edits to maps that aren't open any more.</summary>
    public void Keep(IReadOnlyList<EditedMap> open)
    {
        done.RemoveAll(edit => edit.Own is var (map, _, _) && !open.Contains(map));
        undone.RemoveAll(edit => edit.Own is var (map, _, _) && !open.Contains(map));
    }

    /// <summary>Forgets every edit, with the world they were made in.</summary>
    public void Clear()
    {
        done.Clear();
        undone.Clear();
    }
}
