using System.Diagnostics;
using System.Runtime.InteropServices;

namespace HikariHopper.Infrastructure;

/// <summary>
/// How busy the app keeps the processor and the graphics card, as Task Manager counts them: the share of all the
/// processor's cores the process used, and the share of the time the card's 3D engine was busy with the process's work
/// (Windows' "GPU Engine" counters for its engines). Each <see cref="Sample"/> says what was used since the last one.
/// </summary>
internal sealed partial class ProcessUsage : IDisposable
{
    private const uint PdhMoreData = 0x800007D2, FormatDouble = 0x00000200, FormatNoCap100 = 0x00008000;
    // A PDH_FMT_COUNTERVALUE_ITEM_W: the instance's name, its status, and its value (a double, 8-aligned).
    private const int ItemBytes = 24, ItemStatus = 8, ItemValue = 16;

    private readonly Process process = Process.GetCurrentProcess();
    private readonly string instancePrefix;
    private nint query, gpuCounter;
    private TimeSpan lastProcessor;
    private long lastSample;
    private bool gpuPrimed;

    public ProcessUsage()
    {
        instancePrefix = $"pid_{Environment.ProcessId}_";
        // Every engine of every process, the 3D engines of this one picked out at each sample; none where the counters
        // aren't there (they need Windows 10's WDDM 2 drivers).
        if (PdhOpenQueryW(null, 0, out query) == 0 && PdhAddEnglishCounterW(query, @"\GPU Engine(*)\Utilization Percentage", 0, out gpuCounter) != 0)
        {
            PdhCloseQuery(query);
            query = 0;
        }
        lastProcessor = process.TotalProcessorTime;
        lastSample = Stopwatch.GetTimestamp();
        if (query != 0)
            PdhCollectQueryData(query);
    }

    /// <summary>
    /// The processor and graphics card usage since the last sample (or since it was made), each as a percentage; the
    /// card's is none until two samples are taken, or where the counters aren't there.
    /// </summary>
    public (double Cpu, double? Gpu) Sample()
    {
        process.Refresh();
        TimeSpan processor = process.TotalProcessorTime;
        long now = Stopwatch.GetTimestamp();
        double seconds = Stopwatch.GetElapsedTime(lastSample, now).TotalSeconds;
        double cpu = seconds <= 0 ? 0 : (processor - lastProcessor).TotalSeconds / seconds / Environment.ProcessorCount * 100;
        (lastProcessor, lastSample) = (processor, now);
        return (Math.Clamp(cpu, 0, 100), Gpu());
    }

    private double? Gpu()
    {
        if (query == 0 || PdhCollectQueryData(query) != 0)
            return null;
        // A rate needs two collections: the first, made with the query, only primes it.
        bool primed = gpuPrimed;
        gpuPrimed = true;
        uint bytes = 0;
        if (PdhGetFormattedCounterArrayW(gpuCounter, FormatDouble | FormatNoCap100, ref bytes, out _, 0) != PdhMoreData || bytes == 0)
            return primed ? 0 : null;
        nint buffer = Marshal.AllocHGlobal((int)bytes);
        try
        {
            if (PdhGetFormattedCounterArrayW(gpuCounter, FormatDouble | FormatNoCap100, ref bytes, out uint count, buffer) != 0)
                return null;
            double busy = 0;
            for (int i = 0; i < count; i++)
            {
                nint item = buffer + i * ItemBytes;
                if (Marshal.ReadInt32(item, ItemStatus) != 0)
                    continue;
                string? name = Marshal.PtrToStringUni(Marshal.ReadIntPtr(item));
                if (name is not null && Counts(name, instancePrefix))
                    busy += BitConverter.Int64BitsToDouble(Marshal.ReadInt64(item, ItemValue));
            }
            return primed ? Math.Clamp(busy, 0, 100) : null;
        }
        finally
        {
            Marshal.FreeHGlobal(buffer);
        }
    }

    /// <summary>Whether a GPU Engine instance (pid_123_luid_…_eng_0_engtype_3D) is one of the process's 3D engines.</summary>
    internal static bool Counts(string instance, string prefix) =>
        instance.StartsWith(prefix, StringComparison.Ordinal) && instance.EndsWith("_engtype_3D", StringComparison.Ordinal);

    public void Dispose()
    {
        if (query != 0)
            PdhCloseQuery(query);
        query = 0;
        process.Dispose();
    }

    [LibraryImport("pdh.dll", StringMarshalling = StringMarshalling.Utf16)]
    private static partial uint PdhOpenQueryW(string? dataSource, nint userData, out nint query);

    [LibraryImport("pdh.dll", StringMarshalling = StringMarshalling.Utf16)]
    private static partial uint PdhAddEnglishCounterW(nint query, string path, nint userData, out nint counter);

    [LibraryImport("pdh.dll")]
    private static partial uint PdhCollectQueryData(nint query);

    [LibraryImport("pdh.dll")]
    private static partial uint PdhGetFormattedCounterArrayW(nint counter, uint format, ref uint bufferBytes, out uint itemCount, nint items);

    [LibraryImport("pdh.dll")]
    private static partial uint PdhCloseQuery(nint query);
}
