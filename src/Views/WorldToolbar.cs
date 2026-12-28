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
/// this: whether the gizmo follows the world's axes or the placement's own and whether it snaps. At its top right,
/// <see cref="Camera"/>: the free camera, framing what's selected and how the camera moves.
/// Each group is a strip of segments, as the model viewer's tool strip is; the tool in hand and the switches that
/// are on are pressed in. What it sets is <see cref="WorldToolSettings"/>'s.
/// </summary>
internal sealed class WorldToolbar : Border
{
    private readonly Dictionary<WorldTool, ChromeToolButton> tools = [];
    private readonly ChromeToolButton space;
    private readonly ChromeToolButton snap;
    private readonly ChromeToolButton free;
    private readonly Dropdown snapOptions;
    private readonly Dropdown cameraOptions;
    private WorldCameraOptions? camera;
    private float speed = WorldToolSettings.FlySpeed.Value;

    public WorldToolbar()
    {
        Avalonia.Controls.Documents.TextElement.SetForeground(this, Ui.Theme.Text);
        var row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6 };
        Control held = Group(Orientation.Vertical,
            Tool(WorldTool.Select, "select", "Select"),
            Tool(WorldTool.Move, "move", "Move"),
            Tool(WorldTool.Rotate, "rotate", "Rotate"),
            Tool(WorldTool.Scale, "scale", "Scale"));
        Place = Button("place", "Move with the pointer", () => MoveRequested?.Invoke());
        Place.Height = Place.Width;
        Tools = new StackPanel { Spacing = 6, Children = { held, Group(Orientation.Vertical, Place) } };
        Avalonia.Controls.Documents.TextElement.SetForeground(Tools, Ui.Theme.Text);
        space = Button("globe", "World axes", () => WorldToolSettings.Local = !WorldToolSettings.Local);
        snap = Button("snap", "Snap to steps", () => WorldToolSettings.Snap = !WorldToolSettings.Snap);
        OptionsButton = Button("caretDown", "Snap and placement options", () => snapOptions!.Toggle());
        snapOptions = new Dropdown(OptionsButton, () => new WorldSnapOptions());
        row.Children.Add(Group(Orientation.Horizontal, space, snap, OptionsButton));
        Frame = Button("frame", "Frame the selection", () => FrameRequested?.Invoke());
        free = Button("camera", "Free camera", () => WorldToolSettings.FreeCamera = !WorldToolSettings.FreeCamera);
        free.IconSize = 16;
        CameraOptionsButton = Button("caretDown", "Camera options", () => cameraOptions!.Toggle());
        cameraOptions = new Dropdown(CameraOptionsButton, () =>
        {
            camera = new WorldCameraOptions(speed);
            camera.SpeedEdited += value => SpeedEdited?.Invoke(value);
            return camera;
        });
        Camera = Group(Orientation.Horizontal, free, Frame, CameraOptionsButton);
        Avalonia.Controls.Documents.TextElement.SetForeground(Camera, Ui.Theme.Text);
        Child = row;
        AttachedToVisualTree += (_, _) =>
        {
            WorldToolSettings.Changed += Refresh;
            Refresh();
        };
        DetachedFromVisualTree += (_, _) =>
        {
            WorldToolSettings.Changed -= Refresh;
            CloseDropdowns();
        };
        Refresh();
    }

    /// <summary>Asks for what's selected to follow the pointer, or to go back while it does.</summary>
    public event Action? MoveRequested;

    /// <summary>Asks for what's selected to be framed.</summary>
    public event Action? FrameRequested;

    /// <summary>The camera's speed was dragged or typed, in metres a second.</summary>
    public event Action<float>? SpeedEdited;

    /// <summary>The camera's buttons, a strip of its own for the view's top right: not in this row, but shown and set with it.</summary>
    public Control Camera { get; }

    /// <summary>Shows how fast the camera flies, as the wheel changes it.</summary>
    public void ShowSpeed(float value)
    {
        speed = value;
        camera?.ShowSpeed(value);
    }

    /// <summary>The tools, a column of its own for the view's left: not in this row, but shown and set with it.</summary>
    public Control Tools { get; }

    /// <summary>The button that has what's selected follow the pointer; enabled while something is, and lit while it does.</summary>
    public ChromeToolButton Place { get; }

    /// <summary>Lights that button, or not.</summary>
    public void ShowMoving(bool moving) => Set(Place, moving);

    /// <summary>The button that frames what's selected; enabled while something is.</summary>
    public ChromeToolButton Frame { get; }

    /// <summary>A tool's button; for tests.</summary>
    internal ChromeToolButton ToolButton(WorldTool tool) => tools[tool];

    /// <summary>The snap switch; for tests.</summary>
    internal ChromeToolButton SnapButton => snap;

    internal ChromeToolButton OptionsButton { get; }

    internal DropdownWindow? OptionsWindow => snapOptions.Window;

    /// <summary>The free camera's switch; for tests.</summary>
    internal ChromeToolButton FreeButton => free;

    internal ChromeToolButton CameraOptionsButton { get; }

    internal DropdownWindow? CameraOptionsWindow => cameraOptions.Window;

    private void CloseDropdowns(ChromeToolButton? but = null)
    {
        if (but != OptionsButton)
            snapOptions.Window?.Close();
        if (but != CameraOptionsButton)
            cameraOptions.Window?.Close();
    }

    // An arrow of the toolbar's and what it opens under it.
    private sealed class Dropdown
    {
        private readonly ChromeToolButton button;
        private readonly Func<WorldOptions> make;
        private long closedAt;

        public Dropdown(ChromeToolButton button, Func<WorldOptions> make)
        {
            (this.button, this.make) = (button, make);
            button.Width = 20;
            button.IconSize = 12;
        }

        public DropdownWindow? Window { get; private set; }

        public void Toggle()
        {
            if (Window is not null)
            {
                Window.Close();
                return;
            }
            // A click on the arrow may already have dismissed the window on pointer down.
            if (Ui.MotionClock.Since(closedAt).TotalMilliseconds < 400 || TopLevel.GetTopLevel(button) is not Window overlay)
                return;
            WorldOptions options = make();
            Window = DropdownWindow.OpenUnder(button, options, 4);
            if (Window is null)
                return;
            Set(button, true);
            overlay.PropertyChanged += OverlayChanged;
            Window.Closing += (_, _) => options.FinishTyping();
            Window.Closed += (_, _) =>
            {
                overlay.PropertyChanged -= OverlayChanged;
                Window = null;
                closedAt = Ui.MotionClock.Timestamp;
                Set(button, false);
            };

            void OverlayChanged(object? sender, AvaloniaPropertyChangedEventArgs e)
            {
                if (e.Property == IsVisibleProperty && !overlay.IsVisible)
                    Window?.Close();
            }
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
        Set(OptionsButton, OptionsWindow is not null);
        Set(free, WorldToolSettings.FreeCamera);
        Set(CameraOptionsButton, CameraOptionsWindow is not null);
        Set(Frame, false);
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
        AutomationProperties.SetName(button, tip);
        button.Click += (_, _) =>
        {
            // The toolbar doesn't take focus, so its other buttons won't deactivate a dropdown.
            CloseDropdowns(but: button);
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
