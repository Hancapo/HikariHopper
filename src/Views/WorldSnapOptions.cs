using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Layout;
using HikariHopper.Core;
using HikariHopper.Views.Controls;

namespace HikariHopper.Views;

/// <summary>The magnet's dropdown for the gizmos' snap increments.</summary>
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
