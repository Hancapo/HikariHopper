using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Interactivity;
using Avalonia.Threading;
using HikariHopper.Core;
using HikariHopper.ViewModels;
using HikariHopper.Views;

namespace HikariHopper.Tests;

/// <summary>The explorer's long operations on the loading overlay: their progress, and what Cancel leaves.</summary>
[Collection(ExplorerCollection.Name)]
public sealed class ExplorerWorkTests : ExplorerTestBase
{
    // A game tab showing an empty game folder.
    private ExplorerViewModel OpenBareGame()
    {
        MakeGame();
        var bridge = new ExplorerViewModel();
        bridge.OpenGame(Work);
        File.Delete(Path.Combine(Work, "GTA5_Enhanced.exe"));
        bridge.Refresh();
        return bridge;
    }

    // Pumps the UI until the condition holds, or fails after a few seconds.
    private static void Until(Func<bool> condition, string what)
    {
        var clock = System.Diagnostics.Stopwatch.StartNew();
        while (!condition())
        {
            Assert.True(clock.Elapsed < TimeSpan.FromSeconds(10), $"Timed out waiting for {what}");
            Dispatcher.UIThread.RunJobs();
        }
    }

    // The overlay over a tab, in a window, shown as soon as an operation starts.
    private static (Window Window, ExplorerWorkView View) Cover(ExplorerViewModel bridge)
    {
        ExplorerWorkView.RevealDelay = TimeSpan.Zero;
        var view = new ExplorerWorkView { DataContext = bridge };
        var window = new Window { Width = 900, Height = 600, Content = view };
        window.Show();
        return (window, view);
    }

    [AvaloniaFact]
    public void AnImportIntoAFolderShowsItsFilesAndCancelUndoesIt()
    {
        ExplorerViewModel bridge = OpenBareGame();
        string[] drops = [.. new[] { "alpha.txt", "beta.txt", "gamma.txt" }.Select(name => Write(Path.Combine(Work, "..", "drops", name), name))];
        using var gate = new SemaphoreSlim(0);
        bridge.WorkStarting = _ => Assert.True(gate.Wait(TimeSpan.FromSeconds(10)));
        (Window window, ExplorerWorkView view) = Cover(bridge);
        try
        {
            Assert.True(bridge.ImportDroppedFiles(drops));
            Until(() => bridge.Work?.Detail == "alpha.txt  ·  1 of 3 files", "the first file");
            Assert.True(view.IsVisible);
            Assert.Equal("IMPORTING", view.Overlay.Title);
            Assert.Equal("alpha.txt  ·  1 of 3 files", view.Overlay.Detail);
            // The bar counts the bytes of all three.
            Assert.Equal("0 / 0 KB", view.Overlay.ProgressText);
            gate.Release();
            Until(() => bridge.Work?.Detail == "beta.txt  ·  2 of 3 files", "the second file");
            Assert.Equal("beta.txt  ·  2 of 3 files", view.Overlay.Detail);

            // Cancelled, the files it copied are taken back out.
            view.Overlay.CancelButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            gate.Release(5);
            Settle(bridge);
            Assert.Null(bridge.Work);
            Assert.False(view.IsVisible);
            Assert.False(bridge.EntryOperationBusy);
            Assert.All(new[] { "alpha.txt", "beta.txt", "gamma.txt" }, name => Assert.False(File.Exists(Path.Combine(Work, name))));
            Assert.Equal("Cancelled importing 3 files: nothing was changed", bridge.Status);
        }
        finally
        {
            window.Close();
            ExplorerWorkView.RevealDelay = TimeSpan.FromMilliseconds(400);
        }
    }

    [AvaloniaFact]
    public void ACancelDuringTheLastFileOfAnImportStillUndoesIt()
    {
        ExplorerViewModel bridge = OpenBareGame();
        string[] drops = [.. new[] { "alpha.txt", "beta.txt" }.Select(name => Write(Path.Combine(Work, "..", "drops", name), name))];
        using var gate = new SemaphoreSlim(0);
        bridge.WorkStarting = _ => Assert.True(gate.Wait(TimeSpan.FromSeconds(10)));
        Assert.True(bridge.ImportDroppedFiles(drops));
        gate.Release();
        Until(() => bridge.Work?.Detail == "beta.txt  ·  2 of 2 files", "the last file");
        // Cancelled while the last file is in hand: it is copied, then everything is taken back out.
        Assert.True(bridge.CancelWork());
        gate.Release(5);
        Settle(bridge);
        Assert.All(new[] { "alpha.txt", "beta.txt" }, name => Assert.False(File.Exists(Path.Combine(Work, name))));
        Assert.Equal("Cancelled importing 2 files: nothing was changed", bridge.Status);
    }

    [AvaloniaFact]
    public void ACancelledImportThatReplacesFilesPutsTheOldOnesBack()
    {
        ExplorerViewModel bridge = OpenBareGame();
        Write(Path.Combine(Work, "alpha.txt"), "old alpha");
        Write(Path.Combine(Work, "beta.txt"), "old beta");
        bridge.Refresh();
        string[] drops = [.. new[] { "alpha.txt", "beta.txt", "gamma.txt" }.Select(name => Write(Path.Combine(Work, "..", "drops", name), "new " + name))];
        using var gate = new SemaphoreSlim(0);
        bridge.WorkStarting = _ => Assert.True(gate.Wait(TimeSpan.FromSeconds(10)));
        Assert.True(bridge.ImportDroppedFiles(drops, ImportConflict.Replace));
        gate.Release();
        Until(() => bridge.Work?.Detail.EndsWith("2 of 3 files", StringComparison.Ordinal) == true, "the second file");
        // Cancelled once alpha.txt and beta.txt are replaced: both are as they were, and nothing else is left.
        Assert.True(bridge.CancelWork());
        gate.Release(5);
        Settle(bridge);
        Assert.Equal("old alpha", File.ReadAllText(Path.Combine(Work, "alpha.txt")));
        Assert.Equal("old beta", File.ReadAllText(Path.Combine(Work, "beta.txt")));
        Assert.False(File.Exists(Path.Combine(Work, "gamma.txt")));
        Assert.Empty(Directory.GetFiles(Work, "*.hikari-*"));
        Assert.Equal("Cancelled importing 3 files: nothing was changed", bridge.Status);

        // Not cancelled, the new ones stay and the old ones' backups go.
        bridge.WorkStarting = null;
        Assert.True(bridge.ImportDroppedFiles(drops, ImportConflict.Replace));
        Settle(bridge);
        Assert.Equal("new alpha.txt", File.ReadAllText(Path.Combine(Work, "alpha.txt")));
        Assert.Equal("new gamma.txt", File.ReadAllText(Path.Combine(Work, "gamma.txt")));
        Assert.Empty(Directory.GetFiles(Work, "*.hikari-*"));
    }

    [AvaloniaFact]
    public void ACancelledMoveToTheRecycleBinCountsOnlyWhatItMoved()
    {
        ExplorerViewModel bridge = OpenBareGame();
        string[] files = [.. new[] { "alpha.txt", "beta.txt", "gamma.txt" }.Select(name => Write(Path.Combine(Work, "junk", name), name))];
        bridge.Refresh();
        bridge.Navigate("junk");
        bridge.SelectAllEntries();
        // The first is gone before its turn, so it is passed by.
        File.Delete(files[0]);
        int started = 0;
        using var gate = new SemaphoreSlim(0);
        bridge.WorkStarting = _ =>
        {
            Interlocked.Increment(ref started);
            Assert.True(gate.Wait(TimeSpan.FromSeconds(10)));
        };
        Assert.True(bridge.DeleteSelectedFiles());
        gate.Release();
        Until(() => Volatile.Read(ref started) == 2, "the second item");
        Assert.True(bridge.CancelWork());
        gate.Release(5);
        Settle(bridge);
        Assert.False(File.Exists(files[1]));
        Assert.True(File.Exists(files[2]));
        Assert.Equal("Cancelled moving 3 items to the Recycle Bin: 1 of 3 items were moved to the Recycle Bin", bridge.Status);
    }

    [AvaloniaFact]
    public async Task AnExtractShowsItsFilesAndCancelKeepsWhatItWrote()
    {
        MakeGame();
        string archive = SaveArchive(Path.Combine(Work, "mods.rpf"), ("one.txt", "1"), ("two.txt", "2"), ("three.txt", "3"));
        var bridge = new ExplorerViewModel();
        bridge.OpenArchive(archive);
        bridge.SelectAllEntries();
        string output = Path.GetFullPath(Path.Combine(Work, "..", "out-cancel"));
        Dialogs.Folders.Enqueue(output);
        using var gate = new SemaphoreSlim(0);
        bridge.WorkStarting = _ => Assert.True(gate.Wait(TimeSpan.FromSeconds(10)));

        Assert.True(await bridge.ExtractSelection());
        Until(() => bridge.Work?.Detail.EndsWith("1 of 3 files", StringComparison.Ordinal) == true, "the first file");
        Assert.Equal("EXTRACTING", bridge.Work!.Title);
        Assert.True(bridge.Work.Cancellable);
        gate.Release();
        Until(() => bridge.Work?.Detail.EndsWith("2 of 3 files", StringComparison.Ordinal) == true, "the second file");
        Assert.True(bridge.CancelWork());
        Assert.False(bridge.CancelWork());
        gate.Release(5);
        Settle(bridge);
        // The file in hand is stopped and taken away, not left cut short; the first stays, the third is never started.
        Assert.Single(Directory.GetFiles(output));
        Assert.Equal("Cancelled extracting 3 items: 1 of 3 files were written", bridge.Status);
        Assert.Null(bridge.Work);
    }

    [AvaloniaFact]
    public void ARewriteOfAnRpfShowsItsShareAndCancelLeavesTheArchiveAsItWas()
    {
        MakeGame();
        string archive = SaveArchive(Path.Combine(Work, "outer.rpf"), ("mods/keep.txt", "keep"));
        byte[] before = File.ReadAllBytes(archive);
        var bridge = new ExplorerViewModel();
        bridge.OpenArchive(archive);
        bridge.Navigate("mods");
        using var gate = new SemaphoreSlim(0);
        bridge.WorkStarting = _ => Assert.True(gate.Wait(TimeSpan.FromSeconds(10)));

        Assert.True(bridge.CreateFolder("stream"));
        Until(() => bridge.Work?.BytesTotal > 0, "the rewrite");
        Assert.Equal("CREATING", bridge.Work!.Title);
        Assert.Equal("outer.rpf", bridge.Work.Current);
        Assert.StartsWith("0 / ", bridge.Work.Count);
        Assert.True(bridge.CancelWork());
        gate.Release(5);
        Settle(bridge);
        Assert.Equal(before, File.ReadAllBytes(archive));
        Assert.Empty(Directory.GetFiles(Work, "*.tmp", SearchOption.AllDirectories));
        Assert.Equal("Cancelled creating stream: nothing was changed", bridge.Status);
        Assert.Equal(["keep.txt"], ListedNames(bridge));
    }

    [AvaloniaFact]
    public void A_tracked_write_reports_its_share_and_stops_when_asked()
    {
        using var cancel = new CancellationTokenSource();
        var steps = new List<OperationStep>();
        var progress = new OperationProgress(cancel.Token, steps.Add);
        using var sink = new MemoryStream();
        Stream tracked = progress.Track(sink, 100, "outer.rpf");
        tracked.Write(new byte[40]);
        Assert.Equal(new OperationStep(0, 0, "outer.rpf", 0, 100), steps[0]);
        Assert.Equal(40, steps[^1].Bytes);
        // Never all of it while the write goes on: the result may come out larger than expected.
        tracked.Write(new byte[200]);
        Assert.Equal((99, 100), (steps[^1].Bytes, steps[^1].BytesTotal));
        cancel.Cancel();
        Assert.Throws<OperationCanceledException>(() => tracked.Write(new byte[1]));
        Assert.Equal(240, sink.Length);
        // Anywhere else, the work reports nowhere and never stops.
        Assert.Same(sink, OperationProgress.None.Track(sink, 100, "x"));
        OperationProgress.None.Check();
    }

    [AvaloniaFact]
    public void A_status_text_gives_the_overlay_its_title_and_detail()
    {
        Assert.Equal(("IMPORTING", "3 files"), ExplorerViewModel.WorkLabel("Importing 3 files…"));
        Assert.Equal(("MOVING", "2 items to the Recycle Bin"), ExplorerViewModel.WorkLabel("Moving 2 items to the Recycle Bin…"));
        Assert.Equal(("EXTRACTING", "mods.rpf"), ExplorerViewModel.WorkLabel("Extracting mods.rpf…"));
        Assert.Equal(new WorkProgress("X", 2, 3, "", true).Count, "3/3");
        Assert.Null(new WorkProgress("X", 0, 0, "", false).Count);
    }

    [AvaloniaFact]
    public void Bytes_counted_show_how_much_of_it_is_copied_which_file_and_about_how_long_is_left()
    {
        // The bar by the bytes, in the total's unit; under the title the file in hand, which of how many, and the time.
        var work = new WorkProgress("PASTING", 1, 5, "big.bin", true, Bytes: 1_331_439_861, BytesTotal: 2L << 30, Left: TimeSpan.FromSeconds(8.2));
        Assert.Equal(.62, work.Fraction!.Value, 2);
        Assert.Equal("1.24 / 2.00 GB", work.Count);
        Assert.Equal("big.bin  ·  2 of 5 files  ·  about 9 s left", work.Detail);
        // One file, no time yet: the file alone.
        Assert.Equal("big.bin", (work with { Done = 0, Total = 1, Left = null }).Detail);
        Assert.Equal("412 / 820 MB", WorkProgress.Sizes(412L << 20, 820L << 20));
        Assert.Equal("2.5 / 40.0 MB", WorkProgress.Sizes(5L << 19, 40L << 20));
        Assert.Equal("96 / 300 KB", WorkProgress.Sizes(96 << 10, 300 << 10));
        Assert.Equal(("4 min", "1 h 20 min"), (WorkProgress.Words(TimeSpan.FromSeconds(200)), WorkProgress.Words(TimeSpan.FromMinutes(80))));
        // Files without bytes count as before.
        Assert.Equal(("big.bin", "2/5"), (new WorkProgress("X", 1, 5, "big.bin", true).Detail, new WorkProgress("X", 1, 5, "big.bin", true).Count));
    }

    [AvaloniaFact]
    public void A_copy_counts_its_bytes_and_stops_within_a_file_when_asked()
    {
        using var cancel = new CancellationTokenSource();
        var steps = new List<OperationStep>();
        var progress = new OperationProgress(cancel.Token, step =>
        {
            steps.Add(step);
            // Asked to stop once the first megabyte is in.
            if (step.Bytes > 0)
                cancel.Cancel();
        });
        progress.Expect(1);
        progress.ExpectBytes(3 << 20);
        progress.Item("big.bin");
        using var output = new MemoryStream();
        Assert.Throws<OperationCanceledException>(() => progress.Copy(new MemoryStream(new byte[3 << 20]), output));
        Assert.Equal(1 << 20, output.Length);
        Assert.Equal(new OperationStep(0, 1, "big.bin", 1 << 20, 3 << 20), steps[^1]);
    }

    [AvaloniaFact]
    public void A_paste_stopped_within_its_large_file_leaves_nothing_of_it()
    {
        ExplorerViewModel bridge = OpenBareGame();
        string big = Path.Combine(Work, "..", "drops", "big.bin");
        Directory.CreateDirectory(Path.GetDirectoryName(big)!);
        File.WriteAllBytes(big, new byte[8 << 20]);
        using var cancel = new CancellationTokenSource();
        var progress = new OperationProgress(cancel.Token, step =>
        {
            if (step.Bytes > 0)
                cancel.Cancel();
        });
        using (progress.Use())
            Assert.Throws<OperationCanceledException>(() => EntryOperations.ImportAt(bridge.Provider.CreationTarget(), [big], freeNames: true));
        Assert.False(File.Exists(Path.Combine(Work, "big.bin")));
    }

    [AvaloniaFact]
    public void A_file_larger_than_a_read_allows_is_copied_out_of_an_rpf_whole()
    {
        // Over the 256 MB a whole read allows: it was refused ("RPF decoded binary exceeds the allocation limit").
        ExplorerViewModel bridge = OpenBareGame();
        string big = Path.Combine(Work, "..", "drops", "big.bin");
        Directory.CreateDirectory(Path.GetDirectoryName(big)!);
        var block = new byte[1 << 20];
        new Random(7).NextBytes(block);
        using (FileStream output = File.Create(big))
            for (int megabyte = 0; megabyte < 260; megabyte++)
                output.Write(block);
        Assert.True(bridge.CreateEmptyRpf("pack.rpf"));
        Settle(bridge);
        bridge.ActivateEntry(RowFor(bridge, "pack.rpf"));
        Settle(bridge);
        Assert.True(bridge.ImportDroppedFiles([big]));
        Settle(bridge);
        bridge.SelectEntry(RowFor(bridge, "big.bin"));
        Assert.True(bridge.CopySelection().Result);
        Settle(bridge);
        Assert.Equal("Copied big.bin", bridge.Status);
        string copied = Assert.Single(Clipboard.Files);
        using (FileStream original = File.OpenRead(big), copy = File.OpenRead(copied))
            Assert.Equal(System.Security.Cryptography.SHA256.HashData(original), System.Security.Cryptography.SHA256.HashData(copy));
    }
}
