using Avalonia.Threading;
using FiveFury.Rpf;
using HikariHopper.Core;
using HikariHopper.Core.Search;
using HikariHopper.ViewModels;

namespace HikariHopper.Tests;

/// <summary>Searching the whole game from a tab: results in the list, and the explorer's commands on them.</summary>
[Collection(ExplorerCollection.Name)]
public sealed class SearchModeTests : ExplorerTestBase
{
    public SearchModeTests() => ExplorerViewModel.SearchDelay = 0;

    private static IEnumerable<string> Names(ExplorerViewModel bridge) => bridge.EntriesModel.Select(item => item.Path);

    private static int Row(ExplorerViewModel bridge, string path) =>
        Enumerable.Range(0, bridge.EntriesModel.Count).Single(row => bridge.EntriesModel[row].Path == path);

    private string inner = "";
    private string update = "";

    private ExplorerViewModel Game()
    {
        MakeGame();
        Write(Path.Combine(Work, "mods", "readme.txt"), "loose readme");
        RpfArchive street = Archive("v_street.rpf", ("prop_bench_01a.ydr", "b"), ("prop_bin_01a.ydr", "b"), ("notes/readme.txt", "nested readme"));
        inner = SaveArchive(Path.Combine(Work, "x64i.rpf"), ("levels/gta5/props/v_street.rpf", street), ("levels/gta5/readme.txt", "archived readme"));
        update = SaveArchive(Path.Combine(Work, "update", "update.rpf"), ("common/data/carcols.ymt", "c"));
        var bridge = new ExplorerViewModel();
        bridge.OpenGame(Work);
        Settle(bridge);
        return bridge;
    }

    [AvaloniaFact]
    public async Task Compressed_files_keep_their_displayed_size_and_viewer_size_across_search_scopes()
    {
        var archive = new RpfArchive("sizes.rpf");
        archive.AddBinary("small.txt", new byte[16384], RpfBinaryCompression.Deflate);
        archive.AddBinary("large.txt", new byte[16384]);
        string path = Path.Combine(Work, "sizes.rpf");
        archive.Save(path);
        var bridge = new ExplorerViewModel();
        bridge.OpenArchive(path);
        bridge.BeginSearch(SearchScope.Folder);
        bridge.ApplySearchFilters(new SearchFilters([".txt"], maximum: new SearchSize(1, SearchSizeUnit.KB)));
        var row = Assert.Single(bridge.EntriesModel);
        Assert.Equal("small.txt", row.Name);
        bridge.ToggleSearchSubfolders();
        await Searched(bridge);
        var result = Assert.Single(bridge.EntriesModel);
        Assert.Equal(row.Name, result.Name);
        Assert.Equal(row.SizeText, result.SizeText);
        Assert.Equal(16384, result.Size);
    }

    [AvaloniaTheory]
    [InlineData(false)]
    [InlineData(true)]
    public void ATabClosedWhileItSearchesIsLetGoOf(bool last)
    {
        Game();
        var tabs = new ExplorerTabsViewModel();
        WeakReference closed = SearchAndClose(tabs, last);
        for (int i = 0; i < 20 && closed.IsAlive; i++)
        {
            TestWait.Pump(20);
            GC.Collect();
            GC.WaitForPendingFinalizers();
        }
        // The last tab stays, with nothing open and no search.
        Assert.Equal(last, closed.IsAlive);
        Assert.False(tabs.ActiveBridge.IsSearching);
    }

    // Apart, and without an await, so nothing here holds the tab.
    [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
    private WeakReference SearchAndClose(ExplorerTabsViewModel tabs, bool last)
    {
        if (!last)
            tabs.NewTab();
        ExplorerViewModel tab = tabs.ActiveBridge;
        tab.OpenGame(Work);
        Settle(tabs);
        // Its world too, which the game's tabs share.
        tab.ShowWorld();
        tab.ShowFiles();
        tab.BeginSearch();
        tab.SetSearchText("prop_");
        TestWait.Until(() => tab.SearchHitCount == 2, "the results");
        tabs.CloseTab(last ? 0 : 1);
        return new WeakReference(tab);
    }

    [AvaloniaFact]
    public async Task TheSameResultsShowTheSizesTheyHaveNow()
    {
        ExplorerViewModel bridge = Game();
        bridge.BeginSearch();
        bridge.SetSearchText("readme");
        await Searched(bridge);
        int row = Row(bridge, "mods/readme.txt");
        Assert.Equal("loose readme".Length, bridge.EntriesModel[row].Size);
        Write(Path.Combine(Work, "mods", "readme.txt"), "a loose readme that says more");

        bridge.Refresh();
        await Searched(bridge);

        Assert.Equal("a loose readme that says more".Length, bridge.EntriesModel[Row(bridge, "mods/readme.txt")].Size);
    }

    [AvaloniaFact]
    public async Task FileFiltersWorkWithoutANameFollowTheScopeAndEndWithTheSearch()
    {
        ExplorerViewModel bridge = Game();
        bridge.BeginSearch(SearchScope.Folder);
        bridge.ApplySearchFilters(new SearchFilters([".rpf", ".ydr"]));
        Assert.True(bridge.HasSearchQuery);
        Assert.Equal(["x64i.rpf"], bridge.EntriesModel.Select(item => item.Name));
        bridge.ToggleSearchSubfolders();
        await Searched(bridge);
        Assert.Equal(5, bridge.SearchHitCount);
        bridge.BeginSearch();
        bridge.SetSearchText("prop_");
        await Searched(bridge);
        Assert.Equal(2, bridge.SearchHitCount);
        bridge.ToggleSearchRegex();
        bridge.SetSearchText("(");
        await Searched(bridge);
        Assert.Empty(bridge.EntriesModel);
        bridge.EndSearch();
        Assert.False(bridge.Filters.Active);
    }

    [AvaloniaFact]
    public async Task TheWholeGameIsSearchedAndTheTabCountsTheFiles()
    {
        ExplorerViewModel bridge = Game();
        bridge.BeginSearch();
        bridge.SetSearchText("*.ydr");
        await Searched(bridge);
        Assert.True(bridge.IsSearching);
        Assert.True(bridge.SearchWildcards);
        Assert.Equal(["x64i.rpf/levels/gta5/props/v_street.rpf/prop_bench_01a.ydr", "x64i.rpf/levels/gta5/props/v_street.rpf/prop_bin_01a.ydr"],
            Names(bridge));
        Assert.Equal("2 files", bridge.TabTitle);

        bridge.SetSearchText("readme");
        await Searched(bridge);
        Assert.Equal(3, bridge.SearchHitCount);
        Assert.Equal("3 files", bridge.TabTitle);

        bridge.ToggleSearchRegex();
        bridge.SetSearchText("readme(");
        await Searched(bridge);
        Assert.StartsWith("Missing ) to close a group", bridge.SearchError);
        Assert.Equal("No files", bridge.TabTitle);
        Assert.Empty(bridge.EntriesModel);
    }

    [AvaloniaFact]
    public async Task ResultsAreDraggedOutStagedInOneFolderAndWrittenAsTheyreDropped()
    {
        ExplorerViewModel bridge = Game();
        bridge.BeginSearch();
        bridge.SetSearchText("readme");
        await Searched(bridge);
        Assert.True(bridge.SearchShowsLocation);
        bridge.SelectAllEntries();
        // Three of one name from three places: one folder for the shell's drag, the later ones numbered.
        IReadOnlyList<string> paths = bridge.StartEntryDrag(0);
        Assert.Equal(3, paths.Count);
        Assert.Single(paths.Select(Path.GetDirectoryName).Distinct());
        Assert.Equal(["readme.txt", "readme (2).txt", "readme (3).txt"], paths.Select(Path.GetFileName));
        Assert.All(paths, path => Assert.Equal(0, new FileInfo(path).Length));
        Assert.True(bridge.EntryDragPending);
        Assert.Equal("Dragging 3 items as copies", bridge.Status);

        Task<bool> dropped = bridge.FinishEntryDrag();
        Settle(bridge);
        Assert.True(dropped.Result);
        Assert.False(bridge.EntryDragPending);
        Assert.Equal("Dropped 3 items", bridge.Status);
        // Each result in the place staged for it, out of its archive or copied from the game folder, which keeps its own.
        var contents = new Dictionary<string, string>
        {
            ["mods/readme.txt"] = "loose readme",
            ["x64i.rpf/levels/gta5/readme.txt"] = "archived readme",
            ["x64i.rpf/levels/gta5/props/v_street.rpf/notes/readme.txt"] = "nested readme",
        };
        string[] results = [.. Names(bridge)];
        for (int i = 0; i < results.Length; i++)
            Assert.Equal(contents[results[i]], File.ReadAllText(paths[i]));
        Assert.Equal("loose readme", File.ReadAllText(Path.Combine(Work, "mods", "readme.txt")));
        // Written once.
        Assert.True(bridge.FinishEntryDrag().Result);
    }

    [AvaloniaFact]
    public async Task ACancelledExtractOfResultsCountsEveryPlaceTheyCameFrom()
    {
        ExplorerViewModel bridge = Game();
        bridge.BeginSearch();
        bridge.SetSearchText("readme");
        await Searched(bridge);
        Assert.Equal(3, bridge.SearchHitCount);
        bridge.SelectAllEntries();
        string output = Path.GetFullPath(Path.Combine(Work, "..", "out-results"));
        Dialogs.Folders.Enqueue(output);
        int started = 0;
        using var gate = new SemaphoreSlim(0);
        bridge.WorkStarting = _ =>
        {
            Interlocked.Increment(ref started);
            Assert.True(gate.Wait(TimeSpan.FromSeconds(10)));
        };
        // The loose readme and the archived ones are read one place after another, counted all together.
        Assert.True(await bridge.ExtractSelection());
        gate.Release();
        var clock = System.Diagnostics.Stopwatch.StartNew();
        while (Volatile.Read(ref started) < 2)
        {
            Assert.True(clock.Elapsed < TimeSpan.FromSeconds(10), "Timed out waiting for the second file");
            Dispatcher.UIThread.RunJobs();
        }
        Assert.True(bridge.CancelWork());
        gate.Release(5);
        Settle(bridge);
        // The second, stopped as it started, is taken away: only the first is written.
        Assert.Single(Directory.GetFiles(output, "*", SearchOption.AllDirectories));
        Assert.Equal("Cancelled extracting 3 items: 1 of 3 files were written", bridge.Status);
    }

    [AvaloniaFact]
    public async Task ShowInExplorerGoesToALooseResultItselfAndNowhereForOneInAnRpf()
    {
        ExplorerViewModel bridge = Game();
        var revealed = new List<(string Path, bool Select)>();
        Action<string, bool> reveal = ExplorerViewModel.RevealInExplorer;
        ExplorerViewModel.RevealInExplorer = (path, select) => revealed.Add((path, select));
        try
        {
            bridge.BeginSearch();
            bridge.SetSearchText("readme");
            await Searched(bridge);
            // One in a nested RPF: nowhere, as Explorer can't show it. One loose: the file itself.
            bridge.SelectEntry(Row(bridge, "x64i.rpf/levels/gta5/props/v_street.rpf/notes/readme.txt"));
            Assert.False(bridge.CanShowInExplorer);
            bridge.ShowInExplorer();
            bridge.SelectEntry(Row(bridge, "mods/readme.txt"));
            bridge.ShowInExplorer();
            Assert.Equal([(Path.Combine(Work, "mods", "readme.txt"), true)], revealed);
        }
        finally
        {
            ExplorerViewModel.RevealInExplorer = reveal;
        }
    }

    [AvaloniaFact]
    public async Task AScopeKeepsTheSearchToAFolderItsSubfoldersOrAnRpf()
    {
        ExplorerViewModel bridge = Game();
        bridge.OpenArchive(inner);
        bridge.Navigate("levels/gta5/props");
        Settle(bridge);
        // The folder alone: its own listing, filtered, folders and RPFs included, with no index.
        bridge.BeginSearch(SearchScope.Folder);
        bridge.SetSearchText("v_");
        await Searched(bridge);
        Assert.True(bridge.IsSearching);
        Assert.False(bridge.SearchShowsLocation);
        Assert.Equal(["v_street.rpf"], bridge.EntriesModel.Select(item => item.Name));
        Assert.Equal("1 item", bridge.TabTitle);

        // With subfolders, everything under it, from the index.
        bridge.SetSearchText("readme");
        bridge.ToggleSearchSubfolders();
        await Searched(bridge);
        Assert.True(bridge.SearchShowsLocation);
        Assert.Equal(["x64i.rpf/levels/gta5/props/v_street.rpf/notes/readme.txt"], Names(bridge));

        bridge.BeginSearch(SearchScope.Archive);
        await Searched(bridge);
        Assert.Equal(["x64i.rpf/levels/gta5/props/v_street.rpf/notes/readme.txt", "x64i.rpf/levels/gta5/readme.txt"], Names(bridge).Order());

        // Ending it shows the folder as it is.
        bridge.EndSearch();
        Assert.False(bridge.IsSearching);
        Assert.Equal("", bridge.SearchQuery);
        Assert.Equal("levels/gta5/props", bridge.CurrentPath);
        Assert.Equal(["v_street.rpf"], bridge.EntriesModel.Select(item => item.Name));
    }

    [AvaloniaFact]
    public async Task TheFolderIsSearchedWithTheSameMatching()
    {
        ExplorerViewModel bridge = Game();
        bridge.BeginSearch(SearchScope.Folder);
        bridge.SetSearchText("*.rpf");
        await Searched(bridge);
        Assert.True(bridge.SearchWildcards);
        Assert.Equal(["x64i.rpf"], bridge.EntriesModel.Select(item => item.Name));
        bridge.ToggleSearchRegex();
        bridge.SetSearchText("^(mods|update)$");
        await Searched(bridge);
        Assert.Equal(["mods", "update"], bridge.EntriesModel.Select(item => item.Name));
        Assert.Equal("2 items", bridge.TabTitle);
        // A folder opened from the folder's search is where the search ends.
        bridge.ActivateEntry(0);
        Assert.False(bridge.IsSearching);
        Assert.Equal("mods", bridge.CurrentPath);
    }

    [AvaloniaFact]
    public async Task OpenLocationGoesToTheFileAndBackEndsTheSearch()
    {
        ExplorerViewModel bridge = Game();
        bridge.BeginSearch();
        bridge.SetSearchText("readme");
        await Searched(bridge);
        bridge.SelectEntry(Row(bridge, "x64i.rpf/levels/gta5/props/v_street.rpf/notes/readme.txt"));
        bridge.OpenSelectedLocation();
        Settle(bridge);
        Assert.False(bridge.IsSearching);
        Assert.True(bridge.InArchive);
        Assert.Equal(@"x64i.rpf\levels\gta5\props\v_street.rpf\notes", bridge.AddressText);
        Assert.Equal(["readme.txt"], bridge.EntriesModel.Where(item => item.Selected).Select(item => item.Name));

        // The next search starts afresh.
        bridge.BeginSearch();
        await Searched(bridge);
        Assert.Equal("", bridge.SearchText);
        bridge.GoBack();
        Assert.False(bridge.IsSearching);
    }

    [AvaloniaFact]
    public async Task AResultAtANestedRpfsRootOpensThatRpf()
    {
        ExplorerViewModel bridge = Game();
        bridge.BeginSearch();
        bridge.SetSearchText("prop_bench");
        await Searched(bridge);
        bridge.SelectEntry(0);
        bridge.OpenSelectedLocation();
        Settle(bridge);
        Assert.False(bridge.IsSearching);
        Assert.Equal(@"x64i.rpf\levels\gta5\props\v_street.rpf", bridge.AddressText);
        Assert.Equal(["prop_bench_01a.ydr"], bridge.EntriesModel.Where(item => item.Selected).Select(item => item.Name));
    }

    [AvaloniaFact]
    public async Task OpeningAResultOpensItWithoutLeavingTheSearch()
    {
        ExplorerViewModel bridge = Game();
        var ytd = new RpfArchive("textures.rpf");
        ytd.AddResource("vehicles/adder.ytd", Textures.TextureTestKit.Bytes(Textures.TextureTestKit.Dictionary("adder_body")));
        ytd.Save(Path.Combine(Work, "textures.rpf"));
        TextFile? opened = null;
        bridge.TextFileOpened += (_, file) => opened = file;
        bridge.BeginSearch();
        bridge.SetSearchText("readme");
        await Searched(bridge);

        // A text file in a nested RPF: in the viewer, and the results stay.
        bridge.ActivateEntry(Row(bridge, "x64i.rpf/levels/gta5/props/v_street.rpf/notes/readme.txt"));
        Assert.True(bridge.IsSearching);
        Assert.Equal("readme.txt", opened?.Document.Name);
        Assert.Equal(@"x64i.rpf\levels\gta5\props\v_street.rpf\notes", Assert.Single(RecentFile.Read()).Parent);
        // Saved back where it was found, into its RPF, as from its folder.
        Assert.NotNull(opened?.SaveTarget);
        Assert.Equal(3, bridge.SearchHitCount);

        // A texture dictionary in an RPF: in the texture editor, its saves going back to that RPF.
        bridge.SetSearchText("adder");
        await Searched(bridge);
        bridge.ActivateEntry(Row(bridge, "textures.rpf/vehicles/adder.ytd"));
        Assert.True(bridge.IsSearching);
        Assert.Equal("adder.ytd", bridge.TextureViewer.SourceName);
    }

    [AvaloniaFact]
    public async Task A_drawable_found_by_search_finds_its_textures_as_it_does_from_its_folder()
    {
        ExplorerViewModel bridge = Game();
        SaveArchive(Path.Combine(Work, "props.rpf"),
            ("stuff/prop_seat.ydr", "model"), ("stuff/prop_seat.ytd", "named"), ("stuff/b_shared.ytd", "b"), ("stuff/a_shared.ytd", "a"),
            ("other/c_elsewhere.ytd", "c"));
        ModelFile? opened = null;
        bridge.ModelFileOpened += (_, file) => opened = file;
        bridge.BeginSearch();
        bridge.SetSearchText("prop_seat.ydr");
        await Searched(bridge);

        bridge.ActivateEntry(Row(bridge, "props.rpf/stuff/prop_seat.ydr"));
        Assert.True(bridge.IsSearching);
        Assert.NotNull(opened);
        // The dictionary named for it, read with it; the folder's others, in name order, each read where it lives when
        // the viewer reaches it; nothing from another folder.
        Assert.Equal(Bytes("named"), Assert.Single(opened.Dictionaries));
        Assert.Equal(["a_shared.ytd", "b_shared.ytd"], opened.Nearby.Select(dictionary => dictionary.Name));
        Assert.Equal(Bytes("b"), await Task.Run(() => opened.Nearby[1].Read()));
        // Its embedded textures open from the viewer too.
        Assert.NotNull(opened.OpenTextures);
    }

    [AvaloniaFact]
    public async Task OpeningAnRpfResultBrowsesItInANewTab()
    {
        MakeGame();
        RpfArchive street = Archive("v_street.rpf", ("prop_bench_01a.ydr", "b"));
        SaveArchive(Path.Combine(Work, "x64i.rpf"), ("levels/gta5/props/v_street.rpf", street));
        var tabs = new ExplorerTabsViewModel();
        ExplorerViewModel bridge = tabs.ActiveBridge;
        bridge.OpenGame(Work);
        Settle(bridge);
        bridge.BeginSearch();
        bridge.SetSearchText("v_street");
        await Searched(bridge);
        bridge.ActivateEntry(Row(bridge, "x64i.rpf/levels/gta5/props/v_street.rpf"));
        Settle(tabs.ActiveBridge);
        Assert.Equal(2, tabs.Tabs.Count);
        Assert.True(tabs.Tabs[0].IsSearching);
        ExplorerViewModel opened = tabs.ActiveBridge;
        Assert.NotSame(bridge, opened);
        Assert.True(opened.InArchive);
        Assert.Equal(@"x64i.rpf\levels\gta5\props\v_street.rpf", opened.AddressText);
        Assert.Equal(["prop_bench_01a.ydr"], opened.EntriesModel.Select(item => item.Name));
    }

    [AvaloniaFact]
    public async Task CopyPathAndCopyWorkOnResultsWhereverTheyLive()
    {
        ExplorerViewModel bridge = Game();
        bridge.BeginSearch();
        bridge.SetSearchText("readme");
        await Searched(bridge);
        bridge.SelectEntry(Row(bridge, "x64i.rpf/levels/gta5/props/v_street.rpf/notes/readme.txt"));
        bridge.SelectEntry(Row(bridge, "mods/readme.txt"), Avalonia.Input.KeyModifiers.Control);
        bridge.CopySelectedPath();
        Assert.Equal($"{Path.Combine(Work, "mods", "readme.txt")}\n{inner}::levels/gta5/props/v_street.rpf/notes/readme.txt",
            string.Join("\n", Clipboard.Text!.Split('\n').Order()));

        Assert.True(await bridge.CopySelection());
        Settle(bridge);
        Assert.Equal(["loose readme", "nested readme"], Clipboard.Files.Select(File.ReadAllText).Order());
    }

    [AvaloniaFact]
    public async Task RenamingAndDeletingAResultSavesItsArchive()
    {
        ExplorerViewModel bridge = Game();
        bridge.BeginSearch();
        bridge.SetSearchText("prop_b");
        await Searched(bridge);
        bridge.SelectEntry(Row(bridge, "x64i.rpf/levels/gta5/props/v_street.rpf/prop_bench_01a.ydr"));
        Assert.True(bridge.CanRenameSelection);
        Assert.Equal("An entry with this name already exists", bridge.RenameNameError("prop_bin_01a.ydr"));
        Assert.True(bridge.RenameSelected("prop_bench_02.ydr"));
        Settle(bridge);
        await Searched(bridge);
        Assert.Equal("Renamed prop_bench_01a.ydr to prop_bench_02.ydr", bridge.Status);
        Assert.Contains("x64i.rpf/levels/gta5/props/v_street.rpf/prop_bench_02.ydr", Names(bridge));
        Assert.NotNull(ReadSavedEntry(inner, "levels/gta5/props/v_street.rpf/prop_bench_02.ydr"));

        // Delete, across a nested RPF and a loose file at once.
        bridge.SetSearchText("readme");
        await Searched(bridge);
        bridge.SelectEntry(Row(bridge, "x64i.rpf/levels/gta5/props/v_street.rpf/notes/readme.txt"));
        bridge.SelectEntry(Row(bridge, "mods/readme.txt"), Avalonia.Input.KeyModifiers.Control);
        Assert.True(bridge.DeleteSelectedFiles());
        Settle(bridge);
        await Searched(bridge);
        Assert.Null(ReadSavedEntry(inner, "levels/gta5/props/v_street.rpf/notes/readme.txt"));
        Assert.Equal(["x64i.rpf/levels/gta5/readme.txt"], Names(bridge));
    }

    [AvaloniaFact]
    public async Task ACopyStartedJustBeforeTheSearchEndsStillCopies()
    {
        ExplorerViewModel bridge = Game();
        bridge.BeginSearch();
        bridge.SetSearchText("readme");
        await Searched(bridge);
        bridge.SelectEntry(Row(bridge, "x64i.rpf/levels/gta5/props/v_street.rpf/notes/readme.txt"));
        Assert.True(await bridge.CopySelection());
        // The search ends while the copy waits in the queue: it knows where its file lives all the same.
        bridge.EndSearch();
        Settle(bridge);
        Assert.Equal("nested readme", File.ReadAllText(Assert.Single(Clipboard.Files)));
    }

    [AvaloniaFact]
    public async Task PropertiesSurviveTheResultsBeingFoundAgain()
    {
        ExplorerViewModel bridge = Game();
        bridge.BeginSearch();
        bridge.SetSearchText("carcols");
        await Searched(bridge);
        bridge.SelectEntry(0);
        Task<EntryProperties?> reading = bridge.ReadSelectionProperties();
        // The search runs again mid-read, as the index filling in makes it: new results, the same file selected.
        bridge.SetSearchText("carcols.");
        await Searched(bridge);
        Assert.Equal(["carcols.ymt"], bridge.EntriesModel.Where(item => item.Selected).Select(item => item.Name));
        Settle(bridge);
        Assert.Equal("carcols.ymt", Assert.IsType<EntryProperties>(reading.Result).Name);
    }

    [AvaloniaFact]
    public async Task PropertiesDescribeAResultInItsArchive()
    {
        ExplorerViewModel bridge = Game();
        bridge.BeginSearch();
        bridge.SetSearchText("carcols");
        await Searched(bridge);
        bridge.SelectEntry(0);
        Task<EntryProperties?> reading = bridge.ReadSelectionProperties();
        Settle(bridge);
        EntryProperties properties = Assert.IsType<EntryProperties>(reading.Result);
        Assert.Equal("carcols.ymt", properties.Name);
        Assert.Equal("common/data/carcols.ymt", properties.Sections[0].Rows.Single(row => row.Label == "Path").Value);
        _ = update;
    }
}
