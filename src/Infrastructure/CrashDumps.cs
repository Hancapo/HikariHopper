using System.Diagnostics;
using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;
using Serilog;
using Serilog.Core;

namespace HikariHopper.Infrastructure;

/// <summary>
/// A minidump of the app as it crashed, in the log folder's dumps, the last five kept: a native crash (an access
/// violation in a driver, say) is caught by the process's unhandled exception filter, which .NET never sees, and a
/// .NET exception nothing caught is dumped as the log writes it. The dump holds every thread's stack and the memory they
/// point at, enough to see where it went down with the build's symbols (release.ps1 keeps them).
/// </summary>
internal static unsafe partial class CrashDumps
{
    private const int DumpsKept = 5;
    private const int ContinueSearch = 0;
    // MiniDumpWithIndirectlyReferencedMemory | MiniDumpWithDataSegs | MiniDumpWithHandleData | MiniDumpWithUnloadedModules
    // | MiniDumpWithThreadInfo | MiniDumpWithProcessThreadData: stacks, what they point at, and the modules, not the heap.
    private const uint DumpType = 0x40 | 0x1 | 0x4 | 0x20 | 0x1000 | 0x100;

    private static nint previousFilter;
    private static int dumping;

    /// <summary>Where the dumps go: the log folder's dumps.</summary>
    public static string Folder => Path.Combine(AppLog.Folder, "dumps");

    /// <summary>Catches native crashes from here on, ahead of whatever filter was set before (which still runs after).</summary>
    public static void Install() => previousFilter = SetUnhandledExceptionFilter(&Filter);

    // The process's last chance at an exception nothing handled: dumped and logged, then handed on to the filter before
    // (the runtime's) and Windows, which still report it.
    [UnmanagedCallersOnly]
    private static int Filter(ExceptionPointers* pointers)
    {
        if (Interlocked.Exchange(ref dumping, 1) == 0)
        {
            try
            {
                uint code = pointers->ExceptionRecord->ExceptionCode;
                nint address = pointers->ExceptionRecord->ExceptionAddress;
                string? dump = Write(pointers);
                Log.ForContext(Constants.SourceContextPropertyName, "Crash").Fatal(
                    "Native crash: exception 0x{Code:X8} at {Location} on thread {Thread}; dump {Dump}",
                    code, Where(address), Environment.CurrentManagedThreadId, dump ?? "not written");
                Log.CloseAndFlush();
            }
            catch
            {
                // Nothing more can be done going down; Windows still has it.
            }
        }
        return previousFilter != 0 ? ((delegate* unmanaged<ExceptionPointers*, int>)previousFilter)(pointers) : ContinueSearch;
    }

    /// <summary>A dump of the app now, for a .NET exception nothing caught; its path, or none when it couldn't be written.</summary>
    public static string? WriteNow() => Interlocked.Exchange(ref dumping, 1) == 0 ? Write(null) : null;

    // The dump, with the exception's record when there's one; the oldest past the last few deleted.
    private static string? Write(ExceptionPointers* pointers)
    {
        try
        {
            Directory.CreateDirectory(Folder);
            string path = Path.Combine(Folder, $"hikarihopper-{DateTime.Now:yyyyMMdd-HHmmss}-{Environment.ProcessId}.dmp");
            using (FileStream file = new(path, FileMode.Create, FileAccess.ReadWrite, FileShare.None))
            {
                var exception = new MinidumpExceptionInformation { ThreadId = GetCurrentThreadId(), ExceptionPointers = pointers, ClientPointers = 0 };
                if (!MiniDumpWriteDump(Process.GetCurrentProcess().Handle, (uint)Environment.ProcessId, file.SafeFileHandle, DumpType,
                    pointers is null ? null : &exception, 0, 0))
                {
                    file.Close();
                    File.Delete(path);
                    return null;
                }
            }
            foreach (FileInfo old in new DirectoryInfo(Folder).GetFiles("hikarihopper-*.dmp").OrderByDescending(f => f.LastWriteTimeUtc).Skip(DumpsKept))
                old.Delete();
            return path;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    /// <summary>Where an address is: its module and offset in it ("nvwgf2umx.dll+0x1A2B3C"), or the address.</summary>
    internal static string Where(nint address)
    {
        if (!GetModuleHandleExW(0x4 | 0x2 /* FROM_ADDRESS | UNCHANGED_REFCOUNT */, address, out nint module) || module == 0)
            return $"0x{address:X}";
        char* name = stackalloc char[260];
        uint length = GetModuleFileNameW(module, name, 260);
        string file = length == 0 ? "?" : Path.GetFileName(new string(name, 0, (int)length));
        return $"{file}+0x{address - module:X}";
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct ExceptionRecord
    {
        public uint ExceptionCode;
        public uint ExceptionFlags;
        public ExceptionRecord* Inner;
        public nint ExceptionAddress;
        public uint NumberParameters;
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct ExceptionPointers
    {
        public ExceptionRecord* ExceptionRecord;
        public nint ContextRecord;
    }

    [StructLayout(LayoutKind.Sequential, Pack = 4)]
    private struct MinidumpExceptionInformation
    {
        public uint ThreadId;
        public ExceptionPointers* ExceptionPointers;
        public int ClientPointers;
    }

    [LibraryImport("kernel32.dll")]
    private static partial nint SetUnhandledExceptionFilter(delegate* unmanaged<ExceptionPointers*, int> filter);

    [LibraryImport("kernel32.dll")]
    private static partial uint GetCurrentThreadId();

    [LibraryImport("kernel32.dll", EntryPoint = "GetModuleHandleExW")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool GetModuleHandleExW(uint flags, nint address, out nint module);

    [LibraryImport("kernel32.dll", EntryPoint = "GetModuleFileNameW")]
    private static partial uint GetModuleFileNameW(nint module, char* name, uint size);

    [LibraryImport("dbghelp.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool MiniDumpWriteDump(nint process, uint processId, SafeFileHandle file, uint type,
        MinidumpExceptionInformation* exception, nint userStream, nint callback);
}
