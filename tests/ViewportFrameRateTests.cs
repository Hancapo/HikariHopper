using System.Runtime.InteropServices;
using HikariHopper.Rendering;

namespace HikariHopper.Tests;

// A viewport's frame rate on a hidden window: in step with the display, or unlocked, its swap chain presenting at once.
public sealed class ViewportFrameRateTests
{
    [Fact]
    public void An_unlocked_frame_rate_presents_at_once_where_the_window_can_and_draws_as_before()
    {
        // Skipped without a GPU to draw with, before there is a window to leave behind.
        GpuDevice gpu = TestGpu.Device();
        nint window = CreateWindowExW(0, "STATIC", "frames", 0x80000000 /* WS_POPUP, never shown */, 0, 0, 320, 180, 0, 0, GetModuleHandleW(null), 0);
        Assert.NotEqual(0, window);
        try
        {
            lock (gpu.Gate)
            {
                var renderer = new ViewportRenderer(window, GetModuleHandleW(null), 320, 180);
                try
                {
                    gpu.Device.PushErrorScope(HikariHopper.Gpu.ErrorFilter.Validation);
                    Assert.Equal(HikariHopper.Gpu.PresentMode.Fifo, renderer.SurfacePresentMode);
                    for (int i = 0; i < 5; i++)
                        renderer.Draw();
                    renderer.UnlockedFrameRate = true;
                    // Immediately where the window can, else into a mailbox; only where it can do neither, as before.
                    IReadOnlyList<HikariHopper.Gpu.PresentMode> modes = renderer.SurfacePresentModes;
                    Assert.Equal(modes.Contains(HikariHopper.Gpu.PresentMode.Immediate) ? HikariHopper.Gpu.PresentMode.Immediate
                        : modes.Contains(HikariHopper.Gpu.PresentMode.Mailbox) ? HikariHopper.Gpu.PresentMode.Mailbox : HikariHopper.Gpu.PresentMode.Fifo,
                        renderer.SurfacePresentMode);
                    for (int i = 0; i < 5; i++)
                        renderer.Draw();
                    renderer.UnlockedFrameRate = false;
                    Assert.Equal(HikariHopper.Gpu.PresentMode.Fifo, renderer.SurfacePresentMode);
                    renderer.Draw();
                    var (type, message) = gpu.Device.PopErrorScopeSync(5_000_000_000);
                    Assert.True(type == HikariHopper.Gpu.ErrorType.NoError, message);
                }
                finally
                {
                    renderer.Dispose();
                }
            }
        }
        finally
        {
            DestroyWindow(window);
        }
    }

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)]
    private static extern nint GetModuleHandleW(string? name);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern nint CreateWindowExW(uint exStyle, string className, string windowName, uint style, int x, int y, int width, int height,
        nint parent, nint menu, nint instance, nint param);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool DestroyWindow(nint window);
}
