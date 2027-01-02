using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;

namespace Hikari;

/// <summary>
/// A few things to choose one of in a dialog, all in sight: rows in a sunken list, the one chosen raised. The arrows go
/// through them; Enter, or a double click, says it's that one. Where there's no room for them it's a <see cref="FlatComboBox"/>.
/// </summary>
public sealed class ChoiceWell : Decorator
{
    private const double RowHeight = 34;

    private readonly List<(Border Row, TextBlock Name)> rows = [];
    private int chosen;

    /// <param name="choices">Each one's name, and a picture of it if it has one.</param>
    /// <param name="most">The most in sight: with more, it scrolls.</param>
    public ChoiceWell(IReadOnlyList<(string Name, Control? Picture)> choices, int most = 8)
    {
        Focusable = true;
        var list = new StackPanel();
        foreach (var (name, picture) in choices)
            list.Children.Add(Row(name, picture));
        Child = QuestionBody.Well(list, most * RowHeight);
        Refresh();
    }

    /// <summary>Another was chosen.</summary>
    public event Action<int>? Picked;

    /// <summary>It's the one chosen: what the choice is for is to be done.</summary>
    public event Action? Accepted;

    /// <summary>The one chosen, by its place; the first to begin with.</summary>
    public int Chosen
    {
        get => chosen;
        set
        {
            if (value < 0 || value >= rows.Count || value == chosen)
                return;
            chosen = value;
            Refresh();
            rows[value].Row.BringIntoView();
            Picked?.Invoke(value);
        }
    }

    /// <summary>The rows; for tests.</summary>
    internal IReadOnlyList<Border> Rows => [.. rows.Select(each => each.Row)];

    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        if (e.Handled)
            return;
        switch (e.Key)
        {
            case Key.Up:
                Chosen--;
                break;
            case Key.Down:
                Chosen++;
                break;
            case Key.Enter:
                Accepted?.Invoke();
                break;
            default:
                return;
        }
        e.Handled = true;
    }

    private Border Row(string name, Control? picture)
    {
        int index = rows.Count;
        var text = new TextBlock { Text = name, FontFamily = Hikari.Theme.UiFont, FontSize = Hikari.Theme.FontSize, VerticalAlignment = VerticalAlignment.Center };
        var line = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 10, VerticalAlignment = VerticalAlignment.Center };
        if (picture is not null)
            line.Children.Add(picture);
        line.Children.Add(text);
        var row = new Border { Height = RowHeight, CornerRadius = Hikari.Theme.InnerCorner, Padding = new Thickness(8, 0), Child = line };
        AutomationProperties.SetName(row, name);
        row.PointerPressed += (_, e) =>
        {
            if (!e.GetCurrentPoint(row).Properties.IsLeftButtonPressed)
                return;
            Focus();
            Chosen = index;
            e.Handled = true;
            if (e.ClickCount % 2 == 0)
                Accepted?.Invoke();
        };
        row.PointerEntered += (_, _) => Refresh();
        row.PointerExited += (_, _) => Refresh();
        rows.Add((row, text));
        return row;
    }

    private void Refresh()
    {
        for (int index = 0; index < rows.Count; index++)
        {
            var (row, name) = rows[index];
            bool on = index == chosen;
            // The one chosen is raised out of the well; another under the pointer is a shade above it.
            row.Background = on ? Hikari.Theme.ChromeRaised : row.IsPointerOver ? Hikari.Theme.HoverBg : Brushes.Transparent;
            name.Foreground = on ? Hikari.Theme.Text : Hikari.Theme.TextDim;
            name.FontWeight = on ? FontWeight.Bold : FontWeight.Normal;
        }
    }
}
