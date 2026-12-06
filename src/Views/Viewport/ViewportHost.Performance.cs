using System.Diagnostics;
using HikariHopper.Core;
using HikariHopper.Infrastructure;

namespace HikariHopper.Views;

/// <summary>
/// The viewport's debug overlay (<see cref="PerformanceOverlay"/>), shown at its top left while
/// <see cref="DebugSettings.Overlay"/> is on: a window of its own over the viewport (<see cref="ViewportOverlay"/>),
/// its readings taken as frames are drawn, four times a second, the usage twice. Not by a dispatcher timer: with the
/// frame rate unlocked, frames are drawn back to back and the dispatcher's idle work (a timer at Background priority)
/// waited for a pause that never came, so the readings changed only when the window was resized.
/// </summary>
internal sealed partial class ViewportHost
{
    private readonly FrameTimes frameTimes = new();
    private ViewportOverlay? performance;
    private PerformanceOverlay? performancePanel;
    // When the readings were last taken (a Stopwatch timestamp).
    private long performanceRead;
    private ProcessUsage? usage;
    private (double Cpu, double? Gpu)? usageRead;
    // The usage sample under way off the UI thread: Windows' GPU counters take milliseconds to collect, which a frame
    // would show as a spike in the overlay's own graph.
    private Task? usageSampling;
    private int performanceTicks;

    /// <summary>How far in from the viewport's left the debug overlay sits: past the model viewer's parts tab there.</summary>
    public double PerformanceOverlayLeft { get; set; } = Ui.Theme.ToolStripInset;

    /// <summary>The debug overlay's panel, while it's shown; for tests.</summary>
    internal PerformanceOverlay? PerformancePanel => performancePanel;

    private void FollowDebugSettings()
    {
        DebugSettings.Changed += OnDebugChanged;
        OnDebugChanged();
    }

    private void LeaveDebugSettings()
    {
        DebugSettings.Changed -= OnDebugChanged;
        ClosePerformance();
    }

    private void OnDebugChanged()
    {
        if (!DebugSettings.Overlay)
        {
            ClosePerformance();
            return;
        }
        if (performance is null)
        {
            performancePanel = new PerformanceOverlay();
            performance = new ViewportOverlay(this, performancePanel, left: PerformanceOverlayLeft, top: Ui.Theme.ToolStripInset);
            ReadPerformance();
        }
        performancePanel!.Refresh();
        performance.IsWanted = true;
        performance.Place();
    }

    private void ClosePerformance()
    {
        performance?.Close();
        performance = null;
        performancePanel = null;
        // Let go of once a sample under way is done with it.
        ProcessUsage? sampler = usage;
        if (usageSampling is { IsCompleted: false } sampling)
            sampling.ContinueWith(_ => sampler?.Dispose(), TaskScheduler.Default);
        else
            sampler?.Dispose();
        usage = null;
        usageRead = null;
        usageSampling = null;
    }

    /// <summary>A frame was drawn: the readings are taken again once a quarter second has gone by.</summary>
    private void FrameDrawnForPerformance()
    {
        if (performancePanel is not null && Stopwatch.GetElapsedTime(performanceRead).TotalSeconds >= .25)
            ReadPerformance();
    }

    // The overlay's readings: the frames as drawn, the usage every other time (the counters measure since their last
    // sample, off the UI thread), the video memory the card reports, and where the camera looks.
    private void ReadPerformance()
    {
        if (performancePanel is null)
            return;
        performanceRead = Stopwatch.GetTimestamp();
        if (DebugSettings.Usage && performanceTicks++ % 2 == 0 && usageSampling is not { IsCompleted: false })
        {
            ProcessUsage sampler = usage ??= new ProcessUsage();
            usageSampling = Task.Run(() =>
            {
                (double Cpu, double? Gpu) read = sampler.Sample();
                Avalonia.Threading.Dispatcher.UIThread.Post(() =>
                {
                    if (ReferenceEquals(usage, sampler))
                        usageRead = read;
                });
            });
        }
        (double Fps, double Milliseconds)? recent = frameTimes.Recent();
        double refresh = pacer?.RefreshPeriod ?? 0;
        performancePanel.Reading = new PerformanceReading(
            recent?.Fps, recent?.Milliseconds, frameTimes.Last(), refresh > 0 ? refresh * 1000 : 1000 / 60.0,
            usageRead?.Gpu, usageRead?.Cpu,
            DebugSettings.Memory ? renderer?.Gpu.Adapter.VideoMemory() : null,
            renderer is { } drawing ? PerformanceOverlay.Angles(drawing.Camera.Forward) : null);
    }
}
