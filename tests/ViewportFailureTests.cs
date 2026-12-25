using System.Runtime.CompilerServices;
using HikariHopper.Gpu;
using HikariHopper.Rendering;
using HikariHopper.Views;

namespace HikariHopper.Tests;

/// <summary>A 3D view whose drawing fails stops and says why; the app, and its other windows, go on.</summary>
public sealed class ViewportFailureTests
{
    // The headless host has no native window: a renderer of its own, and its frame drawn as a paint would.
    [UnsafeAccessor(UnsafeAccessorKind.Field, Name = "renderer")]
    private static extern ref ViewportRenderer? Renderer(ViewportHost host);

    [UnsafeAccessor(UnsafeAccessorKind.Method, Name = "Draw")]
    private static extern void Draw(ViewportHost host);

    public static TheoryData<Exception> Failures => [
        new GpuException("The bind groups' descriptors are all in use."),
        new SharpGen.Runtime.SharpGenException(unchecked((int)0x8007000E), "Out of memory"),
        new InvalidOperationException("The frame's targets can't be made"),
    ];

    [AvaloniaTheory(DisableDiscoveryEnumeration = true)]
    [MemberData(nameof(Failures))]
    public void A_frame_the_GPU_cant_draw_stops_the_view_with_why(Exception failure)
    {
        ThreadPriority priority = Thread.CurrentThread.Priority;
        GpuDevice gpu = TestGpu.Device();
        lock (gpu.Gate)
        {
            var host = new ViewportHost();
            Renderer(host) = new ViewportRenderer(gpu);
            Exception? told = null;
            host.Failed += error => told = error;
            host.Drawing += (_, _) => throw failure;
            try
            {
                Draw(host);
            }
            finally
            {
                Thread.CurrentThread.Priority = priority;
            }
            TestWait.Pump(20);
            Assert.Same(failure, told);
            Assert.Null(Renderer(host));
        }
    }
}
