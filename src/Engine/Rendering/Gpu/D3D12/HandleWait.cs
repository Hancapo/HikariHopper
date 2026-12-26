using System.Runtime.InteropServices;

namespace HikariHopper.Gpu;

/// <summary>
/// Waits for a system handle with nothing else running meanwhile: .NET's own waits hand the UI thread its messages as
/// they wait, which would start another frame inside the one waiting.
/// </summary>
internal static partial class HandleWait
{
    /// <summary>Whether the handle was signalled within <paramref name="milliseconds"/>; at once with 0.</summary>
    public static bool For(nint handle, int milliseconds) => WaitForSingleObject(handle, (uint)Math.Max(0, milliseconds)) == 0;

    public static void Close(nint handle) => CloseHandle(handle);

    [LibraryImport("kernel32.dll")]
    private static partial uint WaitForSingleObject(nint handle, uint milliseconds);

    [LibraryImport("kernel32.dll")]
    private static partial int CloseHandle(nint handle);
}
