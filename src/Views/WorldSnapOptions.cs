using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Layout;
using HikariHopper.Core;
using HikariHopper.Views.Controls;

namespace HikariHopper.Views;

/// <summary>The magnet's dropdown. Placement follows a face independently of the gizmos' steps.</summary>
internal sealed class WorldSnapOptions : StackPanel
{
    private readonly List<ScrubField> fields = [];

    public WorldSnapOptions()
    {
        Width = 224;
        Margin = new Thickness(12);
        Spacing = 6;
        var snap = new OnOffSwitch { IsOn = WorldToolSettings.Snap, HorizontalAlignment = HorizontalAlignment.Right };
        snap.Toggled += (_, _) => WorldToolSettings.Snap = snap.IsOn;
        Row("Snap to steps", snap);
        Number("Move", WorldToolSettings.MoveStep, .01f, " m");
        Number("Rotate", WorldToolSettings.RotateStep, 1, "°");
        Number("Scale", WorldToolSettings.ScaleStep, .01f, "");
        Children.Add(new Border { Height = 1, Background = Ui.Theme.BorderHard, Margin = new Thickness(0, 4) });

        Children.Add(Label("Placement"));
        var placement = new SegmentedSwitch { Height = 26, SelectedIndex = (int)WorldToolSettings.Placement };
        placement.Sides.Add(new SwitchSide { Text = "Pivot", Label = "Pivot", Width = 110, ToolTip = "Place the pivot at the pointer and keep the object upright" });
        placement.Sides.Add(new SwitchSide { Text = "Surface", Label = "Surface", Width = 110, ToolTip = "Rest the base on the surface and follow its slope" });
        AutomationProperties.SetName(placement, "Placement");
        Children.Add(placement);
        Grid offset = Number("Offset", WorldToolSettings.SurfaceOffset, .01f, " m");
        ThemedToolTip.Set(offset, "Distance from the surface along its normal");
        ShowPlacement();
        placement.SideRequested += (_, side) =>
        {
            placement.SelectedIndex = side;
            WorldToolSettings.Placement = (WorldPlacementMode)side;
            ShowPlacement();
        };

        void ShowPlacement()
        {
            offset.IsEnabled = placement.SelectedIndex == (int)WorldPlacementMode.Surface;
            offset.Opacity = offset.IsEnabled ? 1 : .45;
        }
    }

    private Grid Number(string label, WorldToolSettings.ToolNumber setting, float step, string unit)
    {
        var field = new ScrubField([], "0.###", step, unit) { Height = 26, Limits = setting.Limits, Value = setting.Value };
        fields.Add(field);
        field.Ended += () =>
        {
            setting.Value = field.Value;
            field.Value = setting.Value;
        };
        return Row(label, field);
    }

    private Grid Row(string label, Control control)
    {
        AutomationProperties.SetName(control, label);
        var row = new Grid { ColumnDefinitions = new ColumnDefinitions("*,128") };
        row.Children.Add(Label(label));
        Grid.SetColumn(control, 1);
        row.Children.Add(control);
        Children.Add(row);
        return row;
    }

    private static TextBlock Label(string label) => new()
    {
        Text = label, FontFamily = Ui.Theme.UiFont, FontSize = Ui.Theme.FontSize,
        Foreground = Ui.Theme.TextRow, VerticalAlignment = VerticalAlignment.Center,
    };

    internal void FinishTyping()
    {
        foreach (ScrubField field in fields)
            field.FinishTyping(true);
    }
}
