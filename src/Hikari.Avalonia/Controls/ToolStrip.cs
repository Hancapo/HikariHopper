using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Documents;
using Avalonia.Layout;
using Avalonia.Metadata;
using Avalonia.Styling;

namespace Hikari;

/// <summary>
/// A group of tools over a 3D view: its buttons joined, each a solid segment with a dark seam between, with no panel
/// behind them. One that's on is pressed in. Several strips are 6 px apart.
/// </summary>
public sealed class ToolStrip : Border
{
    private readonly StackPanel line = new() { Orientation = Orientation.Horizontal, Spacing = 1, Background = Hikari.Theme.BorderHard };

    public ToolStrip()
    {
        // Nothing around it says what colour its letters are.
        TextElement.SetForeground(this, Hikari.Theme.Text);
        Child = new RoundedClip { Radius = Hikari.Theme.ControlRadius, Child = line };
        Styles.Add(new Style(any => any.OfType<ChromeToolButton>())
        {
            Setters =
            {
                new Setter(WidthProperty, 30d),
                new Setter(HeightProperty, 26d),
                new Setter(ChromeToolButton.BorderedProperty, false),
                new Setter(ChromeToolButton.SegmentProperty, true),
                new Setter(ChromeToolButton.CornerRadiusProperty, default(CornerRadius)),
                new Setter(ChromeToolButton.IconSizeProperty, 14d),
                new Setter(ChromeToolButton.IconThicknessProperty, 1.5),
            },
        });
    }

    /// <summary>Its buttons, from the left or the top.</summary>
    [Content]
    public Avalonia.Controls.Controls Tools => line.Children;

    /// <summary>Across, or down a side of the view.</summary>
    public Orientation Orientation
    {
        get => line.Orientation;
        set => line.Orientation = value;
    }

    /// <summary>A button for one: its icon, what it does, as its tooltip and its name say it, and what that is.</summary>
    public static ChromeToolButton Tool(string icon, string says, Action click)
    {
        var button = new ChromeToolButton { IconKind = icon };
        ThemedToolTip.Set(button, says);
        AutomationProperties.SetName(button, says);
        button.Click += (_, _) => click();
        return button;
    }
}
