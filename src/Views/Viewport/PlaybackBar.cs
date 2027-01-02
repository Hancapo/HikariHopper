using System.Globalization;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Shapes;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Hikari;
using HikariHopper.Rendering.Animation;

namespace HikariHopper.Views;

/// <summary>
/// The bar along the 3D view's foot that plays a model's animation: play and pause, the clip's length, dragged to go to
/// a moment of it, when in it it is, whether it begins again at its end, and how fast it plays.
/// </summary>
internal sealed class PlaybackBar : Border
{
    /// <summary>How far from the view's foot and sides it is.</summary>
    public const double Inset = 10;

    /// <summary>The speeds it plays at, one as the game does.</summary>
    internal static readonly float[] Speeds = [.25f, .5f, 1, 2];

    private readonly TextBlock now = Mono(Hikari.Theme.Text), length = Mono(Hikari.Theme.TextFaint);
    private readonly ChromeToolButton speed;
    private ModelMotion? motion;
    private DropdownWindow? speeds;
    private long speedsClosedAt;

    public PlaybackBar()
    {
        Height = 38;
        Background = Hikari.Theme.SidebarBg;
        CornerRadius = Hikari.Theme.PanelCorner;
        Padding = new Thickness(8, 0);
        PlayButton = new ChromeToolButton { Width = 24, Height = Hikari.Theme.BarButtonHeight, IconSize = 13, IconThickness = 2, Primary = true, Bordered = false, CornerRadius = Hikari.Theme.InnerCorner };
        PlayButton.Click += (_, _) => Toggle();
        LoopButton = new ChromeToolButton { Width = 24, Height = Hikari.Theme.BarButtonHeight, IconSize = 13, IconKind = "loop", InWell = true, Bordered = false, CornerRadius = Hikari.Theme.InnerCorner };
        LoopButton.Click += (_, _) =>
        {
            if (motion is not null)
                motion.Loops = !motion.Loops;
            Refresh();
        };
        speed = new ChromeToolButton { Width = 40, Height = Hikari.Theme.BarButtonHeight, FontFamily = Hikari.Theme.MonoFont, FontSize = Hikari.Theme.SmallFontSize, Bordered = false, Foreground = Hikari.Theme.Text, CornerRadius = Hikari.Theme.InnerCorner };
        speed.Click += (_, _) => ToggleSpeeds();
        AutomationProperties.SetName(LoopButton, "Loop");
        AutomationProperties.SetName(speed, "Speed");
        Track = new PlaybackTrack { Margin = new Thickness(10, 0), VerticalAlignment = VerticalAlignment.Center };
        Track.Moved += seconds =>
        {
            if (motion is not null)
                motion.Time = seconds;
            Refresh();
        };
        // Held, it stays where the pointer has it; let go of, it goes on from there.
        Track.HeldChanged += held =>
        {
            if (motion is null)
                return;
            if (held)
                (resumes, motion.Playing) = (motion.Playing, false);
            else if (resumes)
                motion.Playing = true;
            Refresh();
        };
        var time = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 8, 0), Children = { now, length } };
        var ends = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 4, VerticalAlignment = VerticalAlignment.Center, Children = { LoopButton, speed } };
        var row = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*,Auto,Auto"), Children = { PlayButton, Track, time, ends } };
        for (int i = 0; i < row.Children.Count; i++)
            Grid.SetColumn(row.Children[i], i);
        PlayButton.VerticalAlignment = VerticalAlignment.Center;
        Child = row;
    }

    private bool resumes;

    internal ChromeToolButton PlayButton { get; }

    internal ChromeToolButton LoopButton { get; }

    internal PlaybackTrack Track { get; }

    /// <summary>What's said of when it is: "5.4 / 13.2 s".</summary>
    internal string TimeText => now.Text + length.Text;

    /// <summary>The motion it plays.</summary>
    public ModelMotion? Motion
    {
        get => motion;
        set
        {
            motion = value;
            Track.Duration = value?.Duration ?? 0;
            length.Text = value is null ? "" : string.Create(CultureInfo.InvariantCulture, $" / {value.Duration:0.0} s");
            // As wide at its end as at its start: what's beside it stays where it is.
            now.MinWidth = Width(string.Create(CultureInfo.InvariantCulture, $"{value?.Duration ?? 0:0.0}"));
            Refresh();
        }
    }

    private static double Width(string text) =>
        new FormattedText(text, CultureInfo.InvariantCulture, FlowDirection.LeftToRight, new Typeface(Hikari.Theme.MonoFont), Hikari.Theme.SmallFontSize, null).Width;

    private static TextBlock Mono(IBrush ink) => new() { FontFamily = Hikari.Theme.MonoFont, FontSize = Hikari.Theme.SmallFontSize, Foreground = ink, TextAlignment = TextAlignment.Right };

    /// <summary>Plays or pauses.</summary>
    public void Toggle()
    {
        if (motion is null)
            return;
        if (motion.Playing)
            motion.Playing = false;
        else
            motion.Play();
        Refresh();
    }

    /// <summary>Says where the motion is now, as each frame moves it on.</summary>
    public void Refresh()
    {
        if (motion is null)
            return;
        Track.Time = motion.Time;
        now.Text = motion.Time.ToString("0.0", CultureInfo.InvariantCulture);
        bool playing = motion.Playing || Track.Held && resumes;
        if (PlayButton.IconKind != (playing ? "pause" : "play"))
        {
            PlayButton.IconKind = playing ? "pause" : "play";
            AutomationProperties.SetName(PlayButton, playing ? "Pause" : "Play");
        }
        LoopButton.Sunken = motion.Loops;
        speed.Text = Named(motion.Speed);
    }

    internal static string Named(float speed) => speed.ToString("0.##", CultureInfo.InvariantCulture) + "×";

    internal void SetSpeed(float value)
    {
        if (motion is not null)
            motion.Speed = value;
        speeds?.Close();
        Refresh();
    }

    private void ToggleSpeeds()
    {
        if (speeds is not null)
        {
            speeds.Close();
            return;
        }
        // The press that just closed it, by taking the keyboard from it, doesn't open it again.
        if (motion is null || Hikari.MotionClock.Since(speedsClosedAt).TotalMilliseconds < 400)
            return;
        var rows = new StackPanel { MinWidth = 64 };
        foreach (float each in Speeds.Reverse())
        {
            var row = new ChoiceRow(Named(each), each == motion.Speed);
            row.Triggered += () => SetSpeed(each);
            rows.Children.Add(row);
        }
        speeds = DropdownWindow.OpenAbove(speed, new ChoiceFrame(rows), 10, right: true);
        if (speeds is not null)
            speeds.Closed += (_, _) => (speeds, speedsClosedAt) = (null, Hikari.MotionClock.Timestamp);
    }

    /// <summary>Closes what it has open, with the viewer.</summary>
    public void Close() => speeds?.Close();
}

/// <summary>A clip's length with a tick each second, filled up to when it is; pressed or dragged, it goes there.</summary>
internal sealed class PlaybackTrack : Control
{
    // A tick is at least this far from the next: with less room for one each second, one each two, five, ten...
    private const double Apart = 7;
    private const double Bar = 18, Head = 3;

    private static readonly IBrush Fill = new SolidColorBrush(Hikari.Theme.Selection.Color, .18);

    private float duration, time;

    public PlaybackTrack()
    {
        Height = 24;
        Cursor = new Cursor(StandardCursorType.Hand);
        AutomationProperties.SetName(this, "Animation");
    }

    /// <summary>The clip's, in seconds.</summary>
    public float Duration
    {
        get => duration;
        set
        {
            duration = value;
            InvalidateVisual();
        }
    }

    /// <summary>When in it it is, in seconds. Drawn again only as its mark moves: frames can come far faster than that.</summary>
    public float Time
    {
        get => time;
        set
        {
            double before = At(time);
            time = value;
            if (At(value) != before)
                InvalidateVisual();
        }
    }

    /// <summary>Whether the pointer holds it.</summary>
    public bool Held { get; private set; }

    /// <summary>It was pressed or dragged to this many seconds.</summary>
    public event Action<float>? Moved;

    public event Action<bool>? HeldChanged;

    private double Scale => TopLevel.GetTopLevel(this)?.RenderScaling ?? 1;

    // Where a moment is, on a whole pixel of the screen.
    private double At(float seconds) =>
        duration <= 0 ? 0 : Math.Round(Bounds.Width * Math.Clamp(seconds / duration, 0, 1) * Scale) / Scale;

    /// <summary>The seconds between ticks, in the width there is.</summary>
    internal static int Step(float duration, double width) =>
        ((ReadOnlySpan<int>)[1, 2, 5, 10, 30, 60, 300]) is var steps && width > 0
            ? steps.ToArray().FirstOrDefault(step => step / duration * width >= Apart, 600) : 600;

    public override void Render(DrawingContext context)
    {
        Size size = Bounds.Size;
        // The whole of it takes the pointer, not only what is drawn.
        context.FillRectangle(Brushes.Transparent, new Rect(size));
        double top = Math.Round((size.Height - Bar) / 2), at = At(time), pixel = 1 / Scale;
        var bar = new RoundedRect(new Rect(0, top, size.Width, Bar), Hikari.Theme.InnerCorner);
        context.DrawRectangle(Hikari.Theme.InsetBg, null, bar);
        using (context.PushClip(bar))
            context.FillRectangle(Fill, new Rect(0, top, at, Bar));
        if (duration > 0)
            for (int step = Step(duration, size.Width), second = step; second < duration; second += step)
                context.FillRectangle(Hikari.Theme.TextFaint, new Rect(At(second), top + Bar - 5, pixel, 5));
        double left = Math.Clamp(at - Head / 2, 0, Math.Max(0, size.Width - Head));
        context.DrawRectangle(Hikari.Theme.Selection, null, new Rect(left, 0, Head, size.Height), 1.5, 1.5);
    }

    protected override void OnPointerPressed(PointerPressedEventArgs e)
    {
        base.OnPointerPressed(e);
        if (!e.GetCurrentPoint(this).Properties.IsLeftButtonPressed)
            return;
        e.Pointer.Capture(this);
        e.Handled = true;
        Hold(true);
        MoveTo(e.GetPosition(this).X);
    }

    protected override void OnPointerMoved(PointerEventArgs e)
    {
        base.OnPointerMoved(e);
        if (Held)
            MoveTo(e.GetPosition(this).X);
    }

    protected override void OnPointerReleased(PointerReleasedEventArgs e)
    {
        base.OnPointerReleased(e);
        if (!Held)
            return;
        e.Pointer.Capture(null);
        Hold(false);
    }

    protected override void OnPointerCaptureLost(PointerCaptureLostEventArgs e)
    {
        base.OnPointerCaptureLost(e);
        Hold(false);
    }

    internal void Hold(bool held)
    {
        if (Held == held)
            return;
        Held = held;
        HeldChanged?.Invoke(held);
    }

    internal void MoveTo(double x)
    {
        if (Bounds.Width > 0 && duration > 0)
            Moved?.Invoke((float)(Math.Clamp(x / Bounds.Width, 0, 1) * duration));
    }
}
