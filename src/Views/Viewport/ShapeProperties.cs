using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Immutable;
using HikariHopper.Rendering;
using HikariHopper.Views.Controls;

namespace HikariHopper.Views;

/// <summary>
/// The properties of a shape a model collides with, to read: what it is, what it weighs, the bone it moves with (a click
/// goes to it), where it is, and the materials it's of.
/// </summary>
internal sealed class ShapeProperties : DetailProperties
{
    /// <summary>The colour of a shape's icon.</summary>
    internal static readonly IImmutableSolidColorBrush Ink = new ImmutableSolidColorBrush(Color.FromRgb(224, 164, 88));

    private readonly TextBlock kind = Line(Ui.Theme.TextRow, Ui.Theme.UiFont);
    private readonly TextBlock mass = Line(Ui.Theme.TextRow, Ui.Theme.MonoFont);
    private readonly TextBlock bone = Line(BoneProperties.Ink, Ui.Theme.UiFont);
    private readonly Grid massRow, boneRow;
    private readonly TextBlock[][] placement = [Values(), Values(), Values()];
    private readonly StackPanel placed, surfaces = new();

    public ShapeProperties() : base("Shape", "Click a shape, here or on the model, to see its properties.")
    {
        kind.TextWrapping = TextWrapping.Wrap;
        bone.Background = Brushes.Transparent;
        bone.HorizontalAlignment = HorizontalAlignment.Left;
        bone.Cursor = new Cursor(StandardCursorType.Hand);
        bone.PointerPressed += (_, e) =>
        {
            if (!e.GetCurrentPoint(bone).Properties.IsLeftButtonPressed)
                return;
            GoToBone();
            e.Handled = true;
        };
        Grid said = Row("Shape", kind, double.NaN);
        said.MinHeight = 22;
        placed = new StackPanel
        {
            Children =
            {
                Section("PLACEMENT"),
                About(Row("Position", Axes(placement[0]), 26), "Where the file puts it in the model, in metres"),
                About(Row("Rotation", Axes(placement[1]), 26), "How the file turns it, in degrees: about X first, then Y, then Z"),
                About(Row("Size", Axes(placement[2]), 26), "The box around it before it's turned, in metres"),
            },
        };
        Fill([said, massRow = Row("Mass", mass), boneRow = Row("Bone", bone), placed, surfaces]);
        Show(null);
    }

    /// <summary>The bone was clicked.</summary>
    public event Action? BoneRequested;

    /// <summary>The shape shown; none while none is picked.</summary>
    internal SceneShape? Shape { get; private set; }

    /// <summary>What it says of the shape, its mass and its bone; for tests.</summary>
    internal (string Kind, string? Mass, string? Bone) Said => (kind.Text ?? "", massRow.IsVisible ? mass.Text : null, boneRow.IsVisible ? bone.Text : null);

    /// <summary>Position, rotation and size as shown, X, Y and Z of each; for tests.</summary>
    internal IReadOnlyList<string[]> Placement => placed.IsVisible ? [.. placement.Select(line => line.Select(value => value.Text ?? "").ToArray())] : [];

    /// <summary>Asks for the bone, as a click on it does.</summary>
    internal void GoToBone() => BoneRequested?.Invoke();

    /// <summary>Shows a shape; none says how to pick one.</summary>
    public void Show(SceneShape? shape)
    {
        Shape = shape;
        Present(shape?.Name);
        if (shape is null)
            return;
        Icon.IconName = CollisionPanel.IconOf(shape.Kind);
        kind.Text = shape.Says;
        mass.Text = shape.Mass is { } weighs ? $"{Number(weighs, weighs < 10 ? "0.##" : "#,0.#")} kg" : "";
        massRow.IsVisible = shape.Mass is not null;
        bone.Text = shape.Bone?.Name;
        boneRow.IsVisible = shape.Bone is not null;
        placed.IsVisible = shape.Kind != ShapeKind.Group;
        Put(placement[0], shape.Position, "0.###");
        Put(placement[1], WorldValuesStrip.EulerDegrees(shape.Rotation), "0.#");
        Put(placement[2], shape.Size, "0.###");
        surfaces.Children.Clear();
        if (shape.Surfaces.Count > 0)
            surfaces.Children.Add(Section(shape.Surfaces.Count == 1 ? "MATERIAL" : "MATERIALS"));
        foreach (SceneSurface surface in shape.Surfaces)
            surfaces.Children.Add(Material(surface));
    }

    // A material: its name, and how many faces wear it.
    private static DockPanel Material(SceneSurface surface)
    {
        TextBlock name = Line(Ui.Theme.TextRow, Ui.Theme.UiFont), faces = Line(Ui.Theme.TextFaint, Ui.Theme.MonoFont, size: Ui.Theme.SmallFontSize);
        name.Text = surface.Name;
        name.Margin = new Thickness(0, 0, 6, 0);
        faces.Text = surface.Faces > 0 ? surface.Faces.ToString("N0", CultureInfo.InvariantCulture) : "";
        if (surface.Faces > 0)
            ThemedToolTip.Set(faces, surface.Faces == 1 ? "1 face" : $"{faces.Text} faces");
        DockPanel.SetDock(faces, Dock.Right);
        return new DockPanel { Height = 22, Children = { faces, name } };
    }
}
