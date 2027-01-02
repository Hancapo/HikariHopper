using System.Diagnostics;
using System.Runtime.InteropServices;

namespace HikariHopper.Views;

/// <summary>
/// Calls <c>tick</c> on a thread of its own at a steady rate the frames keep up with (after RedFury's, which ticked at
/// every vertical blank): every refresh of the monitor showing a window, or every second, third or fourth
/// (<see cref="FrameTook"/> picks which). Frames a little slower than a fast display's refresh (2.8 ms at 360 Hz) went
/// out unevenly, every 3 to 8 ms, and on a variable refresh display (G-SYNC, FreeSync) each was shown as it came; an
/// even rate reads as smoother than a faster uneven one. A tick is every first, second, third or fourth vertical blank,
/// so its frame is ready for the refresh it's shown at.
/// <para>A limit (<see cref="Limit"/>) that is a whole number of refreshes counts them too. One that isn't (60 on a display
/// of 165) would go out every two or three of them; its ticks are timed instead, as far apart as it says.</para>
/// </summary>
internal sealed partial class DisplayPacer : IDisposable
{
    private readonly nint window;
    private readonly Action tick;
    private readonly Func<bool?> behind;
    private readonly Thread thread;
    private volatile bool stopped;
    private double period = 1.0 / 60;

    // Refreshes a tick, and the display's refresh period as Windows has it (0 when it doesn't say).
    private readonly TickDivisor divisor = new();
    private double refreshPeriod;

    // The shortest time between ticks, in front and behind other programs; 0 for none.
    private double frontLimit, backgroundLimit;
    private volatile bool background;
    // A tick asked for out of turn (Retry), and when the count between ticks starts over (Restart; a Stopwatch timestamp).
    private volatile bool retry;
    private long restart;
    // When the last tick was, or what stands for it: what the next is timed from (a Stopwatch timestamp).
    private long tickedAt;

    /// <param name="window">The window whose monitor it keeps in step with, wherever that goes.</param>
    /// <param name="tick">A frame is due; on the pacer's thread.</param>
    /// <param name="behind">Whether another program is in front, or null when that can't be said; Windows is asked by default.</param>
    public DisplayPacer(nint window, Action tick, Func<bool?>? behind = null)
    {
        this.behind = behind ?? AnotherInFront;
        this.window = window;
        this.tick = tick;
        thread = new Thread(Run) { IsBackground = true, Name = "HikariHopper display pacer", Priority = ThreadPriority.AboveNormal };
        thread.Start();
    }

    /// <summary>The time between ticks in seconds, smoothed; 1/60 until measured.</summary>
    public double Period => Volatile.Read(ref period);

    /// <summary>How many of the display's refreshes a tick is.</summary>
    public int Divisor => divisor.Value;

    /// <summary>The display's refresh period in seconds, once a vertical blank has been waited for; 0 before, or when Windows doesn't say.</summary>
    public double RefreshPeriod => Volatile.Read(ref refreshPeriod);

    /// <summary>
    /// Ticks no closer than so many seconds while the app is in front, and while another program is; 0 for as often as the
    /// display refreshes. The app is in front while any of its windows is.
    /// </summary>
    public void Limit(double front, double behind)
    {
        Volatile.Write(ref frontLimit, front);
        Volatile.Write(ref backgroundLimit, behind);
    }

    /// <summary>Whether ticks are held back because another program is in front.</summary>
    public bool HeldBack => background && Volatile.Read(ref backgroundLimit) > 0;

    /// <summary>The limit now, in seconds between ticks; 0 for none.</summary>
    public double CurrentLimit => Volatile.Read(ref background ? ref backgroundLimit : ref frontLimit);

    /// <summary>The time between ticks as they're meant to be, in seconds; 0 when Windows doesn't say how fast the display is.</summary>
    public double Target => TickPlan.For(RefreshPeriod, CurrentLimit, divisor.Value).Seconds;

    /// <summary>How long until the next tick, in seconds: none or less when it's due.</summary>
    public double Left => Target - Stopwatch.GetElapsedTime(Math.Max(Volatile.Read(ref tickedAt), Volatile.Read(ref restart))).TotalSeconds;

    /// <summary>A frame begins now, out of turn: the next tick comes a whole time after it, so no two frames go out close together.</summary>
    public void Restart() => Interlocked.Exchange(ref restart, Stopwatch.GetTimestamp());

    /// <summary>The last tick's frame couldn't be drawn: another tick at the next refresh, rather than a whole limit later.</summary>
    public void Retry() => retry = true;

    /// <summary>
    /// A frame took this long, from the UI thread: frames running past their slot (a few in half a second) make a tick
    /// one refresh longer at once; two seconds of frames short enough for one refresh fewer make it shorter.
    /// </summary>
    public void FrameTook(double seconds)
    {
        double refresh = Volatile.Read(ref refreshPeriod);
        if (refresh > 0)
            divisor.FrameTook(seconds, refresh, Stopwatch.GetTimestamp(), CurrentLimit);
    }

    private void Run()
    {
        using var blank = new VerticalBlank();
        using var timer = new PreciseTimer();
        long previous = 0;
        while (!stopped)
        {
            background = InBackground();
            TickPlan plan = blank.Ready(window) ? TickPlan.For(blank.RefreshPeriod, CurrentLimit, divisor.Value) : default;
            if (plan.Refreshes == 0 && plan.Seconds > 0)
            {
                Volatile.Write(ref refreshPeriod, blank.RefreshPeriod);
                if (Timed(timer, plan.Seconds, ref previous))
                    tick();
                continue;
            }
            // A display that is off or being reconfigured has no vertical blank: wait a coarse period instead.
            if (blank.Wait(window))
            {
                Volatile.Write(ref refreshPeriod, blank.RefreshPeriod);
                if (Interlocked.Exchange(ref restart, 0) is > 0 and long again)
                    Volatile.Write(ref tickedAt, previous = again);
                // Every so many blanks: one sooner than its slot, by more than half a refresh, isn't the tick's.
                if (previous != 0 && blank.RefreshPeriod > 0 && !retry
                    && Stopwatch.GetElapsedTime(previous).TotalSeconds < blank.RefreshPeriod * (plan.Refreshes - .5))
                    continue;
                retry = false;
                long now = Stopwatch.GetTimestamp();
                double interval = previous == 0 ? 0 : Stopwatch.GetElapsedTime(previous, now).TotalSeconds;
                // A gap from a monitor change or a stalled wait isn't the refresh period.
                if (interval is > .001 and < .1)
                    Volatile.Write(ref period, period * .9 + interval * .1);
                previous = now;
                Volatile.Write(ref tickedAt, now);
            }
            else
            {
                // Nothing to keep in step with, but a limit is still one.
                Thread.Sleep(Math.Max(8, (int)(CurrentLimit * 1000)));
                previous = 0;
            }
            if (!stopped)
                tick();
        }
    }

    // Waits for a tick that is timed, or for a moment of it, as what it's timed by can change meanwhile; whether it's due.
    private bool Timed(PreciseTimer timer, double seconds, ref long previous)
    {
        long now = Stopwatch.GetTimestamp();
        if (Interlocked.Exchange(ref restart, 0) is > 0 and long again)
            Volatile.Write(ref tickedAt, previous = again);
        // A frame that had no room tries again soon, its slot still the same.
        if (retry)
        {
            retry = false;
            timer.Wait(RetryWait);
            return !stopped;
        }
        long slot = (long)(seconds * Stopwatch.Frequency), due = previous == 0 ? now : previous + slot;
        double left = (due - now) / (double)Stopwatch.Frequency;
        if (left > Glance)
        {
            timer.Wait(Glance - SpinTime);
            return false;
        }
        // The timer wakes up to half a millisecond late, which would be seen: the last of it is spun, except in the
        // background, where no one is looking that closely.
        if (left > SpinTime)
            timer.Wait(left - SpinTime);
        if (!background)
            while (Stopwatch.GetTimestamp() < due)
                Thread.SpinWait(20);
        if (stopped || Volatile.Read(ref restart) != 0)
            return false;
        // The next is timed from when this one was due, so lateness doesn't add up; from now after a pause.
        previous = Stopwatch.GetTimestamp() - due > slot ? Stopwatch.GetTimestamp() : due;
        Volatile.Write(ref tickedAt, previous);
        return true;
    }

    // The longest the thread waits without looking at what changed, what it spins for, and a frame's wait for room.
    private const double Glance = .01, SpinTime = .0008, RetryWait = .004;

    // No window is in front for a moment as one gives way to another: nothing changes meanwhile.
    private bool InBackground() => behind() ?? background;

    private static bool? AnotherInFront() => GetForegroundWindow() is var front and not 0 && GetWindowThreadProcessId(front, out uint process) != 0
        ? process != (uint)Environment.ProcessId : null;

    // A wait lasts a refresh period at most, so stopping never holds the UI for long.
    public void Dispose()
    {
        stopped = true;
        if (Thread.CurrentThread != thread)
            thread.Join(250);
    }

    /// <summary>
    /// How many refreshes a tick is (1 to <see cref="Max"/>, or one more than a limit has), from the frames seen: how
    /// many, how many ran past their slot, since when, and since when all were short enough for a faster rate. Its clock
    /// is the frames' timestamps, so tests give their own.
    /// </summary>
    internal sealed class TickDivisor
    {
        public const int Max = 4;
        private volatile int value = 1;
        private double limit;
        private int least = 1;
        private int windowFrames, windowLate;
        private long windowStart, fastSince;

        public int Value => value;

        /// <summary>A frame took <paramref name="seconds"/> on a display refreshing every <paramref name="refresh"/>
        /// seconds, ending at <paramref name="now"/> (a <see cref="Stopwatch"/> timestamp), ticks being no closer than
        /// <paramref name="limit"/> seconds.</summary>
        public void FrameTook(double seconds, double refresh, long now, double limit = 0)
        {
            // Another limit: the refreshes that fit in it, until frames take longer than it does.
            if (limit != this.limit)
            {
                this.limit = limit;
                value = least = Math.Max(1, (int)(limit / refresh + TickPlan.Close));
                (windowStart, fastSince) = (0, 0);
            }
            int current = value;
            double slot = TickPlan.For(refresh, limit, current).Seconds;
            if (windowStart == 0 || Stopwatch.GetElapsedTime(windowStart, now).TotalSeconds > .5)
                (windowStart, windowFrames, windowLate) = (now, 0, 0);
            windowFrames++;
            if (seconds > slot)
                windowLate++;
            if (windowLate >= Math.Max(3, windowFrames / 20) && current < Math.Max(Max, least + 1))
            {
                value = current + 1;
                (windowStart, fastSince) = (0, 0);
                return;
            }
            // A rate one refresh faster, with room to spare.
            if (current > least && seconds < TickPlan.For(refresh, limit, current - 1).Seconds * .8)
            {
                fastSince = fastSince == 0 ? now : fastSince;
                if (Stopwatch.GetElapsedTime(fastSince, now).TotalSeconds > 2)
                {
                    value = current - 1;
                    (windowStart, fastSince) = (0, 0);
                }
            }
            else
                fastSince = 0;
        }
    }

    /// <summary>
    /// What a tick is: so many <paramref name="Refreshes"/> of the display, or, at 0, timed; and how long that is.
    /// </summary>
    internal readonly record struct TickPlan(int Refreshes, double Seconds)
    {
        /// <summary>How near a limit is to a whole number of refreshes to be one: Windows gives 59.94 Hz as 59.</summary>
        internal const double Close = .03;

        /// <summary>On a display refreshing every <paramref name="refresh"/> seconds, no sooner than <paramref name="limit"/> and no fewer than <paramref name="refreshes"/>.</summary>
        public static TickPlan For(double refresh, double limit, int refreshes)
        {
            if (refresh <= 0)
                return new TickPlan(limit > 0 ? 0 : 1, limit);
            // No limit, or one that frames (or the display) are slower than.
            if (limit <= refreshes * refresh * (1 + Close))
                return new TickPlan(refreshes, refreshes * refresh);
            int whole = (int)Math.Round(limit / refresh);
            return Math.Abs(whole * refresh - limit) <= limit * Close ? new TickPlan(whole, whole * refresh) : new TickPlan(0, limit);
        }
    }

    // A timer that wakes within half a millisecond, where the usual ones take up to fifteen.
    private sealed class PreciseTimer : IDisposable
    {
        private readonly nint timer = CreateWaitableTimerExW(0, 0, 2 /* high resolution */, 0x1F0003);

        public void Wait(double seconds)
        {
            long due = -(long)(seconds * 10_000_000);
            if (due >= 0)
                return;
            // Before Windows 10 1803 there is none.
            if (timer == 0 || SetWaitableTimer(timer, in due, 0, 0, 0, 0) == 0)
                Thread.Sleep(1);
            else
                WaitForSingleObject(timer, 1000);
        }

        public void Dispose()
        {
            if (timer != 0)
                CloseHandle(timer);
        }
    }

    private sealed unsafe class VerticalBlank : IDisposable
    {
        private nint monitor;
        private uint adapter;
        private uint source;
        private bool open;

        /// <summary>The display's refresh period in seconds, as Windows has its mode; 0 when it doesn't say.</summary>
        public double RefreshPeriod { get; private set; }

        /// <summary>Follows the window to its monitor; whether it has one to wait for.</summary>
        public bool Ready(nint window)
        {
            // The nearest monitor follows the window from display to display.
            nint current = MonitorFromWindow(window, 2);
            if (!open || current != monitor)
            {
                Close();
                monitor = current;
                open = current != 0 && Open(current);
            }
            return open;
        }

        public bool Wait(nint window)
        {
            if (!Ready(window))
                return false;
            var wait = new WaitForVerticalBlankEvent { Adapter = adapter, Source = source };
            if (D3DKMTWaitForVerticalBlankEvent(&wait) == 0)
                return true;
            Close();
            return false;
        }

        private bool Open(nint display)
        {
            var info = new MonitorInfoEx { Size = sizeof(MonitorInfoEx) };
            if (GetMonitorInfoW(display, &info) == 0)
                return false;
            // Its refresh rate, from its current mode (0 and 1 mean the hardware's default).
            var mode = new DisplayMode { Size = (ushort)sizeof(DisplayMode) };
            RefreshPeriod = EnumDisplaySettingsW(info.Device, -1, &mode) != 0 && mode.Frequency > 1 ? 1.0 / mode.Frequency : 0;
            nint dc = CreateDCW(info.Device, null, null, 0);
            if (dc == 0)
                return false;
            try
            {
                var request = new OpenAdapterFromHdc { Dc = dc };
                if (D3DKMTOpenAdapterFromHdc(&request) != 0)
                    return false;
                adapter = request.Adapter;
                source = request.Source;
                return true;
            }
            finally
            {
                DeleteDC(dc);
            }
        }

        private void Close()
        {
            if (!open)
                return;
            var close = new CloseAdapter { Adapter = adapter };
            D3DKMTCloseAdapter(&close);
            open = false;
        }

        public void Dispose() => Close();
    }

    // DEVMODEW, as far as the display's frequency.
    [StructLayout(LayoutKind.Explicit, Size = 220)]
    private struct DisplayMode
    {
        [FieldOffset(68)]
        public ushort Size;

        [FieldOffset(184)]
        public uint Frequency;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct OpenAdapterFromHdc
    {
        public nint Dc;
        public uint Adapter;
        public uint LuidLow;
        public int LuidHigh;
        public uint Source;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct WaitForVerticalBlankEvent
    {
        public uint Adapter;
        public uint Device;
        public uint Source;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct CloseAdapter
    {
        public uint Adapter;
    }

    [StructLayout(LayoutKind.Sequential)]
    private unsafe struct MonitorInfoEx
    {
        public int Size;
        public int L0, T0, R0, B0, L1, T1, R1, B1;
        public uint Flags;
        public fixed char Device[32];
    }

    [LibraryImport("user32.dll")]
    private static partial nint GetForegroundWindow();

    [LibraryImport("user32.dll")]
    private static partial uint GetWindowThreadProcessId(nint window, out uint process);

    [LibraryImport("kernel32.dll")]
    private static partial nint CreateWaitableTimerExW(nint attributes, nint name, uint flags, uint access);

    [LibraryImport("kernel32.dll")]
    private static partial int SetWaitableTimer(nint timer, in long due, int period, nint done, nint argument, int resume);

    [LibraryImport("kernel32.dll")]
    private static partial uint WaitForSingleObject(nint handle, uint milliseconds);

    [LibraryImport("kernel32.dll")]
    private static partial int CloseHandle(nint handle);

    [LibraryImport("user32.dll")]
    private static partial nint MonitorFromWindow(nint window, uint flags);

    [LibraryImport("user32.dll")]
    private static unsafe partial int GetMonitorInfoW(nint monitor, MonitorInfoEx* info);

    [LibraryImport("gdi32.dll")]
    private static unsafe partial nint CreateDCW(char* driver, char* device, char* output, nint mode);

    [LibraryImport("gdi32.dll")]
    private static partial int DeleteDC(nint dc);

    [LibraryImport("gdi32.dll")]
    private static unsafe partial int D3DKMTOpenAdapterFromHdc(OpenAdapterFromHdc* request);

    [LibraryImport("gdi32.dll")]
    private static unsafe partial int D3DKMTWaitForVerticalBlankEvent(WaitForVerticalBlankEvent* wait);

    [LibraryImport("gdi32.dll")]
    private static unsafe partial int D3DKMTCloseAdapter(CloseAdapter* close);

    [LibraryImport("user32.dll")]
    private static unsafe partial int EnumDisplaySettingsW(char* device, int mode, DisplayMode* settings);
}
