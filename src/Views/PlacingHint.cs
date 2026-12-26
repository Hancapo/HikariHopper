using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Documents;
using Avalonia.Layout;
using Avalonia.Media;

namespace HikariHopper.Views;

/// <summary>What the mouse and Escape do while an object is being placed, at the foot of the world.</summary>
internal sealed class PlacingHint : Border
{
    public PlacingHint()
    {
        Background = Ui.Theme.InsetBg;
        BorderBrush = Ui.Theme.BorderHard;
        BorderThickness = new Thickness(1);
        CornerRadius = Ui.Theme.ControlCorner;
        Padding = new Thickness(12, 5);
        var row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 14 };
        foreach ((string key, string does) in new[] { ("Click", "place"), ("Wheel", "turn"), ("Esc", "stop") })
        {
            var text = new TextBlock { FontSize = Ui.Theme.FontSize, FontFamily = Ui.Theme.UiFont, VerticalAlignment = VerticalAlignment.Center };
            text.Inlines!.Add(new Run(key) { Foreground = Ui.Theme.Text, FontWeight = FontWeight.SemiBold });
            text.Inlines.Add(new Run("  " + does) { Foreground = Ui.Theme.TextDim });
            row.Children.Add(text);
        }
        Child = row;
    }
}
