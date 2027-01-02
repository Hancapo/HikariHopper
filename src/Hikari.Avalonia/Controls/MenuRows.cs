using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;

namespace Hikari;

/// <summary>
/// The rows of a menu in a window of its own (<see cref="DropdownWindow"/>), for where a <see cref="RetroMenu"/> would be
/// drawn under a 3D view: it looks and works as one. What it has is added in order; a row picked closes the menu, and the
/// one it's a submenu of, before it runs. Up, Down, Home and End move through the rows, Right and Left go into a submenu
/// and back, and Enter picks.
/// </summary>
internal sealed class MenuRows : StackPanel
{
    public MenuRows(double least = Hikari.Theme.MenuMinimumWidth)
    {
        Margin = Hikari.Theme.MenuInset;
        MinWidth = least;
    }

    /// <summary>The row the pointer or the keyboard is on.</summary>
    internal MenuRowItem? Current
    {
        get;
        private set
        {
            if (ReferenceEquals(field, value))
                return;
            field?.Highlighted = false;
            field = value;
            field?.Highlighted = true;
        }
    }

    /// <summary>What the menu is for, over its rows: a name, and a line about it.</summary>
    public void Heading(string name, string detail)
    {
        Children.Add(new StackPanel
        {
            Margin = new Thickness(10, 6, 10, 6),
            Spacing = 2,
            Children =
            {
                new TextBlock { Text = name, FontFamily = Hikari.Theme.UiFont, FontSize = Hikari.Theme.FontSize, FontWeight = FontWeight.SemiBold, Foreground = Hikari.Theme.Text },
                new TextBlock { Text = detail, FontFamily = Hikari.Theme.MonoFont, FontSize = Hikari.Theme.SmallFontSize, Foreground = Hikari.Theme.TextDim },
            },
        });
        Separator();
    }

    public void Separator() => Children.Add(new RetroMenuSeparator());

    /// <param name="key">What's said at its right: its key, or a note.</param>
    /// <param name="ink">Its icon's own colour, a kind of file's.</param>
    public MenuRowItem Item(string icon, string text, Action action, string key = "", bool enabled = true, IBrush? ink = null)
    {
        var row = new MenuRowItem(icon, text, key, ink: ink) { IsEnabled = enabled };
        row.Triggered += () =>
        {
            (TopLevel.GetTopLevel(this) as DropdownWindow)?.Whole.Close();
            action();
        };
        Add(row);
        return row;
    }

    /// <summary>A row that opens others beside it, made as it opens.</summary>
    public MenuRowItem Submenu(string icon, string text, Action<MenuRows> fill, bool enabled = true, double least = 150)
    {
        var row = new MenuRowItem(icon, text, "", opens: true) { IsEnabled = enabled };
        DropdownWindow.Cascade(this, row, () =>
        {
            var body = new MenuRows(least);
            fill(body);
            return body;
        });
        Add(row);
        return row;
    }

    private void Add(MenuRowItem row)
    {
        row.PointerMoved += (_, _) =>
        {
            Current = row;
            // The keys are this one's again, though its submenu stays until the pointer has rested off its row.
            if (TopLevel.GetTopLevel(this) is DropdownWindow { Beside.Rows: { } beside })
                beside.Current = null;
        };
        row.PointerExited += (_, _) =>
        {
            if (ReferenceEquals(Current, row))
                Current = null;
        };
        Children.Add(row);
    }

    /// <summary>A key pressed with the menu open: whether it's one of the menu's.</summary>
    internal bool HandleKey(Key key)
    {
        var window = TopLevel.GetTopLevel(this) as DropdownWindow;
        switch (key)
        {
            case Key.Down or Key.Up or Key.Home or Key.End:
                window?.Beside?.Close();
                MenuRowItem[] rows = [.. Children.OfType<MenuRowItem>().Where(row => row is { IsEnabled: true, IsVisible: true })];
                if (rows.Length == 0)
                    return true;
                int at = Array.IndexOf(rows, Current);
                Current = key switch
                {
                    Key.Home => rows[0],
                    Key.End => rows[^1],
                    Key.Down => rows[(at + 1) % rows.Length],
                    _ => rows[at <= 0 ? ^1 : at - 1],
                };
                return true;
            case Key.Enter when Current is { Opens: false } row:
                row.Trigger();
                return true;
            case Key.Enter or Key.Right when Current is { Opens: true } row:
                row.Trigger();
                window?.Beside?.Rows?.HandleKey(Key.Home);
                return true;
            case Key.Left when window?.Owner is DropdownWindow { Rows: { } under }:
                under.Current = under.Children.OfType<MenuRowItem>().FirstOrDefault(row => row.Open);
                window.Close();
                return true;
            default:
                return false;
        }
    }
}
