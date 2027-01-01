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
/// The properties of what's picked in a model's tree, to read: its icon and name, a button that copies the name, and
/// rows under them; or, with nothing picked, how to pick something.
/// </summary>
internal abstract class DetailProperties : UserControl
{
    private const double LabelWidth = 56, LeadWidth = 76, LeadHeight = 30;

    protected LucideIcon Icon { get; } = new() { Width = 14, Height = 14, Weight = 1.6, Stroke = Hikari.Theme.Selection, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 7, 0) };
    private readonly TextBlock name = Line(Hikari.Theme.Text, Hikari.Theme.UiFont, FontWeight.Bold);
    private readonly StackPanel rows = new() { Margin = new Thickness(10, 0, 8, 8) };
    private readonly Control body;
    private readonly TextBlock none;

    protected DetailProperties(string about, string howTo)
    {
        ClipToBounds = true;
        AutomationProperties.SetName(this, about);
        Copy = new ChromeToolButton { Width = 24, Height = 24, Bordered = false, InWell = true, CornerRadius = Hikari.Theme.InnerCorner, IconKind = "copy", IconSize = 13, IconThickness = 1.5, Focusable = false };
        ThemedToolTip.Set(Copy, "Copy name");
        AutomationProperties.SetName(Copy, "Copy name");
        Copy.Click += (_, _) => CopyRequested?.Invoke();
        DockPanel.SetDock(Copy, Dock.Right);
        DockPanel.SetDock(Icon, Dock.Left);
        rows.Children.Add(new DockPanel { Height = 24, Children = { Icon, Copy, name } });
        var scroller = QuietScrollBar.In(new ScrollViewer { HorizontalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Disabled, Content = rows });
        SmoothScrolling.Attach(scroller);
        body = scroller;
        none = new TextBlock
        {
            Text = howTo, FontFamily = Hikari.Theme.UiFont, FontSize = Hikari.Theme.FontSize, Foreground = Hikari.Theme.TextDim, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(10, 6),
        };
        Content = new Panel { Children = { body, none } };
    }

    /// <summary>The button that copies the name was clicked.</summary>
    public event Action? CopyRequested;

    internal ChromeToolButton Copy { get; }

    /// <summary>The rows under the name.</summary>
    protected void Fill(IEnumerable<Control> under) => rows.Children.AddRange(under);

    /// <summary>Shows what's picked by its name; null when nothing is.</summary>
    protected void Present(string? picked)
    {
        body.IsVisible = picked is not null;
        none.IsVisible = picked is null;
        name.Text = picked ?? "";
        ThemedToolTip.Set(name, picked ?? "");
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
            TextBlock letter = Line(ObjectProperties.AxisInks[i], Hikari.Theme.MonoFont, size: Hikari.Theme.SmallFontSize);
            letter.Text = "XYZ"[i].ToString();
            letter.TextTrimming = TextTrimming.None;
            DockPanel.SetDock(letter, Dock.Left);
            values[i].HorizontalAlignment = HorizontalAlignment.Right;
            var well = new Border
            {
                Height = 22, Padding = new Thickness(5, 0), CornerRadius = Hikari.Theme.ControlCorner, Background = Hikari.Theme.InsetBg, VerticalAlignment = VerticalAlignment.Center,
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

    protected static TextBlock Section(string text)
    {
        TextBlock line = Line(Hikari.Theme.TextDim, Hikari.Theme.MonoFont, FontWeight.Bold, Hikari.Theme.CapsFontSize);
        line.Text = text;
        line.LetterSpacing = 1.2;
        line.Margin = new Thickness(0, 10, 0, 4);
        return line;
    }

    protected static TextBlock Line(IBrush ink, FontFamily font, FontWeight weight = FontWeight.Normal, double? size = null) => new()
    {
        FontFamily = font, FontSize = size ?? Hikari.Theme.FontSize, Foreground = ink, FontWeight = weight, TextTrimming = TextTrimming.CharacterEllipsis, VerticalAlignment = VerticalAlignment.Center,
    };
}
