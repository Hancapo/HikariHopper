using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Immutable;

namespace Hikari;

/// <summary>
/// The frame of a list to choose one of, under or over the field it's for: rows edge to edge with a dark seam between
/// them, as the segments of a toolbar are, with no margin or shadow. The last row's own seam is its foot.
/// </summary>
internal sealed class ChoiceFrame : Border
{
    public ChoiceFrame(Control rows)
    {
        Background = Hikari.Theme.BorderHard;
        CornerRadius = Hikari.Theme.ControlCorner;
        Padding = new Thickness(1, 1, 1, 0);
        Child = new RoundedClip { Radius = Hikari.Theme.ControlRadius - 1, Child = rows };
    }
}

/// <summary>One of the things such a list has: its icon, its name and what's said of it at its right.</summary>
internal sealed class ChoiceRow : Border
{
    /// <summary>A row's height, the seam under it included.</summary>
    public const double RowHeight = 27;

    /// <summary>The seam under a row.</summary>
    public static readonly Thickness Seam = new(0, 0, 0, 1);

    private static readonly IBrush PointedFill = new ImmutableSolidColorBrush(Hikari.Theme.Lighter(Hikari.Theme.ChromeRaised.Color, 1.25));

    private readonly TextBlock name;
    private readonly TextBlock detail;
    private readonly bool chosen;

    public ChoiceRow(string text, bool chosen, string note = "", string icon = "")
    {
        (Text, this.chosen) = (text, chosen);
        Height = RowHeight;
        BorderThickness = Seam;
        BorderBrush = Hikari.Theme.BorderHard;
        Cursor = new Cursor(StandardCursorType.Hand);
        name = new TextBlock { Text = text, FontFamily = Hikari.Theme.UiFont, FontSize = Hikari.Theme.FontSize, VerticalAlignment = VerticalAlignment.Center };
        detail = new TextBlock { Text = note, FontFamily = Hikari.Theme.MonoFont, FontSize = Hikari.Theme.SmallFontSize, Margin = new Thickness(18, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center };
        DockPanel.SetDock(detail, Dock.Right);
        var row = new DockPanel { Margin = new Thickness(8, 0), Children = { detail } };
        if (icon.Length > 0)
        {
            Mark = new LucideIcon { IconName = icon, Width = 14, Height = 14, Weight = 1.6, Margin = new Thickness(0, 0, 8, 0), VerticalAlignment = VerticalAlignment.Center };
            DockPanel.SetDock(Mark, Dock.Left);
            row.Children.Add(Mark);
        }
        row.Children.Add(name);
        Child = row;
        AutomationProperties.SetName(this, text);
        PointerEntered += (_, _) => Paint();
        PointerExited += (_, _) => Paint();
        PointerReleased += (_, e) =>
        {
            if (e.InitialPressMouseButton == MouseButton.Left)
                Trigger();
        };
        Paint();
    }

    public string Text { get; }

    /// <summary>What's said of it at its right; "" for nothing.</summary>
    public string Note => detail.Text ?? "";

    /// <summary>Whether it's the one chosen now.</summary>
    public bool Chosen => chosen;

    /// <summary>It was picked.</summary>
    public event Action? Triggered;

    /// <summary>Picks it, as a click does.</summary>
    internal void Trigger() => Triggered?.Invoke();

    private LucideIcon? Mark { get; }

    /// <summary>What's behind a row: the accent on the one chosen, lighter where the pointer or the keyboard is.</summary>
    public static IBrush Fill(bool chosen, bool pointed) => chosen ? Hikari.Theme.Accent : pointed ? PointedFill : Hikari.Theme.ChromeRaised;

    private void Paint()
    {
        bool bright = chosen || IsPointerOver;
        Background = Fill(chosen, IsPointerOver);
        name.Foreground = bright ? Hikari.Theme.Text : Hikari.Theme.TextRow;
        detail.Foreground = chosen ? Hikari.Theme.Text : Hikari.Theme.TextDim;
        Mark?.Stroke = bright ? Hikari.Theme.Text : Hikari.Theme.TextDim;
    }
}
