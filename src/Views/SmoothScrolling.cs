using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Media;
using Avalonia.Threading;

namespace HikariHopper.Views;

/// <summary>
/// Smooth mouse-wheel scrolling for a <see cref="ScrollViewer"/> that goes down, or sideways. Each notch moves a target
/// by Windows' wheel-scroll lines × 24px and the view glides after it, once per frame, with an
/// exponential ease-out, so a fast spin builds up speed instead of restarting every notch. Turning
/// the wheel at either end stretches the content a little and lets it spring back.
/// Programmatic scrolls (<see cref="ScrollTo"/>) stop the glide and jump, like <c>positionViewAtIndex</c>.
/// </summary>
public sealed class SmoothScrolling
{
    /// <summary>One notch: the system's wheel-scroll lines (3 by default) × 24px.</summary>
    public static readonly double NotchDistance = 24 * WheelScrollLines();

    // Time constants of the ease-outs: the glide covers 95% of the way in three of them.
    private const double GlideSeconds = 0.07;
    private const double StretchSeconds = 0.045;
    private const double ReleaseSeconds = 0.12;
    // How far the content stretches past an end per notch, and at most.
    private const double StretchPerNotch = 24;
    private const double MaximumStretch = 48;

    private readonly ScrollViewer viewer;
    private readonly DispatcherTimer fallback;
    private long started;
    private TimeSpan lastFrame;
    private bool running;
    private double target;
    private double position;
    private double stretch;
    private double stretchTarget;
    private double? pending;

    private readonly bool sideways;

    private SmoothScrolling(ScrollViewer viewer, bool sideways)
    {
        (this.viewer, this.sideways) = (viewer, sideways);
        fallback = new DispatcherTimer(TimeSpan.FromMilliseconds(8), DispatcherPriority.Render, (_, _) => Step());
        viewer.AddHandler(InputElement.PointerWheelChangedEvent, OnWheel, RoutingStrategies.Tunnel);
        // A press anywhere in the view, the scrollbar included, takes over from a glide.
        viewer.AddHandler(InputElement.PointerPressedEvent, (_, _) =>
        {
            if (running)
                Stop();
            UserScrolled?.Invoke();
        }, RoutingStrategies.Tunnel, handledEventsToo: true);
        viewer.ScrollChanged += OnScrollChanged;
    }

    /// <param name="viewer">What scrolls.</param>
    /// <param name="sideways">Whether it goes sideways, left as the wheel turns up.</param>
    public static SmoothScrolling Attach(ScrollViewer viewer, bool sideways = false) => new(viewer, sideways);

    // The view's place, and its size, along the way it goes.
    private double Offset
    {
        get => sideways ? viewer.Offset.X : viewer.Offset.Y;
        set => viewer.Offset = sideways ? viewer.Offset.WithX(value) : viewer.Offset.WithY(value);
    }

    private double Shown => sideways ? viewer.Viewport.Width : viewer.Viewport.Height;

    /// <summary>The user took the view in hand: turned the wheel over it or pressed in it (the scrollbar too).</summary>
    public event Action? UserScrolled;

    /// <summary>Whether the view is still gliding or springing back.</summary>
    public bool Animating => running;

    /// <summary>Where the current glide ends.</summary>
    public double Target => running ? target : Offset;

    private double Maximum => Math.Max(0, (sideways ? viewer.Extent.Width : viewer.Extent.Height) - Shown);

    /// <summary>Jumps to <paramref name="y"/> (clamped), stopping any glide.</summary>
    public void ScrollTo(double y)
    {
        Stop();
        // A position past the content the view has not laid out yet is applied once it has.
        pending = y > Maximum ? y : null;
        Offset = Math.Clamp(y, 0, Maximum);
    }

    /// <summary>
    /// ListView.Contain: the smallest move that shows <paramref name="top"/>…<paramref name="bottom"/>
    /// (the top wins when the range is taller than the view); left to right for one that goes sideways.
    /// </summary>
    public void EnsureVisible(double top, double bottom)
    {
        double offset = Offset;
        double height = Shown;
        if (bottom > offset + height)
            offset = bottom - height;
        if (top < offset)
            offset = top;
        if (offset != Offset)
            ScrollTo(offset);
    }

    private void OnScrollChanged(object? sender, ScrollChangedEventArgs e)
    {
        if (sideways ? e.ExtentDelta.X == 0 && e.ViewportDelta.X == 0 : e.ExtentDelta.Y == 0 && e.ViewportDelta.Y == 0)
        {
            // Something else moved the view: it takes over.
            if (running && Math.Abs(Offset - position) > 0.5)
                Stop();
            return;
        }
        target = Math.Clamp(target, 0, Maximum);
        if (pending is not { } y)
            return;
        if (y <= Maximum)
            pending = null;
        Offset = Math.Clamp(y, 0, Maximum);
    }

    private void OnWheel(object? sender, PointerWheelEventArgs e)
    {
        if (e.Delta.Y == 0)
            return;
        e.Handled = true;
        pending = null;
        UserScrolled?.Invoke();
        double maximum = Maximum;
        if (!running)
        {
            position = Offset;
            target = position;
        }
        double wanted = target - e.Delta.Y * NotchDistance;
        target = Math.Clamp(wanted, 0, maximum);
        // Pushing past an end stretches the content that way; it springs back on its own.
        if (wanted < 0 && target <= 0)
            stretchTarget = Math.Min(MaximumStretch, stretchTarget + StretchPerNotch * Math.Abs(e.Delta.Y));
        else if (wanted > maximum && target >= maximum)
            stretchTarget = Math.Max(-MaximumStretch, stretchTarget - StretchPerNotch * Math.Abs(e.Delta.Y));
        Start();
    }

    private void Start()
    {
        if (running)
            return;
        running = true;
        started = Ui.MotionClock.Timestamp;
        lastFrame = TimeSpan.Zero;
        RequestFrame();
    }

    private void Stop()
    {
        running = false;
        fallback.Stop();
        stretch = stretchTarget = 0;
        ApplyStretch();
    }

    private void RequestFrame()
    {
        if (TopLevel.GetTopLevel(viewer) is { } top)
        {
            fallback.Stop();
            top.RequestAnimationFrame(_ => Step());
        }
        else if (!fallback.IsEnabled)
        {
            fallback.Start();
        }
    }

    private void Step()
    {
        if (!running)
            return;
        TimeSpan now = Ui.MotionClock.Since(started);
        double seconds = Math.Clamp((now - lastFrame).TotalSeconds, 0, 0.05);
        lastFrame = now;

        position += (target - position) * Ease(seconds, GlideSeconds);
        if (Math.Abs(target - position) < 0.5)
            position = target;
        Offset = Math.Clamp(position, 0, Maximum);

        stretch += (stretchTarget - stretch) * Ease(seconds, StretchSeconds);
        stretchTarget -= stretchTarget * Ease(seconds, ReleaseSeconds);
        if (Math.Abs(stretch) < 0.25 && Math.Abs(stretchTarget) < 0.25)
            stretch = stretchTarget = 0;
        ApplyStretch();

        if (position == target && stretch == 0)
        {
            running = false;
            fallback.Stop();
            return;
        }
        RequestFrame();
    }

    /// <summary>The fraction of the remaining way an exponential ease-out covers in <paramref name="seconds"/>.</summary>
    private static double Ease(double seconds, double timeConstant) => 1 - Math.Exp(-seconds / timeConstant);

    private void ApplyStretch()
    {
        if (viewer.Content is not Visual content)
            return;
        // Fractional on purpose: a stretch of a few pixels moved in whole pixels visibly steps.
        if (stretch == 0)
            content.RenderTransform = null;
        else if (content.RenderTransform is TranslateTransform translate)
            (translate.X, translate.Y) = sideways ? (stretch, 0d) : (0d, stretch);
        else
            content.RenderTransform = sideways ? new TranslateTransform(stretch, 0) : new TranslateTransform(0, stretch);
    }

    private static int WheelScrollLines()
    {
        if (!OperatingSystem.IsWindows())
            return 3;
        uint lines = 3;
        return SystemParametersInfo(0x0068 /* SPI_GETWHEELSCROLLLINES */, 0, ref lines, 0) && lines is > 0 and < 100 ? (int)lines : 3;
    }

    [System.Runtime.InteropServices.DllImport("user32.dll")]
    [return: System.Runtime.InteropServices.MarshalAs(System.Runtime.InteropServices.UnmanagedType.Bool)]
    private static extern bool SystemParametersInfo(uint action, uint param, ref uint value, uint winIni);
}
