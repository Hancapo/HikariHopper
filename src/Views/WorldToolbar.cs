using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Layout;
using HikariHopper.Core;
using HikariHopper.Views.Controls;

namespace HikariHopper.Views;

/// <summary>
/// The World side's toolbar. Down the left of its view, <see cref="Tools"/>: select, move, rotate and scale, and
/// under them the button that has what's selected follow the pointer. Over its top,
/// this: whether the gizmo follows the world's axes or the placement's own and whether it snaps, framing what's selected,
/// and undo and redo.
/// Each group is a strip of segments, as the model viewer's tool strip is; the tool in hand and the switches that
/// are on are pressed in. What it sets is <see cref="WorldToolSettings"/>'s.
/// </summary>
internal sealed class WorldToolbar : Border
{
    private readonly Dictionary<WorldTool, ChromeToolButton> tools = [];
    private readonly ChromeToolButton space;
    private readonly ChromeToolButton snap;
    private DropdownWindow? dropdown;
    private long closedAt;

    public WorldToolbar()
    {
        Avalonia.Controls.Documents.TextElement.SetForeground(this, Ui.Theme.Text);
        var row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6 };
        Control held = Group(Orientation.Vertical,
            Tool(WorldTool.Select, "select", "Select  W · Ctrl+click for several"),
            Tool(WorldTool.Move, "move", "Move  G"),
            Tool(WorldTool.Rotate, "rotate", "Rotate  R"),
            Tool(WorldTool.Scale, "scale", "Scale  S"));
        Place = Button("place", "Move with the pointer  G G", () => MoveRequested?.Invoke());
        Place.Height = Place.Width;
        Tools = new StackPanel { Spacing = 6, Children = { held, Group(Orientation.Vertical, Place) } };
        Avalonia.Controls.Documents.TextElement.SetForeground(Tools, Ui.Theme.Text);
        space = Button("globe", "World axes", () => WorldToolSettings.Local = !WorldToolSettings.Local);
        snap = Button("snap", "Snap to steps", () => WorldToolSettings.Snap = !WorldToolSettings.Snap);
        OptionsButton = Button("caretDown", "Snap and placement options", ToggleOptions);
        OptionsButton.Width = 20;
        OptionsButton.IconSize = 12;
        row.Children.Add(Group(Orientation.Horizontal, space, snap, OptionsButton));
        Frame = Button("frame", "Frame the selection  F", () => FrameRequested?.Invoke());
        row.Children.Add(Group(Orientation.Horizontal, Frame));
        Undo = Button("undo", "Undo  Ctrl+Z", () => UndoRequested?.Invoke());
        Redo = Button("redo", "Redo  Ctrl+Y", () => RedoRequested?.Invoke());
        row.Children.Add(Group(Orientation.Horizontal, Undo, Redo));
        Child = row;
        AttachedToVisualTree += (_, _) =>
        {
            WorldToolSettings.Changed += Refresh;
            Refresh();
        };
        DetachedFromVisualTree += (_, _) =>
        {
            WorldToolSettings.Changed -= Refresh;
            dropdown?.Close();
        };
        Refresh();
    }

    /// <summary>Asks for what's selected to follow the pointer, or to go back while it does.</summary>
    public event Action? MoveRequested;

    /// <summary>Asks for what's selected to be framed.</summary>
    public event Action? FrameRequested;

    /// <summary>Asks for the last change to be undone.</summary>
    public event Action? UndoRequested;

    /// <summary>Asks for the last change undone to be made again.</summary>
    public event Action? RedoRequested;

    /// <summary>The tools, a column of its own for the view's left: not in this row, but shown and set with it.</summary>
    public Control Tools { get; }

    /// <summary>The button that has what's selected follow the pointer; enabled while something is, and lit while it does.</summary>
    public ChromeToolButton Place { get; }

    /// <summary>Lights that button, or not.</summary>
    public void ShowMoving(bool moving) => Set(Place, moving);

    /// <summary>The button that frames what's selected; enabled while something is.</summary>
    public ChromeToolButton Frame { get; }

    /// <summary>The undo button; enabled while there's a change to undo.</summary>
    public ChromeToolButton Undo { get; }

    /// <summary>The redo button; enabled while there's a change undone to make again.</summary>
    public ChromeToolButton Redo { get; }

    /// <summary>A tool's button; for tests.</summary>
    internal ChromeToolButton ToolButton(WorldTool tool) => tools[tool];

    /// <summary>The snap switch; for tests.</summary>
    internal ChromeToolButton SnapButton => snap;

    internal ChromeToolButton OptionsButton { get; }

    internal DropdownWindow? OptionsWindow => dropdown;

    private void ToggleOptions()
    {
        if (dropdown is not null)
        {
            dropdown.Close();
            return;
        }
        // A click on the arrow may already have dismissed the window on pointer down.
        if (Ui.MotionClock.Since(closedAt).TotalMilliseconds < 400 || TopLevel.GetTopLevel(this) is not Window overlay)
            return;
        var options = new WorldSnapOptions();
        dropdown = DropdownWindow.OpenUnder(OptionsButton, options, 4);
        if (dropdown is null)
            return;
        Set(OptionsButton, true);
        overlay.PropertyChanged += OverlayChanged;
        dropdown.Closing += (_, _) => options.FinishTyping();
        dropdown.Closed += (_, _) =>
        {
            overlay.PropertyChanged -= OverlayChanged;
            dropdown = null;
            closedAt = Ui.MotionClock.Timestamp;
            Set(OptionsButton, false);
        };

        void OverlayChanged(object? sender, AvaloniaPropertyChangedEventArgs e)
        {
            if (e.Property == IsVisibleProperty && !overlay.IsVisible)
                dropdown?.Close();
        }
    }

    /// <summary>Shows the tool in hand and the switches as the settings have them.</summary>
    public void Refresh()
    {
        foreach (var (tool, button) in tools)
            Set(button, WorldToolSettings.Tool == tool);
        bool local = WorldToolSettings.Local;
        space.IconKind = local ? "space-local" : "globe";
        ThemedToolTip.Set(space, local ? "Local axes: along the object’s own. Click for the world’s" : "World axes. Click for the object’s own");
        AutomationProperties.SetName(space, local ? "Local axes" : "World axes");
        Set(space, false);
        Set(snap, WorldToolSettings.Snap);
        Set(OptionsButton, dropdown is not null);
        foreach (ChromeToolButton button in new[] { Frame, Undo, Redo })
            Set(button, false);
    }

    private ChromeToolButton Tool(WorldTool tool, string icon, string tip)
    {
        ChromeToolButton button = Button(icon, tip, () => WorldToolSettings.Tool = tool);
        // As tall as it's wide, in a column.
        button.Height = button.Width;
        tools[tool] = button;
        return button;
    }

    private ChromeToolButton Button(string icon, string tip, Action click)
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
        button.Click += (_, _) =>
        {
            // The toolbar doesn't take focus, so its other buttons won't deactivate the dropdown.
            if (button != OptionsButton)
                dropdown?.Close();
            click();
        };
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

    private static Control Group(Orientation orientation, params ChromeToolButton[] buttons)
    {
        var strip = new StackPanel { Orientation = orientation, Spacing = 1, Background = Ui.Theme.BorderHard };
        foreach (ChromeToolButton button in buttons)
            strip.Children.Add(button);
        return new RoundedClip { Radius = Ui.Theme.ControlRadius, Child = strip };
    }
}
