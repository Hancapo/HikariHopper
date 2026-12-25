using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Layout;
using HikariHopper.Core;
using HikariHopper.Views.Controls;

namespace HikariHopper.Views;

/// <summary>
/// The World side's toolbar, over the top of its view (mockup C): the tools (select, move, rotate, scale), whether the
/// gizmo follows the world's axes or the placement's own and whether it snaps, framing what's selected, undo and redo,
/// and the shelf of the game's objects, for a game that lists them. Each group is a strip of segments, as the model viewer's tool strip is; the tool in hand and the switches that
/// are on are pressed in. What it sets is <see cref="WorldToolSettings"/>'s.
/// </summary>
internal sealed class WorldToolbar : Border
{
    private readonly Dictionary<WorldTool, ChromeToolButton> tools = [];
    private readonly ChromeToolButton space;
    private readonly ChromeToolButton snap;
    private readonly Control objects;

    public WorldToolbar()
    {
        Avalonia.Controls.Documents.TextElement.SetForeground(this, Ui.Theme.Text);
        var row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6 };
        row.Children.Add(Group(
            Tool(WorldTool.Select, "select", "Select  1"),
            Tool(WorldTool.Move, "move", "Move  2"),
            Tool(WorldTool.Rotate, "rotate", "Rotate  3"),
            Tool(WorldTool.Scale, "scale", "Scale  4")));
        space = Button("globe", "World axes", () => WorldToolSettings.Local = !WorldToolSettings.Local);
        snap = Button("snap", "Snap", () => WorldToolSettings.Snap = !WorldToolSettings.Snap);
        row.Children.Add(Group(space, snap));
        Frame = Button("frame", "Frame the selection  F", () => FrameRequested?.Invoke());
        row.Children.Add(Group(Frame));
        Undo = Button("undo", "Undo  Ctrl+Z", () => UndoRequested?.Invoke());
        Redo = Button("redo", "Redo  Ctrl+Y", () => RedoRequested?.Invoke());
        row.Children.Add(Group(Undo, Redo));
        Objects = Button("objects", "Objects  O", () => WorldToolSettings.Objects = !WorldToolSettings.Objects);
        objects = Group(Objects);
        objects.IsVisible = false;
        row.Children.Add(objects);
        Child = row;
        AttachedToVisualTree += (_, _) =>
        {
            WorldToolSettings.Changed += Refresh;
            Refresh();
        };
        DetachedFromVisualTree += (_, _) => WorldToolSettings.Changed -= Refresh;
        Refresh();
    }

    /// <summary>Asks for what's selected to be framed.</summary>
    public event Action? FrameRequested;

    /// <summary>Asks for the last change to be undone.</summary>
    public event Action? UndoRequested;

    /// <summary>Asks for the last change undone to be made again.</summary>
    public event Action? RedoRequested;

    /// <summary>The button that frames what's selected; enabled while something is.</summary>
    public ChromeToolButton Frame { get; }

    /// <summary>The undo button; enabled while there's a change to undo.</summary>
    public ChromeToolButton Undo { get; }

    /// <summary>The redo button; enabled while there's a change undone to make again.</summary>
    public ChromeToolButton Redo { get; }

    /// <summary>The switch of the shelf of objects; there for a game that lists them (<see cref="HasObjects"/>).</summary>
    public ChromeToolButton Objects { get; }

    /// <summary>Whether the world's game lists its objects.</summary>
    public bool HasObjects
    {
        get => objects.IsVisible;
        set => objects.IsVisible = value;
    }

    /// <summary>A tool's button; for tests.</summary>
    internal ChromeToolButton ToolButton(WorldTool tool) => tools[tool];

    /// <summary>The World/Local switch; for tests.</summary>
    internal ChromeToolButton SpaceButton => space;

    /// <summary>The snap switch; for tests.</summary>
    internal ChromeToolButton SnapButton => snap;

    /// <summary>Shows the tool in hand and the switches as the settings have them.</summary>
    public void Refresh()
    {
        foreach (var (tool, button) in tools)
            Set(button, WorldToolSettings.Tool == tool);
        bool local = WorldToolSettings.Local;
        space.IconKind = local ? "space-local" : "globe";
        ThemedToolTip.Set(space, local ? "Local axes" : "World axes");
        AutomationProperties.SetName(space, local ? "Local axes" : "World axes");
        Set(space, false);
        Set(snap, WorldToolSettings.Snap);
        Set(Objects, WorldToolSettings.Objects);
        foreach (ChromeToolButton button in new[] { Frame, Undo, Redo })
            Set(button, false);
    }

    private ChromeToolButton Tool(WorldTool tool, string icon, string tip)
    {
        ChromeToolButton button = Button(icon, tip, () => WorldToolSettings.Tool = tool);
        tools[tool] = button;
        return button;
    }

    private static ChromeToolButton Button(string icon, string tip, Action click)
    {
        var button = new ChromeToolButton
        {
            Width = 30,
            Height = 26,
            Bordered = false,
            Segment = true,
            CornerRadius = new CornerRadius(0),
            IconKind = icon,
            IconSize = 14,
            IconThickness = 1.5,
        };
        ToolTip.SetShowOnDisabled(button, true);
        ThemedToolTip.Set(button, tip);
        AutomationProperties.SetName(button, tip.Split("  ")[0]);
        button.Click += (_, _) => click();
        button.PropertyChanged += (_, e) =>
        {
            if (e.Property == IsEnabledProperty)
                Set(button, button.Sunken);
        };
        return button;
    }

    // Pressed in while on, as the model viewer's tool strip shows its switches; a disabled one in its own grey.
    private static void Set(ChromeToolButton button, bool on)
    {
        button.Sunken = on && button.IsEnabled;
        if (button.IsEnabled)
            button.Foreground = on ? Ui.Theme.Text : Ui.Theme.TextDim;
        else
            button.ClearValue(TemplatedControl.ForegroundProperty);
    }

    private static Control Group(params ChromeToolButton[] buttons)
    {
        var strip = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 1, Background = Ui.Theme.BorderHard };
        foreach (ChromeToolButton button in buttons)
            strip.Children.Add(button);
        return new RoundedClip { Radius = Ui.Theme.ControlRadius, Child = strip };
    }
}
