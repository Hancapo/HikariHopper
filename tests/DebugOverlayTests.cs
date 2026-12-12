using System.Numerics;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Media.Imaging;
using HikariHopper.Core;
using HikariHopper.Infrastructure;
using HikariHopper.Rendering;
using HikariHopper.Views;

namespace HikariHopper.Tests;

/// <summary>
/// The 3D views' debug overlay: its settings (Settings › Debug), what it measures, and the panel it draws at a view's
/// top left.
/// </summary>
[Collection(ExplorerCollection.Name)]
public sealed class DebugOverlayTests : ExplorerTestBase
{
    [AvaloniaFact]
    public void Its_settings_are_all_off_until_changed_the_overlay_brings_the_frame_rate_and_they_save_as_they_change()
    {
        Assert.False(DebugSettings.Overlay);
        Assert.False(DebugSettings.Frames || DebugSettings.Usage || DebugSettings.Memory || DebugSettings.Camera);
        int told = 0;
        void Told() => told++;
        DebugSettings.Changed += Told;
        try
        {
            // On with no readout on: the frame rate comes on with it, so the panel isn't empty.
            DebugSettings.Overlay = true;
            DebugSettings.Overlay = true;
            Assert.True(DebugSettings.Frames);
            Assert.False(DebugSettings.Usage || DebugSettings.Memory || DebugSettings.Camera);
            DebugSettings.Camera = true;
            Assert.Equal(2, told);
            Assert.True(DebugSettings.Overlay);
            Assert.True(DebugSettings.Camera);
            Assert.Equal(1, AppSettings.GetInt(DebugSettings.OverlayKey, 0));
            Assert.Equal(1, AppSettings.GetInt(DebugSettings.CameraKey, 0));
            // Off and on again with a readout chosen: the choice stays.
            DebugSettings.Frames = false;
            DebugSettings.Overlay = false;
            DebugSettings.Overlay = true;
            Assert.False(DebugSettings.Frames);
            Assert.True(DebugSettings.Camera);
        }
        finally
        {
            DebugSettings.Changed -= Told;
        }
    }

    [AvaloniaFact]
    public void Settings_has_a_Debug_group_last_whose_readouts_are_dimmed_until_the_overlay_is_on()
    {
        var settings = new SettingsDialog();
        var window = new Window { Width = 880, Height = 640, Content = settings };
        window.Show();
        Assert.Equal("Debug", settings.Groups[^1].Label);
        settings.DebugGroup.Choose();
        TestWait.Pump(50);
        Assert.Equal("Debug", settings.Group);
        Assert.True(settings.DebugPage.IsVisible);
        Assert.False(settings.GraphicsPage.IsVisible);
        Assert.False(settings.OverlaySwitch.IsOn);
        Assert.False(settings.OverlayItems.IsEnabled);
        Assert.False(settings.OverlayFramesSwitch.IsOn || settings.OverlayUsageSwitch.IsOn || settings.OverlayMemorySwitch.IsOn
            || settings.OverlayCameraSwitch.IsOn);

        // On by a click on its On side: the readouts can be changed, and each saves as it does.
        Avalonia.Point point = settings.OverlaySwitch.Segments.TranslatePoint(
            new Avalonia.Point(settings.OverlaySwitch.Segments.SideStart(1) + 6, settings.OverlaySwitch.Segments.Bounds.Height / 2), window)!.Value;
        window.MouseDown(point, Avalonia.Input.MouseButton.Left);
        window.MouseUp(point, Avalonia.Input.MouseButton.Left);
        TestWait.Pump(20);
        Assert.True(DebugSettings.Overlay);
        Assert.True(settings.OverlayItems.IsEnabled);
        // The frame rate came on with it, and shows so.
        Assert.True(settings.OverlayFramesSwitch.IsOn);
        settings.OverlayUsageSwitch.IsOn = true;
        Assert.True(DebugSettings.Usage);
        window.Close();

        // Opened again, it shows them as they were left.
        var again = new SettingsDialog();
        Assert.True(again.OverlaySwitch.IsOn);
        Assert.True(again.OverlayUsageSwitch.IsOn);
        Assert.False(again.OverlayCameraSwitch.IsOn);
        Assert.True(again.OverlayItems.IsEnabled);
    }

    [Fact]
    public void The_frame_rate_and_time_are_the_last_half_seconds_and_the_graph_the_last_sixty_frames()
    {
        var times = new FrameTimes();
        Assert.Null(times.Recent());
        Assert.Empty(times.Last());
        // A second of 1/64 s frames, then ten of 1/32 s: the last half second is the ten slow ones (0.3125 s) and twelve
        // fast ones (0.1875 s), 22 frames.
        for (int i = 0; i < 64; i++)
            times.Add(1 / 64.0);
        for (int i = 0; i < 10; i++)
            times.Add(1 / 32.0);
        (double fps, double ms) = times.Recent()!.Value;
        Assert.Equal(44, fps, 6);
        Assert.Equal(500 / 22.0, ms, 6);
        double[] last = times.Last();
        Assert.Equal(FrameTimes.Graphed, last.Length);
        Assert.Equal(1000 / 64.0, last[0], 6);
        Assert.Equal(1000 / 32.0, last[^1], 6);
        // A frame drawn with no time since the last (the first after a pause) isn't one.
        times.Add(0);
        Assert.Equal(1000 / 32.0, times.Last()[^1], 6);
        times.Clear();
        Assert.Null(times.Recent());
    }

    [Fact]
    public void The_camera_reads_as_a_GTA_heading_from_north_anticlockwise_and_a_pitch_negative_looking_down()
    {
        Assert.Equal((0, 0), Round(PerformanceOverlay.Angles(Vector3.UnitY)));
        Assert.Equal((90, 0), Round(PerformanceOverlay.Angles(-Vector3.UnitX)));
        Assert.Equal((180, 0), Round(PerformanceOverlay.Angles(-Vector3.UnitY)));
        Assert.Equal((270, 0), Round(PerformanceOverlay.Angles(Vector3.UnitX)));
        Assert.Equal((0, -45), Round(PerformanceOverlay.Angles(new Vector3(0, 1, -1))));
        // The viewer's camera, placed looking down at 0.3 rad: its pitch reads below the horizon.
        var camera = new OrbitCamera();
        camera.Place(Vector3.Zero, MathF.PI / 2, .3f);
        (double heading, double pitch) = PerformanceOverlay.Angles(camera.Forward);
        Assert.InRange(pitch, -17.3, -17.1);
        Assert.InRange(heading, 0, 360);

        static (double, double) Round((double Heading, double Pitch) angles) => (Math.Round(angles.Heading, 3), Math.Round(angles.Pitch, 3));
    }

    [AvaloniaFact]
    public void The_panel_takes_the_height_of_the_readouts_shown_and_draws_them()
    {
        DebugSettings.Overlay = true;
        DebugSettings.Frames = DebugSettings.Usage = DebugSettings.Memory = DebugSettings.Camera = true;
        var panel = new PerformanceOverlay
        {
            HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Left,
            VerticalAlignment = Avalonia.Layout.VerticalAlignment.Top,
            Reading = new PerformanceReading(144, 6.9, [.. Enumerable.Range(0, 60).Select(i => 6.9 + (i % 17 == 0 ? 6 : 0))], 1000 / 120.0,
                63, 18, (3_400_000_000, 25_769_803_776), (112.4, -8.7)),
        };
        var window = new Window { Width = 400, Height = 300, Content = panel };
        window.Show();
        TestWait.Pump(20);
        double all = panel.DesiredSize.Height;
        DebugSettings.Frames = false;
        panel.Refresh();
        TestWait.Pump(20);
        double withoutFrames = panel.DesiredSize.Height;
        Assert.True(withoutFrames < all - 60, $"{withoutFrames} of {all}");
        DebugSettings.Usage = DebugSettings.Memory = DebugSettings.Camera = false;
        panel.Refresh();
        TestWait.Pump(20);
        Assert.True(panel.DesiredSize.Height < 30);
        DebugSettings.Frames = DebugSettings.Usage = DebugSettings.Memory = DebugSettings.Camera = true;
        panel.Refresh();
        TestWait.Pump(20);
        Assert.Equal(all, panel.DesiredSize.Height);

        // Drawn: its panel, its frame rate in the passing green, and the graph's line.
        using WriteableBitmap frame = window.CaptureRenderedFrame()!;
        if (Environment.GetEnvironmentVariable("HH_LOOK_OUT") is { } shots)
            frame.Save(Path.Combine(shots, "overlay-panel.png"));
        using Avalonia.Platform.ILockedFramebuffer buffer = frame.Lock();
        var bytes = new byte[buffer.RowBytes * buffer.Size.Height];
        System.Runtime.InteropServices.Marshal.Copy(buffer.Address, bytes, 0, bytes.Length);
        int green = 0;
        for (int y = 0; y < (int)panel.Bounds.Height; y++)
            for (int x = 0; x < (int)panel.Bounds.Width; x++)
            {
                int at = y * buffer.RowBytes + x * 4;
                // The passing green (#A8D58A) in either channel order the frame comes in.
                byte first = bytes[at], g = bytes[at + 1], third = bytes[at + 2];
                if (g > 180 && Math.Max(first, third) is > 140 and < 190 && Math.Min(first, third) < 160)
                    green++;
            }
        Assert.True(green > 40, $"{green} green pixels");
        window.Close();
    }

    [Fact]
    public void Usage_is_the_processes_share_of_the_processor_and_of_its_3D_engines()
    {
        Assert.True(ProcessUsage.Counts("pid_42_luid_0x00000000_0x0000D1F6_phys_0_eng_0_engtype_3D", "pid_42_"));
        Assert.False(ProcessUsage.Counts("pid_42_luid_0x00000000_0x0000D1F6_phys_0_eng_1_engtype_Copy", "pid_42_"));
        Assert.False(ProcessUsage.Counts("pid_420_luid_0x00000000_0x0000D1F6_phys_0_eng_0_engtype_3D", "pid_42_"));
        using var usage = new ProcessUsage();
        // A core kept busy for a while: the processor's share is above nought, and the card's is measured from the second sample.
        var busy = System.Diagnostics.Stopwatch.StartNew();
        double spin = 0;
        while (busy.ElapsedMilliseconds < 300)
            spin += Math.Sqrt(busy.ElapsedTicks);
        (double cpu, double? _) = usage.Sample();
        Assert.InRange(cpu, .1, 100);
        Thread.Sleep(100);
        (double _, double? gpu) = usage.Sample();
        Assert.NotNull(gpu);
        Assert.InRange(gpu!.Value, 0, 100);
        Assert.True(spin > 0);
    }

    [Fact]
    public void The_video_memory_is_what_the_process_holds_of_the_cards_budget()
    {
        GpuDevice gpu = TestGpu.Device();
        (ulong used, ulong budget) = gpu.Adapter.VideoMemory()!.Value;
        Assert.True(used > 0, $"{used}");
        Assert.True(budget > used, $"{used} of {budget}");
    }
}
