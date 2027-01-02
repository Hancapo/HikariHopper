using System.Globalization;
using System.Numerics;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Hikari;

namespace HikariHopper.Views;

/// <summary>
/// The properties of what's picked in a model's tree, under the tree: an <see cref="InspectorSheet"/>, its rows on a line
/// each, as they share the panel; or, with nothing picked, how to pick something.
/// </summary>
internal abstract class DetailProperties : UserControl
{
    private const double LabelWidth = 56, LeadWidth = 76, LeadHeight = 30;

    private readonly TextBlock none;

    protected DetailProperties(string about, string howTo, string icon, IBrush ink)
    {
        ClipToBounds = true;
        AutomationProperties.SetName(this, about);
        Sheet = new InspectorSheet(icon, ink);
        Sheet.Body.Children.Add(new Border { Height = 8 });
        none = new TextBlock
        {
            Text = howTo, FontFamily = Hikari.Theme.UiFont, FontSize = Hikari.Theme.FontSize, Foreground = Hikari.Theme.TextDim, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(14, 8),
        };
        Content = new Panel { Children = { Sheet, none } };
    }

    /// <summary>Its name, what can be done to it, and its rows.</summary>
    internal InspectorSheet Sheet { get; }

    /// <summary>Adds a button of what can be done to it. It leaves the keyboard in the tree.</summary>
    protected ChromeToolButton Tool(string icon, string says, Action click)
    {
        ChromeToolButton button = Sheet.Tool(icon, says, click);
        button.Focusable = false;
        return button;
    }

    /// <summary>The rows under the name.</summary>
    protected void Fill(IEnumerable<Control> under) => Sheet.Body.Children.AddRange(under);

    /// <summary>Shows what's picked by its name, and what it's in; null when nothing is.</summary>
    protected void Present(string? picked, string where = "")
    {
        Sheet.IsVisible = picked is not null;
        none.IsVisible = picked is null;
        (Sheet.Title, Sheet.Where) = (picked ?? "", where);
    }

    protected static Control About(Control row, string says)
    {
        ThemedToolTip.Set(row, says);
        return row;
    }

    /// <summary>The three values <see cref="Axes"/> shows.</summary>
    protected static TextBlock[] Values() => [.. Enumerable.Range(0, 3).Select(_ => Line(Hikari.Theme.TextRow, Hikari.Theme.MonoFont, size: Hikari.Theme.SmallFontSize))];

    protected static void Put(TextBlock[] into, Vector3 value, string format)
    {
        for (int i = 0; i < 3; i++)
            into[i].Text = Number(value[i], format);
    }

    // As a person writes it: with a true minus, and never minus nought.
    protected static string Number(float value, string format)
    {
        string text = value.ToString(format, CultureInfo.InvariantCulture);
        return text.TrimStart('-').All(each => each is '0' or '.') ? "0" : text.Replace('-', '−');
    }

    // The three axes' values in wells, each led by its letter in its colour.
    protected static Grid Axes(TextBlock[] values)
    {
        var grid = new Grid { ColumnDefinitions = new ColumnDefinitions("*,*,*"), ColumnSpacing = 4 };
        for (int i = 0; i < 3; i++)
        {
            TextBlock letter = Line(Hikari.Theme.AxisInks[i], Hikari.Theme.MonoFont, size: Hikari.Theme.SmallFontSize);
            letter.Text = "XYZ"[i].ToString();
            letter.TextTrimming = TextTrimming.None;
            DockPanel.SetDock(letter, Dock.Left);
            values[i].HorizontalAlignment = HorizontalAlignment.Right;
            var well = new Border
            {
                Height = Hikari.Theme.ButtonHeight, Padding = new Thickness(5, 0), CornerRadius = Hikari.Theme.ControlCorner, Background = Hikari.Theme.InsetBg, VerticalAlignment = VerticalAlignment.Center,
                Child = new DockPanel { Children = { letter, values[i] } },
            };
            Grid.SetColumn(well, i);
            grid.Children.Add(well);
        }
        return grid;
    }

    protected static Grid Row(string label, Control value, double height = 22)
    {
        var grid = new Grid { ColumnDefinitions = [new ColumnDefinition(LabelWidth, GridUnitType.Pixel), new ColumnDefinition(1, GridUnitType.Star)], Height = height, Background = Brushes.Transparent };
        TextBlock about = Line(Hikari.Theme.TextDim, Hikari.Theme.UiFont);
        about.Text = label;
        if (double.IsNaN(height))
        {
            about.VerticalAlignment = VerticalAlignment.Top;
            about.Margin = new Thickness(0, 3, 0, 0);
        }
        Grid.SetColumn(value, 1);
        grid.Children.Add(about);
        grid.Children.Add(value);
        return grid;
    }

    // A row: its icon and what it's called, dim, and its value.
    protected static (Control Row, LucideIcon Icon) Lead(string icon, string label, Control value)
    {
        var mark = new LucideIcon { Width = 14, Height = 14, Weight = 1.5, IconName = icon, Stroke = Hikari.Theme.TextDim, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 7, 0) };
        TextBlock about = Line(Hikari.Theme.TextDim, Hikari.Theme.UiFont);
        about.Text = label;
        DockPanel.SetDock(mark, Dock.Left);
        var grid = new Grid { ColumnDefinitions = [new ColumnDefinition(LeadWidth, GridUnitType.Pixel), new ColumnDefinition(1, GridUnitType.Star)], Height = LeadHeight, Background = Brushes.Transparent };
        Grid.SetColumn(value, 1);
        grid.Children.Add(new DockPanel { Children = { mark, about } });
        grid.Children.Add(value);
        return (grid, mark);
    }

    protected static SectionHeading Section(string text) => new() { Text = text, Margin = new Thickness(0, 10, 0, 4) };

    protected static TextBlock Line(IBrush ink, FontFamily font, FontWeight weight = FontWeight.Normal, double? size = null) => new()
    {
        FontFamily = font, FontSize = size ?? Hikari.Theme.FontSize, Foreground = ink, FontWeight = weight, TextTrimming = TextTrimming.CharacterEllipsis, VerticalAlignment = VerticalAlignment.Center,
    };
}
