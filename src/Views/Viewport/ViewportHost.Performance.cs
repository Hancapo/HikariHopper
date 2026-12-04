using Avalonia.Threading;
using HikariHopper.Core;
using HikariHopper.Infrastructure;

namespace HikariHopper.Views;

/// <summary>
/// The viewport's debug overlay (<see cref="PerformanceOverlay"/>), shown at its top left while
/// <see cref="DebugSettings.Overlay"/> is on: a window of its own over the viewport (<see cref="ViewportOverlay"/>),
/// its readings taken four times a second, the usage twice.
/// </summary>
internal sealed partial class ViewportHost
{
    private readonly FrameTimes frameTimes = new();
    private ViewportOverlay? performance;
    private PerformanceOverlay? performancePanel;
    private DispatcherTimer? performanceTimer;
    private ProcessUsage? usage;
    private (double Cpu, double? Gpu)? usageRead;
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
            performanceTimer = new DispatcherTimer(TimeSpan.FromMilliseconds(250), DispatcherPriority.Background, (_, _) => ReadPerformance());
            performanceTimer.Start();
            ReadPerformance();
        }
        performancePanel!.Refresh();
        performance.IsWanted = true;
        performance.Place();
    }

    private void ClosePerformance()
    {
        performanceTimer?.Stop();
        performanceTimer = null;
        performance?.Close();
        performance = null;
        performancePanel = null;
        usage?.Dispose();
        usage = null;
        usageRead = null;
    }

    // The overlay's readings: the frames as drawn, the usage every other tick (the counters measure since their last
    // sample), the video memory the card reports, and where the camera looks.
    private void ReadPerformance()
    {
        if (performancePanel is null)
            return;
        if (DebugSettings.Usage && performanceTicks++ % 2 == 0)
            usageRead = (usage ??= new ProcessUsage()).Sample();
        (double Fps, double Milliseconds)? recent = frameTimes.Recent();
        double refresh = pacer?.RefreshPeriod ?? 0;
        performancePanel.Reading = new PerformanceReading(
            recent?.Fps, recent?.Milliseconds, frameTimes.Last(), refresh > 0 ? refresh * 1000 : 1000 / 60.0,
            usageRead?.Gpu, usageRead?.Cpu,
            DebugSettings.Memory ? renderer?.Gpu.Adapter.VideoMemory() : null,
            renderer is { } drawing ? PerformanceOverlay.Angles(drawing.Camera.Forward) : null);
    }
}
