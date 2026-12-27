using System.Runtime.InteropServices;
using HikariHopper.Core;

namespace HikariHopper.Tests;

/// <summary>The UI thread's waits for the other cores, during which it handles no window messages.</summary>
public sealed class QuietWaitTests
{
    private const uint Asked = 0x0400;

    private delegate nint Procedure(nint window, uint message, nint wParam, nint lParam);

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void A_message_sent_while_it_waits_is_handled_after(bool quiet)
    {
        bool waiting = false, during = false, after = false;
        Exception? failed = null;
        var ui = new Thread(() =>
        {
            try
            {
                nint window = CreateWindowExW(0, "STATIC", "", 0, 0, 0, 1, 1, -3, 0, 0, 0);
                Procedure procedure = (h, message, w, l) =>
                {
                    if (message != Asked)
                        return DefWindowProcW(h, message, w, l);
                    during |= waiting;
                    after |= !waiting;
                    return 1;
                };
                SetWindowLongPtrW(window, -4, Marshal.GetFunctionPointerForDelegate(procedure));
                using var started = new ManualResetEventSlim();
                Thread self = Thread.CurrentThread;
                void Work(int _)
                {
                    // This thread's part ends once another's has begun, so it always has one to wait for.
                    if (Thread.CurrentThread == self)
                    {
                        while (!started.IsSet)
                            Thread.SpinWait(20);
                        waiting = true;
                        return;
                    }
                    started.Set();
                    SendNotifyMessageW(window, Asked, 0, 0);
                    Thread.Sleep(200);
                }
                SynchronizationContext? before = SynchronizationContext.Current;
                if (quiet)
                    QuietWait.For(8, Work);
                else
                    Parallel.For(0, 8, Work);
                waiting = false;
                Assert.Same(before, SynchronizationContext.Current);
                PeekMessageW(out _, window, 0, 0, 0);
                GC.KeepAlive(procedure);
                DestroyWindow(window);
            }
            catch (Exception error)
            {
                failed = error;
            }
        });
        ui.SetApartmentState(ApartmentState.STA);
        ui.Start();
        Assert.True(ui.Join(TimeSpan.FromSeconds(20)));
        Assert.Null(failed);
        // .NET's own wait handles it meanwhile: what the quiet one is for.
        Assert.Equal(!quiet, during);
        if (quiet)
            Assert.True(after);
    }

    [Fact]
    public void A_single_one_runs_on_the_same_thread()
    {
        Thread? on = null;
        QuietWait.For(1, i =>
        {
            Assert.Equal(0, i);
            on = Thread.CurrentThread;
        });
        Assert.Same(Thread.CurrentThread, on);
        QuietWait.For(0, _ => Assert.Fail("There's none to run."));
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct Message
    {
        public nint Window;
        public uint Id;
        public nint W, L;
        public uint Time;
        public int X, Y;
    }

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern nint CreateWindowExW(int extended, string kind, string name, int style, int x, int y, int width, int height, nint parent, nint menu, nint module, nint data);

    [DllImport("user32.dll")]
    private static extern nint SetWindowLongPtrW(nint window, int index, nint value);

    [DllImport("user32.dll")]
    private static extern nint DefWindowProcW(nint window, uint message, nint wParam, nint lParam);

    [DllImport("user32.dll")]
    private static extern int SendNotifyMessageW(nint window, uint message, nint wParam, nint lParam);

    [DllImport("user32.dll")]
    private static extern int PeekMessageW(out Message message, nint window, uint first, uint last, uint remove);

    [DllImport("user32.dll")]
    private static extern int DestroyWindow(nint window);
}
