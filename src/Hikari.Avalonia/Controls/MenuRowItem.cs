using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;

namespace Hikari;

/// <summary>
/// A row of a menu in a window of its own (<see cref="MenuRows"/>), laid out as <see cref="RetroMenuItem"/>: an icon cell, the
/// label, its key in faint mono. Alone, it's what an empty list or the foot of one offers.
/// </summary>
internal sealed class MenuRowItem : Border
{
    private readonly LucideIcon icon;
    private readonly TextBlock label;
    private readonly TextBlock key;
    private readonly IBrush? ink;

    /// <param name="ink">Its icon's own colour, a kind of file's; the menu's for none.</param>
    /// <param name="opens">Whether it opens a submenu (<see cref="DropdownWindow.Cascade"/>), which a chevron says.</param>
    public MenuRowItem(string iconName, string text, string shortcut, bool opens = false, IBrush? ink = null)
    {
        this.ink = ink;
        (Text, Opens) = (text, opens);
        AutomationProperties.SetName(this, text);
        Height = Hikari.Theme.MenuItemHeight;
        CornerRadius = Hikari.Theme.InnerCorner;
        Background = Brushes.Transparent;
        Cursor = new Cursor(StandardCursorType.Hand);
        icon = new LucideIcon { IconName = iconName, Width = 14, Height = 14, Weight = 1.6, Margin = new Thickness(9, 0, 0, 0), HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Center };
        key = new TextBlock { Text = shortcut, FontFamily = Hikari.Theme.MonoFont, FontSize = Hikari.Theme.SmallFontSize, Margin = new Thickness(18, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center };
        label = new TextBlock { Text = text, FontFamily = Hikari.Theme.UiFont, FontSize = Hikari.Theme.FontSize, VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis };
        DockPanel.SetDock(key, Dock.Right);
        Child = new Panel { Children = { icon, new DockPanel { Margin = new Thickness(32, 0, opens ? 26 : 10, 0), Children = { key, label } } } };
        if (opens)
            ((Panel)Child).Children.Add(new ChromeIcon { Kind = "chevron", Thickness = 1.5, Width = 12, Height = 12, Margin = new Thickness(0, 0, 8, 0), Stroke = Hikari.Theme.TextDim,
                HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Center });
        Paint();
        PointerEntered += (_, _) => Highlighted = IsEnabled;
        PointerExited += (_, _) => Highlighted = false;
        PointerReleased += (_, e) =>
        {
            if (IsEnabled && e.InitialPressMouseButton == MouseButton.Left)
                Triggered?.Invoke();
        };
        // Off, it's there to say what could be done, faded as the app's buttons that can't be used are.
        PropertyChanged += (_, e) =>
        {
            if (e.Property == IsEnabledProperty)
            {
                Opacity = IsEnabled ? 1 : ChromeToolButton.DisabledOpacity;
                Cursor = IsEnabled ? new Cursor(StandardCursorType.Hand) : Cursor.Default;
            }
        };
    }

    /// <summary>Whether its submenu is open, which keeps it lit.</summary>
    internal bool Open
    {
        get;
        set
        {
            field = value;
            Paint();
        }
    }

    /// <summary>Whether the pointer or the keyboard is on it.</summary>
    internal bool Highlighted
    {
        get;
        set
        {
            field = value;
            Paint();
        }
    }

    /// <summary>Whether it opens a submenu.</summary>
    internal bool Opens { get; }

    /// <summary>The item's label.</summary>
    public string Text { get; }

    /// <summary>The key shown beside it; "" for none.</summary>
    public string Shortcut => key.Text ?? "";

    public event Action? Triggered;

    /// <summary>Runs the item, as a click on it does, unless it's off.</summary>
    internal void Trigger()
    {
        if (IsEnabled)
            Triggered?.Invoke();
    }

    private void Paint()
    {
        bool highlighted = Open || Highlighted;
        Background = highlighted ? Hikari.Theme.HoverChrome : Brushes.Transparent;
        icon.Stroke = ink ?? (highlighted ? Hikari.Theme.Text : Hikari.Theme.TextDim);
        label.Foreground = highlighted ? Hikari.Theme.Text : Hikari.Theme.TextRow;
        key.Foreground = Hikari.Theme.TextDim;
    }
}
