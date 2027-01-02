using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;

namespace Hikari;

/// <summary>
/// What's over a list in a panel: a field that narrows it by name as it's typed, and at its right buttons that act on the
/// whole list. Escape clears what's typed, and Down goes on to the list.
/// </summary>
public sealed class FilterBar : DockPanel
{
    private readonly StackPanel tools = new() { Orientation = Orientation.Horizontal, Spacing = 4, Margin = new Thickness(6, 0, 0, 0), IsVisible = false };

    /// <param name="says">What the field says while it's empty, and is called: "Filter bones".</param>
    public FilterBar(string says = "")
    {
        Margin = new Thickness(8, 6);
        Says = says;
        SetDock(tools, Dock.Right);
        Children.Add(tools);
        Children.Add(Field);
        Field.PropertyChanged += (_, e) =>
        {
            if (e.Property == TextBox.TextProperty)
                Typed?.Invoke(Field.Text ?? "");
        };
        Field.KeyDown += (_, e) =>
        {
            if (e.Key == Key.Escape && Field.Text is { Length: > 0 })
                Field.Text = "";
            else if (e.Key == Key.Down && Entered is { } enter)
                enter();
            else
                return;
            e.Handled = true;
        };
    }

    /// <summary>What's typed is another: "" for none, when all of the list shows.</summary>
    public event Action<string>? Typed;

    /// <summary>Down was pressed in the field: the keyboard goes to the list.</summary>
    public event Action? Entered;

    public FlatTextField Field { get; } = new() { Height = 26, LeadingIcon = "search" };

    /// <summary>What the field says while it's empty, and is called.</summary>
    public string Says
    {
        get => Field.PlaceholderText ?? "";
        set
        {
            Field.PlaceholderText = value;
            AutomationProperties.SetName(Field, value);
        }
    }

    /// <summary>Adds a button at the field's right: its icon, and what it does, as its tooltip and its name say it.</summary>
    public ChromeToolButton Tool(string icon, string says, Action click)
    {
        // It leaves the keyboard where it is: in the list, or the field.
        var button = new ChromeToolButton { Width = 26, Height = 26, Bordered = false, InWell = true, CornerRadius = Hikari.Theme.InnerCorner, IconKind = icon, IconSize = 14, IconThickness = 1.5, Focusable = false };
        ThemedToolTip.Set(button, says);
        AutomationProperties.SetName(button, says);
        button.Click += (_, _) => click();
        // With none of them showing, the field takes their room.
        button.PropertyChanged += (_, e) =>
        {
            if (e.Property == IsVisibleProperty)
                tools.IsVisible = tools.Children.Any(each => each.IsVisible);
        };
        tools.Children.Add(button);
        tools.IsVisible = true;
        return button;
    }
}
