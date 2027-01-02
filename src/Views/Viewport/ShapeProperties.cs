using System.Globalization;
using System.Numerics;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Immutable;
using Hikari;
using HikariHopper.Rendering;

namespace HikariHopper.Views;

/// <summary>
/// The properties of a shape a model collides with, to change: what it is, the materials it's of, where it is, how it's
/// turned, how big it is and what it weighs; and the bone it moves with, which a click goes to. Those of a file that
/// can't be written are to read.
/// </summary>
internal sealed class ShapeProperties : DetailProperties
{
    /// <summary>The colour of a shape's icon.</summary>
#pragma warning disable HK002 // a kind of its own among the parts and the bones
    internal static readonly IImmutableSolidColorBrush Ink = new ImmutableSolidColorBrush(Color.FromRgb(224, 164, 88));
#pragma warning restore HK002

    private readonly LucideIcon kindIcon;
    private readonly ChromeToolButton eye;
    private readonly PickerField kind = new();
    private readonly StackPanel materials = new();
    private readonly List<(Control Row, PickerField Field)> materialRows = [];
    private readonly ScrubField[] position, rotation, size;
    private readonly ScrubField mass = new([], "#,0.##", .5f, " kg") { Height = Hikari.Theme.ButtonHeight, CornerRadius = Hikari.Theme.ControlCorner, Limits = (.01f, 1e7f) };
    private readonly TextBlock bone = Line(BoneProperties.Ink, Hikari.Theme.UiFont);
    private readonly Control positionRow, rotationRow, sizeRow, massRow, boneRow;

    private CollisionEditing? editing;
    private PickerOption[] materialOptions = [], kindOptions = [];
    // The angles typed, for as long as the shape is turned as they say: the same turn can be written in several ways.
    private (int Slot, Quaternion Turn, Vector3 Degrees)? typed;
    private Vector3 degrees;
    private PickerField? hovered;
    private string? pointed;

    public ShapeProperties() : base("Shape", "Click a shape, here or on the model, to see its properties.", "shape-mesh", Ink)
    {
        Tool("focus", "Go to it", () => FrameRequested?.Invoke());
        eye = Tool("eye", "Hide", () => EyeRequested?.Invoke());
        AutomationProperties.SetName(mass, "Mass");
        bone.Background = Brushes.Transparent;
        bone.HorizontalAlignment = HorizontalAlignment.Left;
        bone.Margin = new Thickness(2, 0, 0, 0);
        bone.Cursor = new Cursor(StandardCursorType.Hand);
        bone.PointerPressed += (_, e) =>
        {
            if (!e.GetCurrentPoint(bone).Properties.IsLeftButtonPressed)
                return;
            GoToBone();
            e.Handled = true;
        };
        kind.Picked += at => Edited?.Invoke(new ShapeEdit.Kind(editing!.Kinds[at]), DragStep.None);
        position = Three("Position", .01f, null, (axis, to) => new ShapeEdit.Position(axis, to));
        rotation = Three("Rotation", .5f, null, (axis, to) =>
        {
            Vector3 angles = degrees;
            angles[axis] = to;
            Quaternion turn = EulerAngles.Rotation(angles);
            typed = (Shape!.Slot, turn, angles);
            return new ShapeEdit.Rotation(turn);
        });
        size = Three("Size", .01f, (.01f, 1e5f), (axis, to) => new ShapeEdit.Size(axis, to));
        mass.Edited += (to, continuing) => Edited?.Invoke(new ShapeEdit.Mass(to), Of(mass, continuing));
        mass.Ended += () => EditEnded?.Invoke();
        (Control kindRow, kindIcon) = Lead("shape-mesh", "Shape", kind);
        Fill([
            kindRow, materials,
            positionRow = About(Lead("move", "Position", Side(position)).Row, "Where the file puts it in the model, in metres"),
            rotationRow = About(Lead("rotate-cw", "Rotation", Side(rotation)).Row, "How the file turns it, in degrees: about X first, then Y, then Z"),
            sizeRow = About(Lead("scale-3d", "Size", Side(size)).Row, "The box around it before it's turned, in metres"),
            massRow = Lead("mass", "Mass", mass).Row,
            boneRow = Lead("bone", "Bone", bone).Row,
        ]);
        Show(null, null);
    }

    /// <summary>Asks for the camera to be turned to it.</summary>
    public event Action? FrameRequested;

    /// <summary>Asks for it to be hidden, or shown again.</summary>
    public event Action? EyeRequested;

    /// <summary>The bone was clicked.</summary>
    public event Action? BoneRequested;

    /// <summary>Asks for the shape to be changed.</summary>
    public event Action<ShapeEdit, DragStep>? Edited;

    /// <summary>A drag ended.</summary>
    public event Action? EditEnded;

    /// <summary>Another material is pointed at, or none.</summary>
    public event Action? PointedChanged;

    /// <summary>The shape shown; none while none is picked.</summary>
    internal SceneShape? Shape { get; private set; }

    /// <summary>The material whose row the pointer is on, or whose list is open: what wears it is shown on the model.</summary>
    internal string? Pointed => pointed;

    /// <summary>What it says of the shape, its mass and its bone; for tests.</summary>
    internal (string Kind, string? Mass, string? Bone) Said => (kind.Text, massRow.IsVisible ? mass.Text : null, boneRow.IsVisible ? bone.Text : null);

    /// <summary>Position, rotation and size as shown, X, Y and Z of each; for tests.</summary>
    internal IReadOnlyList<string[]> Placement => [.. new[] { (positionRow, position), (rotationRow, rotation), (sizeRow, size) }
        .Where(row => row.Item1.IsVisible).Select(row => row.Item2.Select(number => number.Text).ToArray())];

    internal PickerField KindField => kind;

    internal IReadOnlyList<PickerField> MaterialFields => [.. materialRows.Where(row => row.Row.IsVisible).Select(row => row.Field)];

    internal (ScrubField[] Position, ScrubField[] Rotation, ScrubField[] Size, ScrubField Mass) Numbers => (position, rotation, size, mass);

    /// <summary>Asks for the bone, as a click on it does.</summary>
    internal void GoToBone() => BoneRequested?.Invoke();

    /// <summary>Shows a shape, to change with <paramref name="edits"/> if it can be; none says how to pick one.</summary>
    /// <param name="where">What it's in, by its name.</param>
    public void Show(SceneShape? shape, CollisionEditing? edits, string where = "")
    {
        if (shape?.Slot != Shape?.Slot || shape is null)
        {
            // Another: a list open for the one before isn't its.
            kind.Close();
            foreach ((_, PickerField field) in materialRows)
                field.Close();
        }
        Shape = shape;
        Present(shape?.Name, where);
        if (shape is null)
        {
            hovered = null;
            Point();
            return;
        }
        if (shape.Slot < 0)
            edits = null;
        if (edits != editing)
        {
            materialOptions = edits is null ? [] : [.. edits.Materials.Select(name => new PickerOption(name))];
            kindOptions = edits is null ? [] : [.. edits.Kinds.Select(each => new PickerOption(each.ToString(), CollisionPanel.IconOf(each), Ink))];
            editing = edits;
        }
        bool group = shape.Kind == ShapeKind.Group;
        kindIcon.IconName = CollisionPanel.IconOf(shape.Kind);
        Sheet.Mark(kindIcon.IconName, Ink);
        kind.Text = group || shape.Kind == ShapeKind.Other ? shape.Says : shape.Kind.ToString();
        kind.Options = kindOptions;
        ThemedToolTip.Set(kind, shape.Kind == ShapeKind.Mesh ? shape.Says : "");
        for (int i = materialRows.Count; i < shape.Surfaces.Count; i++)
            AddMaterial(i);
        for (int i = 0; i < materialRows.Count; i++)
        {
            (Control row, PickerField field) = materialRows[i];
            row.IsVisible = i < shape.Surfaces.Count;
            if (!row.IsVisible)
                continue;
            SceneSurface surface = shape.Surfaces[i];
            field.Text = surface.Name;
            field.Note = shape.Surfaces.Count > 1 && surface.Faces > 0 ? surface.Faces.ToString("N0", CultureInfo.InvariantCulture) : "";
            field.Options = materialOptions;
            ThemedToolTip.Set(field, surface.Faces == 0 ? "" : surface.Faces == 1 ? "1 face" : string.Create(CultureInfo.InvariantCulture, $"{surface.Faces:N0} faces"));
        }
        positionRow.IsVisible = rotationRow.IsVisible = !group && !shape.Alone;
        sizeRow.IsVisible = !group;
        degrees = typed is { } own && own.Slot == shape.Slot && MathF.Abs(Quaternion.Dot(own.Turn, shape.Rotation)) > .999999f ? own.Degrees : EulerAngles.Of(shape.Rotation);
        for (int i = 0; i < 3; i++)
            (position[i].Value, rotation[i].Value, size[i].Value) = (shape.Position[i], degrees[i], shape.Size[i]);
        massRow.IsVisible = shape.Mass is not null;
        mass.Value = shape.Mass ?? 0;
        foreach (ScrubField field in (ScrubField[])[.. position, .. rotation, .. size, mass])
            field.IsHitTestVisible = editing is not null;
        bone.Text = shape.Bone?.Name;
        boneRow.IsVisible = shape.Bone is not null;
        Point();
    }

    /// <summary>Whether it's drawn, for its eye; null for one that never is.</summary>
    public void ShowDrawn(bool? drawn)
    {
        eye.IsEnabled = drawn is not null;
        InspectorSheet.Retool(eye, drawn == false ? "eye-off" : "eye", drawn == false ? "Show" : "Hide");
    }

    // A material's list: under the first, the rest have no label.
    private void AddMaterial(int at)
    {
        var field = new PickerField();
        Control row = at == 0 ? Lead("layers", "Material", field).Row : Lead("", "", field).Row;
        field.Picked += to => Edited?.Invoke(new ShapeEdit.Material(at, to), DragStep.None);
        field.OpenChanged += Point;
        row.PointerEntered += (_, _) =>
        {
            hovered = field;
            Point();
        };
        row.PointerExited += (_, _) =>
        {
            if (hovered == field)
                hovered = null;
            Point();
        };
        materialRows.Add((row, field));
        materials.Children.Add(row);
    }

    // An open list's material, or the one under the pointer.
    private void Point()
    {
        PickerField? at = materialRows.Select(row => row.Field).FirstOrDefault(field => field.IsOpen) ?? hovered;
        string? now = Shape is null || at is null || !MaterialFields.Contains(at) ? null : at.Text;
        if (now == pointed)
            return;
        pointed = now;
        PointedChanged?.Invoke();
    }

    // The three axes' numbers, each led by its letter in its colour.
    private ScrubField[] Three(string name, float step, (float, float)? limits, Func<int, float, ShapeEdit> edit) => [.. Enumerable.Range(0, 3).Select(axis =>
    {
        var field = new ScrubField([("XYZ"[axis].ToString(), Hikari.Theme.AxisInks[axis])], "0.###", step)
        {
            Tight = true, Height = Hikari.Theme.ButtonHeight, CornerRadius = Hikari.Theme.ControlCorner, Limits = limits, VerticalAlignment = VerticalAlignment.Center,
        };
        AutomationProperties.SetName(field, $"{name} {"XYZ"[axis]}");
        field.Edited += (to, continuing) => Edited?.Invoke(edit(axis, limits is var (least, most) ? Math.Clamp(to, least, most) : to), Of(field, continuing));
        field.Ended += () => EditEnded?.Invoke();
        return field;
    })];

    private static DragStep Of(ScrubField field, bool continuing) => continuing ? DragStep.Next : field.Dragging ? DragStep.First : DragStep.None;

    private static Grid Side(ScrubField[] fields)
    {
        var grid = new Grid { ColumnDefinitions = new ColumnDefinitions("*,*,*"), ColumnSpacing = 4 };
        for (int i = 0; i < fields.Length; i++)
        {
            Grid.SetColumn(fields[i], i);
            grid.Children.Add(fields[i]);
        }
        return grid;
    }
}
