using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Layout;
using HikariHopper.Core;
using HikariHopper.Views.Controls;

namespace HikariHopper.Views;

/// <summary>The magnet's dropdown. Placement follows a face independently of the gizmos' steps.</summary>
internal sealed class WorldSnapOptions : WorldOptions
{
    public WorldSnapOptions()
    {
        var snap = new OnOffSwitch { IsOn = WorldToolSettings.Snap, HorizontalAlignment = HorizontalAlignment.Right };
        snap.Toggled += (_, _) => WorldToolSettings.Snap = snap.IsOn;
        Row("Snap to steps", snap);
        Number("Move", WorldToolSettings.MoveStep, .01f, " m");
        Number("Rotate", WorldToolSettings.RotateStep, 1, "°");
        Number("Scale", WorldToolSettings.ScaleStep, .01f, "");
        Children.Add(new Border { Height = 1, Background = Ui.Theme.BorderHard, Margin = new Thickness(0, 4) });

        Children.Add(Label("Placement"));
        var placement = new SegmentedSwitch { Height = 26, SelectedIndex = (int)WorldToolSettings.Placement };
        placement.Sides.Add(new SwitchSide { Text = "Pivot", Label = "Pivot", Width = 60, ToolTip = "Place the pivot at the pointer and keep the object upright" });
        placement.Sides.Add(new SwitchSide { Text = "Surface", Label = "Surface", Width = 72, ToolTip = "Rest the base on the surface and follow its slope" });
        placement.Sides.Add(new SwitchSide { Text = "Connector", Label = "Connector", Width = 88, ToolTip = "Hover over a handle to align the piece. R switches ends. Scroll to twist." });
        AutomationProperties.SetName(placement, "Placement");
        Children.Add(placement);
        Grid offset = Number("Offset", WorldToolSettings.SurfaceOffset, .01f, " m");
        ThemedToolTip.Set(offset, "Distance from the surface along its normal");
        var repeat = new OnOffSwitch { IsOn = WorldToolSettings.KeepPlacing, HorizontalAlignment = HorizontalAlignment.Right };
        repeat.Toggled += (_, _) => WorldToolSettings.KeepPlacing = repeat.IsOn;
        Grid chain = Row("Keep placing", repeat);
        ThemedToolTip.Set(chain, "Preview the next copy at the open exit. This also changes Keep placing copies in Settings.");
        ShowPlacement();
        placement.SideRequested += (_, side) =>
        {
            placement.SelectedIndex = side;
            WorldToolSettings.Placement = (WorldPlacementMode)side;
            ShowPlacement();
        };

        void ShowPlacement()
        {
            chain.IsVisible = placement.SelectedIndex == (int)WorldPlacementMode.Connector;
            offset.IsVisible = !chain.IsVisible;
            offset.IsEnabled = placement.SelectedIndex == (int)WorldPlacementMode.Surface;
            offset.Opacity = offset.IsEnabled ? 1 : .45;
        }
    }}
