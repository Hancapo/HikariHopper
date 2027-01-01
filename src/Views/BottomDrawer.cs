using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;

namespace HikariHopper.Views;

/// <summary>
/// A panel that slides up from the foot of the view it's in, and back: what's above it takes or gives back its room. Its
/// content keeps its height as it goes, and is cut off at the foot; shut, it isn't shown. Its top edge is dragged to make
/// it taller, up to most of the view.
/// </summary>
internal sealed class BottomDrawer : Panel
{
    private const double GripHeight = 8;
    private const double MostOfView = .7;

    private readonly Control content;
    private readonly double least;
    private readonly Border grip;
    private double height;

    // Where on the edge it was taken, while it's dragged.
    private double? taken;

    // How far out it is, from 0 to 1.
    private double share;

    // Counts the slides, so a newer one stops an older one's frames; 0 at rest.
    private int slide;
    private int slides;

    /// <param name="content">What's in it.</param>
    /// <param name="least">The least height it's dragged to.</param>
    public BottomDrawer(Control content, double least)
    {
        (this.content, this.least, height) = (content, least, least);
        ClipToBounds = true;
        content.IsVisible = false;
        grip = new Border
        {
            Background = Brushes.Transparent,
            Cursor = new Cursor(StandardCursorType.SizeNorthSouth),
            IsVisible = false,
        };
        grip.PointerPressed += (_, e) =>
        {
            if (!e.GetCurrentPoint(grip).Properties.IsLeftButtonPressed)
                return;
            taken = e.GetPosition(this).Y;
            e.Pointer.Capture(grip);
            e.Handled = true;
        };
        grip.PointerMoved += (_, e) =>
        {
            // Its foot stays where it is: the edge goes as far as the pointer went from where it took it.
            if (taken is { } from)
                OpenHeight = Fit(Bounds.Height + from - e.GetPosition(this).Y, room);
        };
        grip.PointerCaptureLost += (_, _) =>
        {
            if (taken is null)
                return;
            taken = null;
            Resized?.Invoke(OpenHeight);
        };
        Children.Add(content);
        Children.Add(grip);
    }

    /// <summary>Its edge was dragged, and let go at this height.</summary>
    public event Action<double>? Resized;

    /// <summary>It slid a step: what's above it has its new size.</summary>
    public event Action? Moved;

    /// <summary>The height it opens to, if the view has room for it.</summary>
    public double OpenHeight
    {
        get => height;
        set
        {
            if (height == value)
                return;
            height = value;
            InvalidateMeasure();
        }
    }

    // The view's height, as last measured.
    private double room = double.PositiveInfinity;

    private double Fit(double value, double view) => Math.Round(Math.Clamp(value, least, Math.Max(least, view * MostOfView)));

    /// <summary>Whether it's open, or on its way there.</summary>
    public bool Shown { get; private set; }

    /// <summary>Opens or shuts it: sliding, with <paramref name="animate"/>, or at once. One already sliding there goes on.</summary>
    public void Show(bool visible, bool animate)
    {
        if (visible == Shown)
            return;
        Shown = visible;
        TopLevel? top = TopLevel.GetTopLevel(this);
        if (!animate || top is null || !IsEffectivelyVisible || Hikari.Motion.Reduced || SidePanelSlide.Duration <= TimeSpan.Zero)
        {
            Rest();
            return;
        }
        content.IsVisible = true;
        grip.IsVisible = false;
        // From wherever it is now, so a slide turned round halfway goes back smoothly.
        double from = share, to = visible ? 1 : 0;
        int current = slide = ++slides;
        long started = Hikari.MotionClock.Timestamp;
        void Step(TimeSpan _)
        {
            if (current != slide)
                return;
            double progress = Math.Min(1, Hikari.MotionClock.Since(started).TotalMilliseconds / SidePanelSlide.Duration.TotalMilliseconds);
            double left = 1 - progress;
            Set(from + (to - from) * (1 - left * left * left));
            // The 3D view above draws at its new size with every step: the slide's own work would keep its frames waiting.
            UpdateLayout();
            Moved?.Invoke();
            if (progress < 1)
                top.RequestAnimationFrame(Step);
            else
                Rest();
        }
        top.RequestAnimationFrame(Step);
    }

    private void Rest()
    {
        slide = 0;
        content.IsVisible = grip.IsVisible = Shown;
        Set(Shown ? 1 : 0);
    }

    private void Set(double value)
    {
        share = value;
        InvalidateMeasure();
    }

    protected override Size MeasureOverride(Size availableSize)
    {
        room = availableSize.Height;
        double open = Fit(height, room);
        content.Measure(availableSize.WithHeight(open));
        grip.Measure(availableSize.WithHeight(GripHeight));
        return new Size(content.DesiredSize.Width, Math.Round(open * share));
    }

    protected override Size ArrangeOverride(Size finalSize)
    {
        content.Arrange(new Rect(0, 0, finalSize.Width, Fit(height, room)));
        grip.Arrange(new Rect(0, 0, finalSize.Width, GripHeight));
        return finalSize;
    }
}
