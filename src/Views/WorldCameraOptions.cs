using Avalonia.Controls;
using HikariHopper.Core;
using HikariHopper.Views.Controls;

namespace HikariHopper.Views;

/// <summary>The camera's dropdown: how the mouse turns the free camera, and how fast it flies.</summary>
internal sealed class WorldCameraOptions : WorldOptions
{
    // What the slider spans, in metres a second: the wheel and typing go further.
    private const float Slowest = 1, Fastest = 1000;

    private readonly ScrubField speed;

    public WorldCameraOptions(float flying)
    {
        var look = new SegmentedSwitch { Height = 26, SelectedIndex = WorldToolSettings.LookAlways ? 1 : 0 };
        look.Sides.Add(new SwitchSide { Text = "Drag", Label = "Drag", Width = 60, ToolTip = "Hold a mouse button to look around" });
        look.Sides.Add(new SwitchSide
        {
            Text = "Always", Label = "Always", Width = 68,
            ToolTip = "Look around without holding a button, and click what’s at the crosshair. Esc gives the pointer back; a click on the view takes it again.",
        });
        look.SideRequested += (_, side) =>
        {
            look.SelectedIndex = side;
            WorldToolSettings.LookAlways = side == 1;
        };
        Grid row = Row("Mouse look", look);
        // Only the free camera's.
        row.IsEnabled = WorldToolSettings.FreeCamera;
        row.Opacity = row.IsEnabled ? 1 : .45;
        speed = new ScrubField([], "0.#", 1, " m/s", (Slowest, Fastest)) { Height = 26, Logarithmic = true, Value = flying };
        speed.Edited += (value, _) => SpeedEdited?.Invoke(value);
        Row("Speed", speed);
    }

    /// <summary>The speed was dragged or typed, in metres a second.</summary>
    public event Action<float>? SpeedEdited;

    /// <summary>Shows how fast it flies now.</summary>
    public void ShowSpeed(float value) => speed.Value = value;
}
