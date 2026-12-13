using System.Diagnostics;
using System.Runtime.InteropServices;
using HikariHopper.Views;

namespace HikariHopper.Tests;

// The 3D viewport's pacer: it ticks at every first, second, third or fourth vertical blank, by how long frames take.
// What it picks is worked out on the frames' own timestamps; the ticks are checked on a hidden window, skipped where no
// display reports its refresh rate. The ticks are timed on the wall clock, so the class runs on its own, after the
// tests that run in parallel: under their load the ticking thread wakes late.
[Collection(DisplayPacerCollection.Name)]
public sealed class DisplayPacerTests
{
    private const double Refresh = 1.0 / 360;

    /// <summary>A <see cref="Stopwatch"/> timestamp <paramref name="seconds"/> in (never 0, which is no time yet).</summary>
    private static long At(double seconds) => (long)((1 + seconds) * Stopwatch.Frequency);

    [Fact]
    public void Slow_frames_make_a_tick_one_refresh_longer_at_once_and_a_lone_one_does_not()
    {
        var divisor = new DisplayPacer.TickDivisor();
        // One frame past its slot among quick ones: still every refresh.
        for (int i = 0; i < 40; i++)
            divisor.FrameTook(i == 20 ? Refresh * 1.5 : Refresh * .5, Refresh, At(i * Refresh));
        Assert.Equal(1, divisor.Value);
        // Frames a little slower than two refreshes, a few in a row: two refreshes a tick, then three.
        double time = 1;
        for (int i = 0; i < 3; i++)
            divisor.FrameTook(Refresh * 2.2, Refresh, At(time += Refresh * 2.2));
        Assert.Equal(2, divisor.Value);
        for (int i = 0; i < 3; i++)
            divisor.FrameTook(Refresh * 2.2, Refresh, At(time += Refresh * 2.2));
        Assert.Equal(3, divisor.Value);
        // They fit three refreshes, so it stays there.
        for (int i = 0; i < 200; i++)
            divisor.FrameTook(Refresh * 2.2, Refresh, At(time += Refresh * 3));
        Assert.Equal(3, divisor.Value);
    }

    [Fact]
    public void Two_seconds_of_frames_with_room_to_spare_bring_the_ticks_back_a_refresh_at_a_time()
    {
        var divisor = new DisplayPacer.TickDivisor();
        double time = 0;
        for (int i = 0; i < 6; i++)
            divisor.FrameTook(Refresh * 2.2, Refresh, At(time += Refresh * 2.2));
        Assert.Equal(3, divisor.Value);
        // Fast frames, every 13 ms: three refreshes a tick for two seconds from the first, then two.
        double first = time + .013;
        while (time - first < 2.1)
        {
            divisor.FrameTook(Refresh * .5, Refresh, At(time += .013));
            Assert.Equal(time - first > 2 ? 2 : 3, divisor.Value);
        }
        // A frame that only just fits one refresh fewer starts the two seconds over.
        double start = time;
        while (time - start < 1.5)
            divisor.FrameTook(Refresh * .5, Refresh, At(time += .013));
        divisor.FrameTook(Refresh * .9, Refresh, At(time += .013));
        start = time;
        while (time - start < 1.9)
            divisor.FrameTook(Refresh * .5, Refresh, At(time += .013));
        Assert.Equal(2, divisor.Value);
        while (time - start < 2.1)
            divisor.FrameTook(Refresh * .5, Refresh, At(time += .013));
        Assert.Equal(1, divisor.Value);
    }

    [Fact]
    public void Slow_frames_slow_the_ticks_to_a_steady_whole_number_of_refreshes()
    {
        nint window = CreateWindowExW(0, "STATIC", "pacer", 0x80000000 /* WS_POPUP, never shown */, 0, 0, 320, 180, 0, 0, GetModuleHandleW(null), 0);
        Assert.NotEqual(0, window);
        var ticks = new List<long>();
        var pacer = new DisplayPacer(window, () =>
        {
            lock (ticks)
                ticks.Add(Stopwatch.GetTimestamp());
        });
        try
        {
            var wait = Stopwatch.StartNew();
            while (pacer.RefreshPeriod <= 0 && wait.Elapsed < TimeSpan.FromSeconds(1))
                Thread.Sleep(10);
            double refresh = pacer.RefreshPeriod;
            if (refresh <= 0)
                Assert.Skip("No display reports its refresh rate.");
            Assert.Equal(1, pacer.Divisor);
            for (int i = 0; i < 20 && pacer.Divisor < 3; i++)
                pacer.FrameTook(refresh * 2.2);
            Assert.Equal(3, pacer.Divisor);
            Thread.Sleep(100);
            lock (ticks)
                ticks.Clear();
            Thread.Sleep(500);
            int[] refreshes;
            lock (ticks)
                refreshes = [.. ticks.Zip(ticks.Skip(1), (a, b) => (int)Math.Round(Stopwatch.GetElapsedTime(a, b).TotalSeconds / refresh))];
            // Every third blank: a tick woken late by a busy machine is a little off, never most of them.
            Assert.True(refreshes.Count(count => count == 3) * 2 > refreshes.Length, $"Refreshes a tick: {string.Join(", ", refreshes)}");
        }
        finally
        {
            pacer.Dispose();
            DestroyWindow(window);
        }
    }

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)]
    private static extern nint GetModuleHandleW(string? name);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern nint CreateWindowExW(int exStyle, string className, string title, uint style, int x, int y, int width, int height,
        nint parent, nint menu, nint instance, nint param);

    [DllImport("user32.dll")]
    private static extern bool DestroyWindow(nint hwnd);
}

[CollectionDefinition(Name, DisableParallelization = true)]
public sealed class DisplayPacerCollection
{
    public const string Name = "Display pacer";
}
