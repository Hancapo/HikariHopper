using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Styling;
using HikariHopper.Core;
using HikariHopper.Views.Controls;

namespace HikariHopper.Views;

/// <summary>What the Inspector's sheets are made of: sections, rows, fields and buttons, the same for all of them.</summary>
internal static class InspectorParts
{
    internal const double HeaderHeight = 54;

    internal static Thickness HeaderPadding { get; } = new(14, 0, 8, 0);

    /// <summary>What's shown, over what's said of it: its icon, its name over what it is or where, and what can be done to it.</summary>
    internal static DockPanel Header(string icon, IBrush ink, TextBlock name, TextBlock where, params Control[] buttons)
    {
        LucideIcon mark = Icon(icon, 15);
        mark.Stroke = ink;
        mark.Margin = new Thickness(0, 0, 10, 0);
        DockPanel.SetDock(mark, Dock.Left);
        var can = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 2, VerticalAlignment = VerticalAlignment.Center };
        can.Children.AddRange(buttons);
        DockPanel.SetDock(can, Dock.Right);
        return new DockPanel
        {
            Children = { mark, can, new StackPanel { Spacing = 2, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 8, 0), Children = { name, where } } },
        };
    }

    /// <summary>A flag's check box, by the game's own name for it or by what it does.</summary>
    internal static SquareCheckBox CheckOf(MapFlag flag, bool exact)
    {
        var box = new SquareCheckBox { Text = exact ? flag.Exact : flag.Name, Height = 26, Padding = new Thickness(0), HorizontalAlignment = HorizontalAlignment.Stretch };
        if (exact)
            (box.FontFamily, box.FontSize) = (Ui.Theme.MonoFont, Ui.Theme.SmallFontSize);
        if (flag.Tip.Length > 0)
            ThemedToolTip.Set(box, flag.Tip);
        return box;
    }

    /// <summary>What scrolls under the header.</summary>
    internal static ScrollViewer Scroller(StackPanel content)
    {
        // The scrollbar's gutter is the rest of the right one.
        content.Margin = new Thickness(14, 0, 14 - Ui.Theme.ScrollbarWidth, 14);
        var scroller = new ScrollViewer { HorizontalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Disabled, Content = content };
        if (Application.Current?.TryGetResource("QuietScrollViewer", null, out object? theme) == true)
            scroller.Theme = (ControlTheme)theme!;
        SmoothScrolling.Attach(scroller);
        return scroller;
    }

    // Fields side by side, as wide as each other.
    internal static Grid Fields(params IReadOnlyList<ScrubField> boxes)
    {
        var grid = new Grid { ColumnSpacing = 4 };
        for (int i = 0; i < boxes.Count; i++)
        {
            grid.ColumnDefinitions.Add(new ColumnDefinition(1, GridUnitType.Star));
            Grid.SetColumn(boxes[i], i);
            grid.Children.Add(boxes[i]);
        }
        return grid;
    }

    internal static Grid Row(string label, Control value, double width = 142)
    {
        var grid = new Grid { ColumnDefinitions = new ColumnDefinitions { new(1, GridUnitType.Star), new(width, GridUnitType.Pixel) }, Height = 26, Margin = new Thickness(0, 6, 0, 0) };
        TextBlock text = Line(Ui.Theme.UiFont, Ui.Theme.FontSize, Ui.Theme.TextDim);
        text.Text = label;
        Grid.SetColumn(value, 1);
        grid.Children.Add(text);
        grid.Children.Add(value);
        return grid;
    }

    // A value that's only read: no well, so it doesn't look like one to type in; the parent's has its link.
    internal static Border Well(Control child) => new() { Height = 26, Padding = new Thickness(8, 0), Background = Brushes.Transparent, Child = child };

    internal static WholeNumberField Whole(string label, string tip, Action<uint> edited)
    {
        var field = new WholeNumberField { Height = 26, CornerRadius = Ui.Theme.InnerCorner, FontSize = Ui.Theme.SmallFontSize, Foreground = Ui.Theme.TextRow };
        AutomationProperties.SetName(field, label);
        if (tip.Length > 0)
            ThemedToolTip.Set(field, tip);
        field.Edited += edited;
        return field;
    }

    // Names as the game's files have them; one that isn't known, by its hash.
    internal static string? NameWrong(string name) =>
        name.All(letter => char.IsAsciiLetterOrDigit(letter) || letter is '_' or '-' or '@' or '+' or '.' or '!') ? null : "It can’t have this name";

    internal static KeptTextField Kept(string label, Func<string, string?>? check = null)
    {
        var field = new KeptTextField { Height = 26, CornerRadius = Ui.Theme.InnerCorner, FontFamily = Ui.Theme.MonoFont, FontSize = Ui.Theme.SmallFontSize, Foreground = Ui.Theme.TextRow, Check = check };
        AutomationProperties.SetName(field, label);
        return field;
    }

    internal static TextBlock Section(string text)
    {
        TextBlock line = Line(Ui.Theme.UiFont, Ui.Theme.SmallFontSize, Ui.Theme.TextDim, FontWeight.Bold);
        line.Text = text;
        line.LetterSpacing = .8;
        line.Margin = new Thickness(0, 16, 0, 2);
        return line;
    }

    internal static TextBlock Caption(string text)
    {
        TextBlock line = Line(Ui.Theme.UiFont, Ui.Theme.FontSize, Ui.Theme.TextDim);
        line.Text = text;
        line.Margin = new Thickness(0, 8, 0, 4);
        return line;
    }

    internal static TextBlock Text(string text) => new()
    {
        Text = text, FontFamily = Ui.Theme.UiFont, FontSize = Ui.Theme.FontSize, Foreground = Ui.Theme.TextDim, TextWrapping = TextWrapping.Wrap,
    };

    internal static TextBlock Line(FontFamily font, double size, IBrush ink, FontWeight weight = FontWeight.Normal, string text = "") => new()
    {
        Text = text, FontFamily = font, FontSize = size, Foreground = ink, FontWeight = weight, TextTrimming = Ui.Theme.NameTrimming, VerticalAlignment = VerticalAlignment.Center,
    };

    internal static LucideIcon Icon(string icon, double size) => new()
    {
        IconName = icon, Width = size, Height = size, Weight = 1.6, Stroke = Ui.Theme.TextDim, VerticalAlignment = VerticalAlignment.Center, IsHitTestVisible = false,
    };

    // A button with its icon over it.
    internal static Panel With(ChromeToolButton button, string icon)
    {
        LucideIcon mark = Icon(icon, 15);
        mark.HorizontalAlignment = HorizontalAlignment.Center;
        button.PropertyChanged += (_, e) =>
        {
            if (e.Property == InputElement.IsEnabledProperty)
                mark.Opacity = button.IsEnabled ? 1 : .4;
        };
        return new Panel { Children = { button, mark } };
    }

    internal static ChromeToolButton Button(string tip, Action click)
    {
        var button = new ChromeToolButton { Width = 28, Height = 28, Bordered = false, CornerRadius = Ui.Theme.ControlCorner };
        ThemedToolTip.Set(button, tip);
        AutomationProperties.SetName(button, tip);
        button.Click += (_, _) => click();
        return button;
    }
}

/// <summary>A section of the Inspector's that folds, under a line: a click on its heading opens it, and it's left so.</summary>
internal sealed class InspectorFold : StackPanel
{
    // Those open, by name: kept as they were last left.
    private static readonly HashSet<string> Opened = [];

    private readonly string name;
    private readonly Control content;
    private readonly LucideIcon chevron = InspectorParts.Icon("chevron-right", 13);
    private readonly TextBlock note = InspectorParts.Line(Ui.Theme.MonoFont, Ui.Theme.SmallFontSize, Ui.Theme.TextDim);

    /// <param name="value">What's at the heading's right in place of a note: a field, seen folded too.</param>
    public InspectorFold(string name, Control content, Control? value = null)
    {
        (this.name, this.content) = (name, content);
        TextBlock title = InspectorParts.Line(Ui.Theme.UiFont, Ui.Theme.FontSize, Ui.Theme.Text);
        title.Text = name;
        chevron.Margin = new Thickness(0, 0, 10, 0);
        DockPanel.SetDock(chevron, Dock.Left);
        Control right = value ?? note;
        DockPanel.SetDock(right, Dock.Right);
        var heading = new Border
        {
            Height = 38,
            BorderBrush = Ui.Theme.BorderHard,
            BorderThickness = new Thickness(0, 1, 0, 0),
            Background = Brushes.Transparent,
            Cursor = new Cursor(StandardCursorType.Hand),
            Child = new DockPanel { Children = { chevron, right, title } },
        };
        AutomationProperties.SetName(heading, name);
        heading.PointerPressed += (_, e) =>
        {
            if (!e.GetCurrentPoint(heading).Properties.IsLeftButtonPressed)
                return;
            IsOpen = !IsOpen;
            e.Handled = true;
        };
        content.Margin = new Thickness(0, value is null ? -6 : 0, 0, 14);
        Children.Add(heading);
        Children.Add(content);
        IsOpen = Opened.Contains(name);
    }

    public bool IsOpen
    {
        get => content.IsVisible;
        set
        {
            content.IsVisible = value;
            chevron.IconName = value ? "chevron-down" : "chevron-right";
            if (value)
                Opened.Add(name);
            else
                Opened.Remove(name);
        }
    }

    /// <summary>What's said at the heading's right.</summary>
    public string Note
    {
        get => note.Text ?? "";
        set => note.Text = value;
    }
}
