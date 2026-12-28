using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Layout;
using HikariHopper.Core;

namespace HikariHopper.Views;

/// <summary>What a dropdown of the World side's toolbar holds: rows of a name and its control.</summary>
internal abstract class WorldOptions : StackPanel
{
    private readonly List<ScrubField> fields = [];

    protected WorldOptions()
    {
        Width = 224;
        Margin = new Thickness(12);
        Spacing = 6;
    }

    protected Grid Number(string label, WorldToolSettings.ToolNumber setting, float step, string unit)
    {
        var field = new ScrubField([], "0.###", step, unit) { Height = 26, Limits = setting.Limits, Value = setting.Value };
        field.Ended += () =>
        {
            setting.Value = field.Value;
            field.Value = setting.Value;
        };
        return Row(label, field);
    }

    protected Grid Row(string label, Control control)
    {
        if (control is ScrubField field)
            fields.Add(field);
        AutomationProperties.SetName(control, label);
        var row = new Grid { ColumnDefinitions = new ColumnDefinitions("*,128") };
        row.Children.Add(Label(label));
        Grid.SetColumn(control, 1);
        row.Children.Add(control);
        Children.Add(row);
        return row;
    }

    protected static TextBlock Label(string label) => new()
    {
        Text = label, FontFamily = Ui.Theme.UiFont, FontSize = Ui.Theme.FontSize,
        Foreground = Ui.Theme.TextRow, VerticalAlignment = VerticalAlignment.Center,
    };

    /// <summary>Keeps what's being typed, as the dropdown closes.</summary>
    internal void FinishTyping()
    {
        foreach (ScrubField field in fields)
            field.FinishTyping(true);
    }
}
