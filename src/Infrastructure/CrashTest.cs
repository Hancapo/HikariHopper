using System.Runtime.InteropServices;

namespace HikariHopper.Infrastructure;

/// <summary>
/// Crashes the app on purpose, for the tests of what a crash leaves behind (CrashDumpTests): in native code, as a
/// driver would, or with a .NET exception nothing catches. Windows' "stopped working" box is kept away.
/// </summary>
internal static partial class CrashTest
{
    public static int Run(string kind)
    {
        // SEM_FAILCRITICALERRORS | SEM_NOGPFAULTERRORBOX: no box to wait on.
        SetErrorMode(0x1 | 0x2);
        switch (kind)
        {
            case "native":
                // An access violation in ntdll: native code, where .NET's handlers don't look.
                RtlMoveMemory(1, 1, 16);
                break;
            case "managed":
                var thread = new Thread(() => throw new InvalidOperationException("A crash test's exception")) { Name = "crash-test" };
                thread.Start();
                thread.Join();
                break;
        }
        return 2;
    }

    [LibraryImport("kernel32.dll")]
    private static partial uint SetErrorMode(uint mode);

    [LibraryImport("kernel32.dll")]
    private static partial void RtlMoveMemory(nint destination, nint source, nuint length);
}
