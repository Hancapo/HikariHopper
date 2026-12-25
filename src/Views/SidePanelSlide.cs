using Avalonia.Controls;
using Avalonia.Layout;

namespace HikariHopper.Views;

/// <summary>
/// The panel at the left of a split (its first column, then the gutter with the resize handle), slid shut and open:
/// what is beside it takes or gives back its room, the panel keeps its width as it goes and is cut off at its edge, as
/// a drawer, fading as it closes. Shut, it keeps its width for when it returns.
/// </summary>
internal sealed class SidePanelSlide(Grid split, Control frame, Control panel, Control handle, double minimumWidth)
{
    /// <summary>How long the panel takes to slide shut or open.</summary>
    internal static TimeSpan Duration { get; set; } = TimeSpan.FromMilliseconds(260);

    // Counts the slides, so a newer one stops an older one's frames; 0 at rest.
    private int slide;
    private int slides;

    /// <summary>Whether the panel is shown, or on its way there.</summary>
    public bool Shown { get; private set; } = true;

    /// <summary>The width it has open.</summary>
    public double Width { get; private set; } = FolderPanel.PreferredWidth;

    /// <summary>How much of it shows, from 0 to 1, told as it slides: for what comes or goes with it.</summary>
    public Action<double>? Moved { get; init; }

    /// <summary>Shows or hides the panel: sliding, with <paramref name="animate"/>, or at once at <paramref name="width"/>, if given.</summary>
    public void Show(bool visible, bool animate, double? width = null)
    {
        ColumnDefinition column = split.ColumnDefinitions[0];
        ColumnDefinition gutter = split.ColumnDefinitions[1];
        if (animate && visible == Shown)
        {
            if (slide == 0)
            {
                KeepWidth();
                Rest(visible);
            }
            return;
        }
        // The width it comes back at: what it had, unless it is still sliding.
        KeepWidth();
        Width = width ?? Width;
        Shown = visible;
        TopLevel? top = TopLevel.GetTopLevel(split);
        if (!animate || top is null || !split.IsEffectivelyVisible || Duration <= TimeSpan.Zero)
        {
            Rest(visible);
            return;
        }
        // From wherever it is now, so a slide turned round halfway goes back smoothly.
        double fromWidth = frame.IsVisible ? frame.Bounds.Width : 0;
        double fromGutter = frame.IsVisible ? gutter.ActualWidth : 0;
        double fromOpacity = frame.IsVisible ? frame.Opacity : 0;
        double toWidth = visible ? Width : 0;
        double toGutter = visible ? Ui.Theme.PanelGutter : 0;
        frame.IsVisible = true;
        handle.IsVisible = false;
        column.MinWidth = 0;
        panel.Width = Width;
        panel.HorizontalAlignment = HorizontalAlignment.Left;
        int current = slide = ++slides;
        long started = Ui.MotionClock.Timestamp;
        void Step(TimeSpan _)
        {
            if (current != slide)
                return;
            double progress = Math.Min(1, Ui.MotionClock.Since(started).TotalMilliseconds / Duration.TotalMilliseconds);
            double eased = progress < 0.5 ? 4 * progress * progress * progress : 1 - Math.Pow(-2 * progress + 2, 3) / 2;
            double shown = fromWidth + (toWidth - fromWidth) * eased;
            column.Width = new GridLength(shown);
            gutter.Width = new GridLength(fromGutter + (toGutter - fromGutter) * eased);
            // Closing, it is gone a little before its room is; opening, it shows as it comes.
            double fade = visible ? eased : Math.Min(1, eased * 1.4);
            frame.Opacity = fromOpacity + ((visible ? 1 : 0) - fromOpacity) * fade;
            Moved?.Invoke(Width > 0 ? shown / Width : 0);
            if (progress < 1)
                top.RequestAnimationFrame(Step);
            else
                Rest(visible);
        }
        top.RequestAnimationFrame(Step);
    }

    /// <summary>Takes the width the handle left it at.</summary>
    public void KeepWidth()
    {
        if (slide == 0 && Shown && frame.IsVisible && split.ColumnDefinitions[0].Width is { IsAbsolute: true, Value: > 0 } width)
            Width = width.Value;
    }

    // Shown at its width with its handle, or gone with its gutter.
    private void Rest(bool visible)
    {
        slide = 0;
        ColumnDefinition column = split.ColumnDefinitions[0];
        frame.IsVisible = handle.IsVisible = visible;
        frame.Opacity = 1;
        panel.Width = double.NaN;
        panel.HorizontalAlignment = HorizontalAlignment.Stretch;
        split.ColumnDefinitions[1].Width = new GridLength(visible ? Ui.Theme.PanelGutter : 0);
        column.MinWidth = visible ? minimumWidth : 0;
        column.Width = new GridLength(visible ? Width : 0);
        Moved?.Invoke(visible ? 1 : 0);
    }
}
