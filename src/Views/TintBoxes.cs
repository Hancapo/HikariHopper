using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Media;
using HikariHopper.Core;
using HikariHopper.Views.Controls;

namespace HikariHopper.Views;

/// <summary>The tints an object can take, a box each, in bands of the colours it gives the model: a click takes one.</summary>
internal sealed class TintBoxes : UniformGrid
{
    private const int Across = 8;
    private ObjectTints tints = ObjectTints.None;
    private int selected = -1;

    public TintBoxes() => Columns = Across;

    /// <summary>Another tint was clicked: what a map says for it.</summary>
    public event Action<uint>? Picked;

    /// <summary>The tints shown.</summary>
    public ObjectTints Tints => tints;

    /// <summary>Which of them is lit; negative for none.</summary>
    public int Selected => selected;

    /// <summary>Shows some tints, and lights the one a map's value is; null for objects whose values differ.</summary>
    public void Show(ObjectTints now, uint? value)
    {
        if (!ReferenceEquals(now, tints))
        {
            tints = now;
            selected = -1;
            Children.Clear();
            Children.AddRange(now.Choices.Select(Box));
        }
        int lit = value is { } known ? now.IndexOf(known) : -1;
        if (lit == selected)
            return;
        (int before, selected) = (selected, lit);
        foreach (int at in new[] { before, lit })
            if (at >= 0)
                Ring((Border)Children[at]);
    }

    internal void Pick(int index) => Picked?.Invoke(tints.Choices[index].Value);

    private Border Box(ObjectTint tint, int index)
    {
        var bands = new Grid();
        foreach (var (colour, share) in tint.Bands)
        {
            // The thinnest can still be told.
            bands.ColumnDefinitions.Add(new ColumnDefinition(Math.Max(share, .12), GridUnitType.Star));
            var band = new Border { Background = new SolidColorBrush(Color.FromUInt32(0xFF000000 | colour)) };
            Grid.SetColumn(band, bands.Children.Count);
            bands.Children.Add(band);
        }
        var box = new Border
        {
            Height = 32, BorderThickness = new Thickness(1.5), CornerRadius = new CornerRadius(6), Padding = new Thickness(1.5), Background = Brushes.Transparent,
            Cursor = new Cursor(StandardCursorType.Hand),
            Child = new Border { CornerRadius = new CornerRadius(3), ClipToBounds = true, Child = bands },
        };
        AutomationProperties.SetName(box, $"Tint {tint.Value}");
        ThemedToolTip.Set(box, $"Tint {tint.Value}");
        box.PointerEntered += (_, _) => Ring(box);
        box.PointerExited += (_, _) => Ring(box);
        box.PointerPressed += (_, e) =>
        {
            if (!e.GetCurrentPoint(box).Properties.IsLeftButtonPressed)
                return;
            e.Handled = true;
            if (index != selected)
                Pick(index);
        };
        return box;
    }

    private void Ring(Border box) => box.BorderBrush = Children.IndexOf(box) == selected ? Ui.Theme.Accent : box.IsPointerOver ? Ui.Theme.TextFaint : Brushes.Transparent;
}
