using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Metadata;
using Avalonia.Styling;

namespace Hikari;

/// <summary>
/// A group of a toolbar's: its buttons side by side in a sunken well, one that's on raised in it. They need only what
/// they show and how wide they are, as the well gives them the rest. Several wells are 8 px apart.
/// </summary>
public sealed class ToolWell : Border
{
    private readonly StackPanel row = new() { Orientation = Orientation.Horizontal, Spacing = 2 };
    private double toolHeight = 24, iconSize = 14;

    public ToolWell()
    {
        Padding = new Thickness(2);
        Background = Hikari.Theme.InsetBg;
        CornerRadius = Hikari.Theme.ControlCorner;
        VerticalAlignment = VerticalAlignment.Center;
        Child = row;
        Dress();
    }

    /// <summary>Its buttons, from the left.</summary>
    [Content]
    public Avalonia.Controls.Controls Tools => row.Children;

    /// <summary>How tall its buttons are: 24, 26 in a tab's own toolbar, 20 or 18 in a status bar.</summary>
    public double ToolHeight
    {
        get => toolHeight;
        set
        {
            toolHeight = value;
            Dress();
        }
    }

    /// <summary>How big their icons are.</summary>
    public double IconSize
    {
        get => iconSize;
        set
        {
            iconSize = value;
            Dress();
        }
    }

    // A style, so what a button says of itself is over it, and one inside a panel has it too.
    private void Dress()
    {
        Styles.Clear();
        Styles.Add(new Style(any => any.OfType<ChromeToolButton>())
        {
            Setters =
            {
                new Setter(HeightProperty, toolHeight),
                new Setter(MinWidthProperty, 26d),
                new Setter(VerticalAlignmentProperty, VerticalAlignment.Center),
                new Setter(ChromeToolButton.BorderedProperty, false),
                new Setter(ChromeToolButton.InWellProperty, true),
                new Setter(ChromeToolButton.CornerRadiusProperty, Hikari.Theme.InnerCorner),
                new Setter(ChromeToolButton.IconSizeProperty, iconSize),
                new Setter(ChromeToolButton.IconThicknessProperty, 1.5),
            },
        });
    }
}
