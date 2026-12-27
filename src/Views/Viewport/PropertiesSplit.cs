using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;

namespace HikariHopper.Views;

/// <summary>How tall the properties are, as they were last left, in every list that shares it.</summary>
internal sealed class PropertiesHeight(double height)
{
    public double Value { get; set; } = height;
}

/// <summary>A list, and under it the properties of what's picked in it: the line between them is dragged to give either more room.</summary>
internal sealed class PropertiesSplit : DockPanel
{
    private readonly Control properties;
    private readonly PropertiesHeight height;
    private double? dragged;

    public PropertiesSplit(Control tools, Control list, Control properties, PropertiesHeight height)
    {
        this.properties = properties;
        this.height = height;
        // The line, with a grip at its middle.
        Divider = new Border
        {
            Height = 11,
            Background = Brushes.Transparent,
            Cursor = new Cursor(StandardCursorType.SizeNorthSouth),
            Child = new Panel
            {
                Children =
                {
                    new Border { Height = 1, Background = Ui.Theme.BorderHard, VerticalAlignment = VerticalAlignment.Center },
                    new Border
                    {
                        Width = 24, Height = 3, CornerRadius = new CornerRadius(1.5), Background = Ui.Theme.TextFaint,
                        HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center,
                    },
                },
            },
        };
        Divider.PointerPressed += (_, e) =>
        {
            if (!e.GetCurrentPoint(Divider).Properties.IsLeftButtonPressed)
                return;
            dragged = e.GetPosition(this).Y + properties.Height;
            e.Pointer.Capture(Divider);
            e.Handled = true;
        };
        Divider.PointerMoved += (_, e) =>
        {
            if (dragged is { } foot)
                Resize(foot - e.GetPosition(this).Y);
        };
        Divider.PointerReleased += (_, e) =>
        {
            dragged = null;
            e.Pointer.Capture(null);
        };
        Divider.PointerCaptureLost += (_, _) => dragged = null;
        SetDock(tools, Dock.Top);
        SetDock(Divider, Dock.Bottom);
        SetDock(properties, Dock.Bottom);
        Children.AddRange([tools, properties, Divider, list]);
        Fit();
    }

    /// <summary>The line dragged.</summary>
    internal Border Divider { get; }

    /// <summary>Whether the properties show: not when there's nothing to pick.</summary>
    public bool PropertiesShown
    {
        set => Divider.IsVisible = properties.IsVisible = value;
    }

    /// <summary>How much less the properties take than they are left at, while part of them isn't shown.</summary>
    public double Less
    {
        get;
        set
        {
            field = value;
            Fit();
        }
    }

    /// <summary>Sets how tall the properties are, as dragging the line does: both keep some room.</summary>
    internal void Resize(double to)
    {
        height.Value = Math.Max(60, to) + Less;
        Fit();
    }

    /// <summary>As the last list that shares the height left it.</summary>
    internal void Fit()
    {
        double wanted = Math.Max(60, height.Value - Less);
        properties.Height = Bounds.Height > 0 ? Math.Clamp(wanted, 0, Math.Max(60, Bounds.Height - 150)) : wanted;
    }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == BoundsProperty)
            Fit();
    }
}
