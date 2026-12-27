using System.Runtime.InteropServices;

namespace HikariHopper.Core;

/// <summary>
/// Waits of the UI thread's that handle no window messages meanwhile. .NET's own do, on a thread like it (STA): a message
/// that waits for something itself then takes the wake-up the first wait is owed, which in a native build is the same event
/// for every wait of a thread, and the first never ends, with what it waited for long done.
/// </summary>
internal static partial class QuietWait
{
    /// <summary>
    /// Until this is disposed, on the same thread, its waits handle no messages. Around what doesn't await, as it stands in
    /// for the thread's synchronization context. Nothing to do on a thread without messages to handle.
    /// </summary>
    public static Scope Here()
    {
        if (Thread.CurrentThread.GetApartmentState() != ApartmentState.STA || SynchronizationContext.Current is Context)
            return default;
        var scope = new Scope(SynchronizationContext.Current);
        SynchronizationContext.SetSynchronizationContext(new Context());
        return scope;
    }

    /// <summary>
    /// Runs <paramref name="body"/> for 0 up to <paramref name="count"/> across the cores and waits for them all, on the UI
    /// thread too; at once for a single one, with no other thread to wait for.
    /// </summary>
    public static void For(int count, Action<int> body)
    {
        if (count == 1)
        {
            body(0);
            return;
        }
        using Scope quiet = Here();
        Parallel.For(0, count, body);
    }

    internal readonly struct Scope : IDisposable
    {
        private readonly SynchronizationContext? before;
        private readonly bool set;

        internal Scope(SynchronizationContext? before) => (this.before, set) = (before, true);

        public void Dispose()
        {
            if (set)
                SynchronizationContext.SetSynchronizationContext(before);
        }
    }

    private sealed partial class Context : SynchronizationContext
    {
        public Context() => SetWaitNotificationRequired();

        public override SynchronizationContext CreateCopy() => new Context();

        public override int Wait(nint[] waitHandles, bool waitAll, int millisecondsTimeout) =>
            WaitForMultipleObjectsEx((uint)waitHandles.Length, waitHandles, waitAll ? 1 : 0, (uint)millisecondsTimeout, 0);

        [LibraryImport("kernel32.dll", SetLastError = true)]
        private static partial int WaitForMultipleObjectsEx(uint count, nint[] handles, int all, uint milliseconds, int alertable);
    }
}
