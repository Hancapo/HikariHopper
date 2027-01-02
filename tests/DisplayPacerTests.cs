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

    [Theory]
    // Whole refreshes of a 360 Hz display: counted.
    [InlineData(360, 120, 1, 3)]
    [InlineData(360, 90, 1, 4)]
    [InlineData(360, 60, 1, 6)]
    [InlineData(360, 30, 1, 12)]
    [InlineData(360, 15, 1, 24)]
    // 59.94 Hz, as Windows gives it.
    [InlineData(59, 60, 1, 1)]
    [InlineData(59, 30, 1, 2)]
    // No whole number of them: timed.
    [InlineData(165, 60, 2, 0)]
    [InlineData(165, 120, 1, 0)]
    [InlineData(144, 60, 2, 0)]
    // A limit past the display's rate, none at all, and frames slower than the limit: the display's refreshes.
    [InlineData(60, 120, 1, 1)]
    [InlineData(165, 0, 2, 2)]
    [InlineData(165, 60, 3, 3)]
    public void A_limit_counts_refreshes_where_it_is_a_whole_number_of_them_and_is_timed_where_it_is_not(int display, int limit, int slowed, int refreshes)
    {
        DisplayPacer.TickPlan plan = DisplayPacer.TickPlan.For(1.0 / display, limit > 0 ? 1.0 / limit : 0, slowed);

        Assert.Equal(refreshes, plan.Refreshes);
        Assert.Equal(refreshes > 0 ? (double)refreshes / display : 1.0 / limit, plan.Seconds, 6);
    }

    [Fact]
    public void Frames_slower_than_a_limit_slow_its_ticks_and_come_back_to_it_never_past_it()
    {
        var divisor = new DisplayPacer.TickDivisor();
        double time = 0;
        void Frames(int count, double seconds, double every)
        {
            for (int i = 0; i < count; i++)
                divisor.FrameTook(seconds, Refresh, At(time += every), 1.0 / 60);
        }
        // Quick frames stay at six refreshes, however long they are quick.
        Frames(300, .002, 1.0 / 60);
        Assert.Equal(6, divisor.Value);
        Frames(3, .018, .018);
        Assert.Equal(7, divisor.Value);
        Frames(150, .002, 7 * Refresh);
        Assert.Equal(6, divisor.Value);
        // No limit: every refresh again, at once.
        divisor.FrameTook(.001, Refresh, At(time += .01));
        Assert.Equal(1, divisor.Value);
    }

    [Theory]
    [InlineData(30)]
    [InlineData(60)]
    [InlineData(90)]
    [InlineData(120)]
    public void A_limits_ticks_are_as_many_as_it_says_and_evenly_apart(int limit) => Ticking((pacer, take) =>
    {
        pacer.Limit(1.0 / limit, 1.0 / limit);
        Thread.Sleep(100);
        double[] apart = take(600);
        double target = Math.Max(1.0 / limit, pacer.RefreshPeriod);

        Assert.InRange(apart.Average(), target * .95, target * 1.05);
        // A tick woken late by a busy machine is off, never most of them.
        Assert.True(apart.Count(each => Math.Abs(each - target) < .0015) * 2 > apart.Length, string.Join(", ", apart.Select(each => $"{each * 1000:0.0}")));
    });

    [Fact]
    public void Another_program_in_front_holds_the_ticks_back_until_the_app_is_again()
    {
        bool? behind = false;
        Ticking((pacer, take) =>
        {
            pacer.Limit(0, 1.0 / 15);
            Assert.False(pacer.HeldBack);
            int front = take(300).Length;
            behind = true;
            Thread.Sleep(100);
            Assert.True(pacer.HeldBack);
            Assert.InRange(take(600).Average(), .060, .073);
            // Windows with none in front for a moment: as before.
            behind = null;
            Thread.Sleep(100);
            Assert.True(pacer.HeldBack);
            behind = false;
            Thread.Sleep(100);
            Assert.False(pacer.HeldBack);
            Assert.InRange(take(300).Length, front / 2, front * 2);
            // Not limited there: nothing is held back.
            pacer.Limit(0, 0);
            behind = true;
            Thread.Sleep(50);
            Assert.False(pacer.HeldBack);
        }, () => behind);
    }

    [Fact]
    public void A_frame_out_of_turn_starts_the_wait_for_the_next_tick_over() => Ticking((pacer, take) =>
    {
        pacer.Limit(.1, .1);
        Thread.Sleep(250);
        long ticked = last;
        while (Volatile.Read(ref last) == ticked)
            Thread.Sleep(1);
        // Most of the way to the next tick.
        Thread.Sleep(70);
        Assert.InRange(pacer.Left, 0, .035);
        pacer.Restart();
        Assert.InRange(pacer.Left, .08, .1);
        long again = Stopwatch.GetTimestamp(), before = last;
        while (Volatile.Read(ref last) == before)
            Thread.Sleep(1);
        Assert.InRange(Stopwatch.GetElapsedTime(again, last).TotalSeconds, .085, .15);
        // One that couldn't be drawn is asked for again long before the next is due.
        long retried = Stopwatch.GetTimestamp();
        before = last;
        pacer.Retry();
        while (Volatile.Read(ref last) == before)
            Thread.Sleep(1);
        Assert.InRange(Stopwatch.GetElapsedTime(retried, last).TotalSeconds, 0, .06);
    });

    private long last;

    // A pacer on a hidden window; what it's given takes the times between its ticks over so many milliseconds.
    private void Ticking(Action<DisplayPacer, Func<int, double[]>> check, Func<bool?>? behind = null)
    {
        nint window = CreateWindowExW(0, "STATIC", "pacer", 0x80000000 /* WS_POPUP, never shown */, 0, 0, 320, 180, 0, 0, GetModuleHandleW(null), 0);
        Assert.NotEqual(0, window);
        var ticks = new List<long>();
        var pacer = new DisplayPacer(window, () =>
        {
            Volatile.Write(ref last, Stopwatch.GetTimestamp());
            lock (ticks)
                ticks.Add(last);
        }, behind ?? (() => false));
        try
        {
            var wait = Stopwatch.StartNew();
            while (pacer.RefreshPeriod <= 0 && wait.Elapsed < TimeSpan.FromSeconds(1))
                Thread.Sleep(10);
            if (pacer.RefreshPeriod <= 0)
                Assert.Skip("No display reports its refresh rate.");
            check(pacer, milliseconds =>
            {
                lock (ticks)
                    ticks.Clear();
                Thread.Sleep(milliseconds);
                lock (ticks)
                    return [.. ticks.Zip(ticks.Skip(1), (a, b) => Stopwatch.GetElapsedTime(a, b).TotalSeconds)];
            });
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
