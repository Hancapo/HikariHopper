using HikariHopper.Core;

namespace HikariHopper.Tests;

public sealed class RecentReadsTests
{
    [Fact]
    public async Task What_several_threads_ask_for_at_once_is_read_once()
    {
        var reads = new RecentReads<string, object>(100, StringComparer.OrdinalIgnoreCase);
        int count = 0;
        using var together = new Barrier(4);
        object[] found = await Task.WhenAll(Enumerable.Range(0, 4).Select(n => Task.Factory.StartNew(() =>
        {
            together.SignalAndWait();
            return reads.Get(n % 2 == 0 ? "atlas" : "ATLAS", () =>
            {
                Interlocked.Increment(ref count);
                Thread.Sleep(20);
                return (new object(), 10);
            });
        }, TaskCreationOptions.LongRunning)));
        Assert.Equal(1, count);
        Assert.Single(found.Distinct());
    }

    [Fact]
    public void The_least_recently_used_goes_first_once_what_is_kept_is_over_the_budget()
    {
        var reads = new RecentReads<string, string>(25);
        var read = new List<string>();
        string Get(string key, long bytes = 10) => reads.Get(key, () =>
        {
            read.Add(key);
            return (key, bytes);
        });
        Get("a");
        Get("b");
        Get("a");
        Get("c"); // Over: b, not used since, goes.
        Get("a");
        Get("c");
        Assert.Equal(["a", "b", "c"], read);
        Get("b");
        Assert.Equal(["a", "b", "c", "b"], read);
        // One larger than the budget is still kept, alone, until the next.
        Get("huge", 1000);
        Get("huge", 1000);
        Assert.Equal(["a", "b", "c", "b", "huge"], read);
        Get("a");
        Assert.Equal("a", read[^1]);
    }

    [Fact]
    public void A_read_that_fails_is_tried_again()
    {
        var reads = new RecentReads<int, string>(100);
        Assert.Throws<IOException>(() => reads.Get(1, () => throw new IOException("busy")));
        Assert.Equal("read", reads.Get(1, () => ("read", 4)));
    }
}
