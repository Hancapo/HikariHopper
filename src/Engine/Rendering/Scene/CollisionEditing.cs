namespace HikariHopper.Rendering;

/// <summary>One change to a shape a model collides with.</summary>
internal abstract record ShapeEdit
{
    /// <summary>It becomes another kind of shape, in the box it filled.</summary>
    public sealed record Kind(ShapeKind To) : ShapeEdit;

    /// <summary>One of its materials, by its place in <see cref="SceneShape.Surfaces"/>, becomes another of <see cref="CollisionEditing.Materials"/>.</summary>
    public sealed record Material(int Surface, int To) : ShapeEdit;

    /// <summary>It's moved along X, Y or Z (0 to 2), in metres.</summary>
    public sealed record Position(int Axis, float To) : ShapeEdit;

    public sealed record Rotation(System.Numerics.Quaternion To) : ShapeEdit;

    /// <summary>It's made as long as this along its own X, Y or Z, in metres; a round one's other sides follow.</summary>
    public sealed record Size(int Axis, float To) : ShapeEdit;

    /// <summary>In kilograms.</summary>
    public sealed record Mass(float To) : ShapeEdit;
}

/// <summary>Changes the shapes of a collision in the file it was read from, as that game's files have them.</summary>
internal abstract class CollisionEditing
{
    /// <summary>The names of the materials a shape can be of.</summary>
    public abstract IReadOnlyList<string> Materials { get; }

    /// <summary>What a shape can be made into.</summary>
    public abstract IReadOnlyList<ShapeKind> Kinds { get; }

    /// <summary>The collision as the file has it now.</summary>
    public abstract SceneCollision Read();

    /// <summary>Changes a shape, by its <see cref="SceneShape.Slot"/>; false when it can't be, and nothing changed.</summary>
    public abstract bool Change(int slot, ShapeEdit edit);

    /// <summary>All a change can touch, as it is now, for <see cref="Restore"/>, of this or of the same collision read again.</summary>
    public abstract object Capture();

    public abstract void Restore(object state);
}

/// <summary>
/// The changes made to a model's collisions in the 3D viewer, each a step of the viewer's own list to undo
/// (<paramref name="record"/>, given how to take it back and how to do it again). A drag is one step.
/// </summary>
internal sealed class CollisionEdits(Action<Func<bool>, Func<bool>> record)
{
    private sealed class Step(int tree, int slot, Type kind, object before, object after)
    {
        public int Tree => tree;
        public int Slot => slot;
        public Type Kind => kind;
        public object Before => before;
        public object After { get; set; } = after;
    }

    private readonly List<Step> done = [];
    private readonly HashSet<int> touched = [];
    private SceneCollision[] shown = [];
    private Step? saved;
    private bool open;

    /// <summary>A collision is another: which.</summary>
    public event Action? Changed;

    /// <summary>The collisions as they are now.</summary>
    public IReadOnlyList<SceneCollision> Collisions => shown;

    /// <summary>Whether any differs from the file's.</summary>
    public bool Dirty => done.LastOrDefault() != saved;

    /// <summary>Which change was the last one made, for <see cref="MarkSaved"/> once what's written now is in place.</summary>
    public object? Mark => done.LastOrDefault();

    public void MarkSaved(object? mark) => saved = (Step?)mark;

    /// <summary>Ends a drag: the next change is a step of its own.</summary>
    public void Close() => open = false;

    /// <summary>The model's collisions, read; those of a model read again take the changes made so far.</summary>
    public IReadOnlyList<SceneCollision> Use(IReadOnlyList<SceneCollision> read)
    {
        SceneCollision[] now = [.. read];
        foreach (int tree in touched)
            if (tree < now.Length && shown[tree].Editing is { } before && now[tree].Editing is { } after)
            {
                after.Restore(before.Capture());
                now[tree] = after.Read();
            }
        return shown = now;
    }

    /// <summary>Changes a shape. While <paramref name="continuing"/>, a drag after its first step, the change takes the place of the one before.</summary>
    public bool Change(ScenePick pick, ShapeEdit edit, bool continuing = false)
    {
        if (pick.Tree >= shown.Length || shown[pick.Tree].Editing is not { } editing)
            return false;
        int slot = shown[pick.Tree].Shapes[pick.Item].Slot;
        Step? last = continuing && open && done.LastOrDefault() is { } one && one != saved && (one.Tree, one.Slot, one.Kind) == (pick.Tree, slot, edit.GetType()) ? one : null;
        object now = editing.Capture();
        if (last is not null)
            editing.Restore(last.Before);
        if (slot < 0 || !editing.Change(slot, edit))
        {
            editing.Restore(now);
            return false;
        }
        touched.Add(pick.Tree);
        if (last is not null)
            last.After = editing.Capture();
        else
        {
            var step = new Step(pick.Tree, slot, edit.GetType(), now, editing.Capture());
            done.Add(step);
            record(() => Go(step, back: true), () => Go(step, back: false));
        }
        open = true;
        Show(pick.Tree);
        return true;
    }

    private bool Go(Step step, bool back)
    {
        Close();
        shown[step.Tree].Editing!.Restore(back ? step.Before : step.After);
        if (back)
            done.Remove(step);
        else
            done.Add(step);
        Show(step.Tree);
        return true;
    }

    private void Show(int tree)
    {
        shown[tree] = shown[tree].Editing!.Read();
        Changed?.Invoke();
    }
}
