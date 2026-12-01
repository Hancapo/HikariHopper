namespace HikariHopper.Core;

/// <summary>
/// How far the operation running on this thread has got, and whether it has been asked to stop. The explorer's
/// operation queue gives each operation one (<see cref="Use"/>); the file loops in <see cref="EntryOperations"/>,
/// <see cref="RpfProvider"/> and <see cref="ArchiveWriter"/> report through <see cref="Current"/> without being told,
/// and code run anywhere else reports to <see cref="None"/>, which does nothing and never stops.
/// </summary>
public sealed class OperationProgress
{
    [ThreadStatic]
    private static OperationProgress? current;

    private readonly CancellationToken token;
    private readonly Action<OperationStep>? report;
    private readonly Action<string>? starting;
    private long extraBytes;
    // The bytes it copies (Copy), of those it expects (ExpectBytes); and the item they are counted under.
    private long bytesDone, bytesTotal;
    private int itemIndex;
    private string itemName = "";

    /// <param name="starting">Told as each item starts, and as a tracked write starts; tests hold it there to see an
    /// operation part way.</param>
    public OperationProgress(CancellationToken token, Action<OperationStep>? report, Action<string>? starting = null)
    {
        this.token = token;
        this.report = report;
        this.starting = starting;
    }

    /// <summary>What reports nowhere and never stops.</summary>
    public static OperationProgress None { get; } = new(CancellationToken.None, null);

    /// <summary>The operation running on this thread, or <see cref="None"/>.</summary>
    public static OperationProgress Current => current ?? None;

    /// <summary>How many items it has counted, of how many it expects; nothing counted yet when zero.</summary>
    public int Done { get; private set; }

    public int Total { get; private set; }

    /// <summary>How many items came out as meant, for an operation that may pass some by (a file already gone, one the
    /// Recycle Bin refused): counted by <see cref="Succeed"/>.</summary>
    public int Succeeded { get; private set; }

    /// <summary>Makes this the operation of the calling thread until disposed.</summary>
    public IDisposable Use()
    {
        OperationProgress? previous = current;
        current = this;
        return new Restore(() => current = previous);
    }

    /// <summary>Stops here, with <see cref="OperationCanceledException"/>, once it has been asked to.</summary>
    public void Check() => token.ThrowIfCancellationRequested();

    /// <summary>
    /// Adds <paramref name="items"/> to how many it will count. An operation that works through several groups (a
    /// search's results in several archives) expects each in turn, and counts them all together.
    /// </summary>
    public void Expect(int items) => Total += Math.Max(0, items);

    /// <summary>Counts the item in hand as having come out as meant.</summary>
    public void Succeed() => Succeeded++;

    /// <summary>
    /// Starts on the next item, named <paramref name="name"/>: stops first if asked to, then reports it. Every report
    /// goes out; whoever shows them keeps up with the latest.
    /// </summary>
    public void Item(string name)
    {
        Check();
        (itemIndex, itemName) = (Done, name);
        Report(new OperationStep(itemIndex, Total, itemName, bytesDone, bytesTotal));
        starting?.Invoke(name);
        if (Total > 0)
            Done = Math.Min(Done + 1, Total);
    }

    /// <summary>
    /// Adds <paramref name="bytes"/> to how many it will copy with <see cref="Copy"/>, so its reports say how much of
    /// all of it is done: a large file's copy moves along as it goes, not only once it ends.
    /// </summary>
    public void ExpectBytes(long bytes) => bytesTotal += Math.Max(0, bytes);

    /// <summary>
    /// Copies <paramref name="input"/> to <paramref name="output"/> a megabyte at a time, reporting each one toward
    /// <see cref="ExpectBytes"/> under the item in hand, and stopping between them once asked to.
    /// </summary>
    public void Copy(Stream input, Stream output)
    {
        // A chunk at a time whatever the input: a MemoryStream's own CopyTo writes all of itself at once.
        Stream counted = Counting(output);
        byte[] buffer = System.Buffers.ArrayPool<byte>.Shared.Rent(CopyChunk);
        try
        {
            int read;
            while ((read = input.Read(buffer, 0, CopyChunk)) > 0)
                counted.Write(buffer, 0, read);
        }
        finally
        {
            System.Buffers.ArrayPool<byte>.Shared.Return(buffer);
        }
    }

    /// <summary>
    /// <paramref name="output"/>, counting what is written to it as <see cref="Copy"/> does: for a copy something else
    /// makes, into it.
    /// </summary>
    public Stream Counting(Stream output) => ReferenceEquals(this, None) ? output : new CountingStream(output, this);

    private const int CopyChunk = 1024 * 1024;

    private void Copied(int bytes)
    {
        bytesDone += bytes;
        Report(new OperationStep(itemIndex, Total, itemName, bytesDone, bytesTotal));
    }

    /// <summary>Bytes an archive's rewrite will write besides the archive's own: what an import adds to it.</summary>
    public void ExpectExtraBytes(long bytes) => extraBytes += Math.Max(0, bytes);

    /// <summary>
    /// <paramref name="output"/>, reporting what has been written to it of <paramref name="expected"/> bytes (and any
    /// <see cref="ExpectExtraBytes"/>), and stopping a write once asked to. What it reports stops short of all of it, as
    /// the result may come out a little larger than expected.
    /// </summary>
    public Stream Track(Stream output, long expected, string name) =>
        ReferenceEquals(this, None) ? output : new TrackedStream(output, this, Math.Max(1, expected + extraBytes), name);

    private void Report(OperationStep step) => report?.Invoke(step);

    private sealed class Restore(Action restore) : IDisposable
    {
        public void Dispose() => restore();
    }

    // Writes through to the file, stopping before a write once asked to and counting each one.
    private sealed class CountingStream(Stream inner, OperationProgress progress) : Stream
    {
        public override bool CanRead => false;
        public override bool CanSeek => false;
        public override bool CanWrite => true;
        public override long Length => inner.Length;

        public override long Position
        {
            get => inner.Position;
            set => throw new NotSupportedException();
        }

        public override void Write(byte[] buffer, int offset, int count) => Write(buffer.AsSpan(offset, count));

        public override void Write(ReadOnlySpan<byte> buffer)
        {
            progress.Check();
            inner.Write(buffer);
            progress.Copied(buffer.Length);
        }

        public override void Flush() => inner.Flush();
        public override int Read(byte[] buffer, int offset, int count) => throw new NotSupportedException();
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();
    }

    private sealed class TrackedStream(Stream inner, OperationProgress progress, long expected, string name) : Stream
    {
        private long written;
        private bool begun;

        public override bool CanRead => inner.CanRead;
        public override bool CanSeek => inner.CanSeek;
        public override bool CanWrite => true;
        public override long Length => inner.Length;

        public override long Position
        {
            get => inner.Position;
            set => inner.Position = value;
        }

        public override void Write(byte[] buffer, int offset, int count) => Write(buffer.AsSpan(offset, count));

        public override void Write(ReadOnlySpan<byte> buffer)
        {
            if (!begun)
            {
                begun = true;
                progress.Report(new OperationStep(0, 0, name, 0, expected));
                progress.starting?.Invoke(name);
            }
            progress.Check();
            inner.Write(buffer);
            written += buffer.Length;
            // Held under all of what's expected until the write is done.
            progress.Report(new OperationStep(0, 0, name, Math.Min(written, expected * 99 / 100), expected));
        }

        public override void Flush() => inner.Flush();
        public override int Read(byte[] buffer, int offset, int count) => inner.Read(buffer, offset, count);
        public override int Read(Span<byte> buffer) => inner.Read(buffer);
        public override long Seek(long offset, SeekOrigin origin) => inner.Seek(offset, origin);
        public override void SetLength(long value) => inner.SetLength(value);

        protected override void Dispose(bool disposing)
        {
            // The caller owns the file it wraps.
            base.Dispose(disposing);
        }
    }
}

/// <summary>
/// One report of an operation's progress: on item <paramref name="Done"/> of <paramref name="Total"/> (none counted when
/// zero), <paramref name="Current"/>; and <paramref name="Bytes"/> of the <paramref name="BytesTotal"/> it expects to copy
/// or write (none when zero).
/// </summary>
public readonly record struct OperationStep(int Done, int Total, string Current, long Bytes = 0, long BytesTotal = 0);
