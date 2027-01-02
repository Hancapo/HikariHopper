using HikariHopper.Games.Gta5.World;

namespace HikariHopper.Tests;

/// <summary>The files of a catalog are decoded on several threads and come in their order.</summary>
public class GtaWorldCatalogTests
{
    [Fact]
    public void Files_come_in_their_order_with_none_for_the_ones_that_fail()
    {
        int[] files = [.. Enumerable.Range(0, 3000)];
        (int, string?)[] read = [.. GtaWorldCatalog.Decoded(files, file =>
        {
            if (file % 100 == 0)
                throw new InvalidDataException();
            if (file % 7 == 0)
                Thread.Yield();
            return file.ToString();
        }, CancellationToken.None)];

        Assert.Equal(files.Select(file => (file, file % 100 == 0 ? null : file.ToString())), read);
        Assert.Empty(GtaWorldCatalog.Decoded(Array.Empty<int>(), file => "", CancellationToken.None));
    }

    [Fact]
    public void Stopping_early_or_failing_leaves_nothing_decoding()
    {
        int decoded = 0;
        string Read(int file)
        {
            Interlocked.Increment(ref decoded);
            return file == 50 ? throw new NullReferenceException() : "";
        }

        int[] files = [.. Enumerable.Range(0, 100_000)];
        Assert.Equal(10, GtaWorldCatalog.Decoded(files, Read, CancellationToken.None).Take(10).Count());
        int after = decoded;
        Assert.InRange(after, 10, 2000);
        Thread.Sleep(20);
        Assert.Equal(after, decoded);

        // What isn't a file that can't be read isn't swallowed.
        Assert.Throws<NullReferenceException>(() => GtaWorldCatalog.Decoded(files, Read, CancellationToken.None).Count());
        using var cancelled = new CancellationTokenSource();
        cancelled.Cancel();
        Assert.ThrowsAny<OperationCanceledException>(() => GtaWorldCatalog.Decoded(files, file => "", cancelled.Token).Count());
    }
}
