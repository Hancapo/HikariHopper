using Avalonia.Input;
using Avalonia.Media;
using HikariHopper.Rendering;

namespace HikariHopper.Views;

/// <summary>
/// What a model collides with: its shapes as a tree, each with an eye that leaves it out of what's drawn, and the
/// properties of the one picked.
/// </summary>
internal sealed class CollisionPanel : TreePanel
{
    private readonly HashSet<ScenePick> hidden = [];

    public CollisionPanel() : this(new ShapeProperties())
    {
    }

    private CollisionPanel(ShapeProperties properties) : base("shapes", properties)
    {
        Properties = properties;
        properties.FrameRequested += Frame;
        properties.EyeRequested += () =>
        {
            if (Picked is { } pick)
                ClickEye(pick, alone: false);
        };
        properties.BoneRequested += () =>
        {
            if (PickedShape?.Bone is { } bone)
                BoneRequested?.Invoke(bone.Tag);
        };
        properties.Edited += (edit, drag) =>
        {
            if (Picked is { } pick)
                EditRequested?.Invoke(pick, edit, drag);
        };
        properties.EditEnded += () => EditEnded?.Invoke();
        properties.PointedChanged += () => PointedChanged?.Invoke();
    }

    /// <summary>The bone the picked shape moves with was clicked: its tag.</summary>
    public event Action<int>? BoneRequested;

    /// <summary>Asks for a shape to be changed. One that can't be is shown again as it is (<see cref="ShowPicked"/>).</summary>
    public event Action<ScenePick, ShapeEdit, DragStep>? EditRequested;

    /// <summary>A drag ended.</summary>
    public event Action? EditEnded;

    /// <summary>Another of the picked shape's materials is pointed at, or none.</summary>
    public event Action? PointedChanged;

    /// <summary>A shape was hidden or shown.</summary>
    public event Action? HiddenChanged;

    /// <summary>The picked shape's properties.</summary>
    internal ShapeProperties Properties { get; }

    /// <summary>The picked shape's material pointed at, to show what wears it.</summary>
    public string? Pointed => Properties.Pointed;

    /// <summary>The collisions listed.</summary>
    public IReadOnlyList<SceneCollision> Collisions
    {
        get;
        set
        {
            field = value;
            Use(value);
        }
    } = [];

    /// <summary>The shapes left out of what's drawn.</summary>
    public IReadOnlySet<ScenePick> Hidden => hidden;

    /// <summary>How many shapes there are, less the groups.</summary>
    internal int Count => Collisions.Sum(collision => collision.Shapes.Count(shape => shape.Kind != ShapeKind.Group));

    internal SceneShape? PickedShape => Picked is { } pick ? Collisions[pick.Tree].Shapes[pick.Item] : null;

    /// <summary>Shows the picked shape's properties again, as they are.</summary>
    public void ShowPicked()
    {
        if (Picked is { } pick)
            ShowProperties(Collisions[pick.Tree], pick.Item);
    }

    // A model's shapes that stand in for the others, over them all, are left out until they're asked for.
    protected override void Changed()
    {
        hidden.Clear();
        for (int c = 0; c < Collisions.Count; c++)
            for (int i = 0; i < Collisions[c].Count; i++)
                if (Collisions[c].Shapes[i].StandIn)
                    hidden.Add(new ScenePick(c, i));
    }

    // A shape by its name, or by one of its materials'.
    protected override bool Matches(SceneTree tree, int item, string filter) => tree.NameOf(item).Contains(filter, StringComparison.OrdinalIgnoreCase)
        || ((SceneCollision)tree).Shapes[item] is { Kind: not ShapeKind.Group } shape && shape.Surfaces.Any(surface => surface.Name.Contains(filter, StringComparison.OrdinalIgnoreCase));

    protected override void ShowProperties(SceneTree? tree, int item)
    {
        var collision = tree as SceneCollision;
        string over = collision?.Above(item) is >= 0 and var above ? collision.NameOf(above) : collision?.Name ?? "";
        Properties.Show(collision?.Shapes[item], collision?.Editing, over.Length > 0 ? $"in {over}" : "");
        ShowEye();
    }

    private void ShowEye()
    {
        if (Picked is { } pick)
            Properties.ShowDrawn(ShownOf(pick));
    }

    internal override (string Icon, IBrush Ink) IconOf(TreeLine line) => (IconOf(Collisions[line.Tree].Shapes[line.Item].Kind), ShapeProperties.Ink);

    internal static string IconOf(ShapeKind kind) => kind switch
    {
        ShapeKind.Group => "boxes",
        ShapeKind.Box => "box",
        ShapeKind.Sphere => "shape-sphere",
        ShapeKind.Capsule => "shape-capsule",
        ShapeKind.Cylinder => "shape-cylinder",
        ShapeKind.Disc => "shape-disc",
        _ => "shape-mesh",
    };

    // A group shows while any of its shapes does.
    internal override bool? ShownOf(TreeLine line) => ShownOf(line.Pick);

    private bool? ShownOf(ScenePick pick) => Drawn(pick) is { Length: > 0 } drawn ? drawn.Any(each => !hidden.Contains(each)) : null;

    private ScenePick[] Drawn(ScenePick pick) => [.. Collisions[pick.Tree].Drawn(pick.Item).Select(item => pick with { Item = item })];

    internal override void ClickEye(TreeLine line, bool alone) => ClickEye(line.Pick, alone);

    private void ClickEye(ScenePick pick, bool alone)
    {
        ScenePick[] drawn = Drawn(pick);
        if (alone)
        {
            hidden.Clear();
            for (int c = 0; c < Collisions.Count; c++)
                hidden.UnionWith(Enumerable.Range(0, Collisions[c].Count).Select(item => new ScenePick(c, item)));
            hidden.ExceptWith(drawn);
        }
        else if (ShownOf(pick) == true)
            hidden.UnionWith(drawn);
        else
            hidden.ExceptWith(drawn);
        Refresh();
        ShowEye();
        HiddenChanged?.Invoke();
    }

    internal override bool HandleKey(Key key, KeyModifiers keys)
    {
        if (key != Key.Space || keys != KeyModifiers.None || Picked is not { } pick)
            return base.HandleKey(key, keys);
        ClickEye(pick, alone: false);
        return true;
    }
}
