using System.Globalization;
using System.Numerics;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using HikariHopper.Core;

namespace HikariHopper.Views;

/// <summary>What a 3D view's debug overlay shows at a moment; a readout is none until it's measured.</summary>
/// <param name="Fps">Frames a second, over the last half second.</param>
/// <param name="FrameMilliseconds">The frames' average time over the same frames.</param>
/// <param name="FrameTimes">The last frames' times in milliseconds, oldest first, for the graph.</param>
/// <param name="TargetMilliseconds">A frame's time at the limit, or at the display's refresh rate, the graph's line.</param>
/// <param name="Gpu">How busy the app keeps the graphics card's 3D engine, in percent.</param>
/// <param name="Cpu">The app's share of all the processor's cores, in percent.</param>
/// <param name="Memory">The video memory the app holds on the card, and its budget there, in bytes.</param>
/// <param name="Camera">Where the camera looks: its heading and pitch in degrees (<see cref="PerformanceOverlay.Angles"/>).</param>
internal sealed record PerformanceReading(double? Fps, double? FrameMilliseconds, double[] FrameTimes, double TargetMilliseconds,
    double? Gpu, double? Cpu, (ulong Used, ulong Budget)? Memory, (double Heading, double Pitch)? Camera);

/// <summary>
/// A 3D view's debug overlay, a panel at its top left: the frame rate and frame time, the last frames' times as a graph
/// with the display's frame time as a line, the GPU and CPU usage with a bar each, the video memory and the camera's
/// rotation; each shown as <see cref="DebugSettings"/> has it.
/// </summary>
internal sealed class PerformanceOverlay : Control
{
    private const double Pad = 12, Inner = 206, Line = 20, GraphHeight = 40, BarWidth = 84, Label = 58;
    private static readonly Typeface Mono = new(Hikari.Theme.MonoFont);
    private static readonly Typeface MonoBold = new(Hikari.Theme.MonoFont, FontStyle.Normal, FontWeight.Bold);
    private static readonly IBrush Panel = new SolidColorBrush(Hikari.Theme.WithAlpha(Hikari.Theme.InsetBg.Color, .86));
    private static readonly IPen GraphPen = new Pen(Hikari.Theme.Ok, 1.5, lineJoin: PenLineJoin.Round);
    private static readonly IPen TargetPen = new Pen(Hikari.Theme.Border, 1, new DashStyle([3, 3], 0));

    private PerformanceReading reading = new(null, null, [], 1000 / 60.0, null, null, null, null);

    /// <summary>What it shows; set a few times a second.</summary>
    public PerformanceReading Reading
    {
        get => reading;
        set
        {
            reading = value;
            InvalidateVisual();
        }
    }

    /// <summary>Its readouts changed (the settings did): it takes their size.</summary>
    public void Refresh()
    {
        InvalidateMeasure();
        InvalidateVisual();
    }

    // Each readout's height: the frames' line, graph and caption; a line each for the GPU, the CPU, the memory and the camera.
    private static double FramesHeight => 26 + GraphHeight + 18;

    protected override Size MeasureOverride(Size availableSize)
    {
        double height = (DebugSettings.Frames ? FramesHeight : 0) + (DebugSettings.Usage ? 2 * Line : 0)
            + (DebugSettings.Memory ? Line : 0) + (DebugSettings.Camera ? Line : 0);
        return new Size(Inner + 2 * Pad, height + 2 * 9);
    }

    public override void Render(DrawingContext context)
    {
        context.DrawRectangle(Panel, null, new Rect(Bounds.Size), 8, 8);
        double y = 9;
        if (DebugSettings.Frames)
        {
            FormattedText fps = Text(reading.Fps is { } f ? Math.Round(f).ToString(CultureInfo.InvariantCulture) : "–", MonoBold, 20, Hikari.Theme.Ok);
            context.DrawText(fps, new Point(Pad, y));
            string frame = reading.FrameMilliseconds is { } ms ? $"FPS · {ms.ToString("0.0", CultureInfo.InvariantCulture)} ms" : "FPS";
            FormattedText unit = Text(frame, Mono, 12, Hikari.Theme.TextFaint);
            context.DrawText(unit, new Point(Pad + fps.Width + 8, y + fps.Baseline - unit.Baseline));
            y += 26;
            DrawGraph(context, new Rect(Pad, y, Inner, GraphHeight));
            y += GraphHeight + 3;
            double target = reading.TargetMilliseconds;
            string caption = $"last {FrameTimes.Graphed} frames · line at {Math.Round(1000 / target).ToString(CultureInfo.InvariantCulture)} FPS";
            context.DrawText(Text(caption, Mono, 10, Hikari.Theme.TextFaint), new Point(Pad, y));
            y += 15;
        }
        if (DebugSettings.Usage)
        {
            Row(context, ref y, "GPU", Percent(reading.Gpu), reading.Gpu);
            Row(context, ref y, "CPU", Percent(reading.Cpu), reading.Cpu);
        }
        if (DebugSettings.Memory)
        {
            string memory = reading.Memory is { } m ? $"{Gigabytes(m.Used)} / {Gigabytes(m.Budget)} GB" : "–";
            Row(context, ref y, "VRAM", memory, null);
        }
        if (DebugSettings.Camera)
        {
            string camera = reading.Camera is { } c
                ? $"{c.Heading.ToString("0.0", CultureInfo.InvariantCulture)}°  {c.Pitch.ToString("0.0", CultureInfo.InvariantCulture).Replace('-', '−')}°"
                : "–";
            Row(context, ref y, "Camera", camera, null);
        }
    }

    // The last frames' times, left to right, against the display's frame time, which sits halfway up; longer frames
    // run off the top.
    private void DrawGraph(DrawingContext context, Rect area)
    {
        context.DrawRectangle(Hikari.Theme.InsetBg, null, area, 4, 4);
        double top = 2 * reading.TargetMilliseconds;
        double Y(double ms) => area.Bottom - Math.Min(ms, top) / top * area.Height;
        double line = Math.Round(Y(reading.TargetMilliseconds)) + .5;
        context.DrawLine(TargetPen, new Point(area.Left, line), new Point(area.Right, line));
        double[] times = reading.FrameTimes;
        if (times.Length < 2)
            return;
        var geometry = new StreamGeometry();
        using (StreamGeometryContext path = geometry.Open())
        {
            double step = area.Width / (FrameTimes.Graphed - 1);
            double x = area.Right - (times.Length - 1) * step;
            path.BeginFigure(new Point(x, Y(times[0])), false);
            for (int i = 1; i < times.Length; i++)
                path.LineTo(new Point(x + i * step, Y(times[i])));
            path.EndFigure(false);
        }
        using (context.PushClip(area))
            context.DrawGeometry(null, GraphPen, geometry);
    }

    // A label and its value, with a bar filled to a percentage when it has one.
    private static void Row(DrawingContext context, ref double y, string label, string value, double? bar)
    {
        context.DrawText(Text(label, Mono, 12, Hikari.Theme.TextFaint), new Point(Pad, y));
        FormattedText text = Text(value, Mono, 12, Hikari.Theme.Text);
        context.DrawText(text, new Point(Pad + Label, y));
        if (bar is { } share)
        {
            var track = new Rect(Pad + Inner - BarWidth, y + 7.5, BarWidth, 5);
            context.DrawRectangle(Hikari.Theme.InsetBg, null, track, 2.5, 2.5);
            context.DrawRectangle(Hikari.Theme.TextRow, null, track.WithWidth(BarWidth * Math.Clamp(share, 0, 100) / 100), 2.5, 2.5);
        }
        y += Line;
    }

    private static string Percent(double? value) => value is { } v ? $"{Math.Round(v).ToString(CultureInfo.InvariantCulture)}%" : "–";

    private static string Gigabytes(ulong bytes) => (bytes / (1024.0 * 1024 * 1024)).ToString("0.0", CultureInfo.InvariantCulture);

    private static FormattedText Text(string text, Typeface face, double size, IBrush brush) =>
        new(text, CultureInfo.InvariantCulture, FlowDirection.LeftToRight, face, size, brush);

    /// <summary>
    /// Where a camera looking along <paramref name="forward"/> looks, as GTA V gives a heading: degrees from north
    /// (+Y), anticlockwise as seen from above, so west is 90°; and its pitch in degrees, negative looking down.
    /// </summary>
    internal static (double Heading, double Pitch) Angles(Vector3 forward)
    {
        Vector3 look = Vector3.Normalize(forward);
        double heading = Math.Atan2(-look.X, look.Y) * 180 / Math.PI;
        if (heading < 0)
            heading += 360;
        return (heading >= 359.95 ? 0 : heading, Math.Asin(Math.Clamp(look.Z, -1, 1)) * 180 / Math.PI);
    }
}
