using Avalonia;
using Avalonia.Controls;

namespace Hikari;

/// <summary>A tooltip in the app's own look: the raised chrome with a hairline border, like its menus.</summary>
public static class ThemedToolTip
{
    public static ToolTip Create(string text) => new()
    {
        Content = new TextBlock
        {
            Text = text,
            Foreground = Hikari.Theme.Text,
            FontFamily = Hikari.Theme.UiFont,
            FontSize = Hikari.Theme.FontSize,
            TextWrapping = Avalonia.Media.TextWrapping.Wrap,
        },
        Background = Hikari.Theme.ChromeRaised,
        BorderBrush = Hikari.Theme.Border,
        BorderThickness = new Thickness(1),
        CornerRadius = Hikari.Theme.ControlCorner,
        Padding = new Thickness(8, 5),
        MaxWidth = 360,
    };

    /// <summary>Gives <paramref name="control"/> a themed tooltip.</summary>
    public static void Set(Control control, string text) => ToolTip.SetTip(control, Create(text));
}
