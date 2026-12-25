using System.Collections.Specialized;
using Avalonia.Input;
using HikariHopper.Core;
using HikariHopper.ViewModels;

namespace HikariHopper.Tests;

/// <summary>Port of <c>tests/test_bridge.py</c>.</summary>
[Collection(ExplorerCollection.Name)]
public sealed class ExplorerViewModelTests : ExplorerTestBase
{
    private static int PropertyChanges(ExplorerViewModel bridge, string property, Action action)
    {
        int count = 0;
        void Handler(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
        {
            if (e.PropertyName == property)
                count++;
        }
        bridge.PropertyChanged += Handler;
        try { action(); }
        finally { bridge.PropertyChanged -= Handler; }
        return count;
    }

    private ExplorerViewModel OpenGameWith(params string[] files)
    {
        MakeGame();
        foreach (string name in files)
            Write(Path.Combine(Work, name), name);
        var bridge = new ExplorerViewModel();
        bridge.OpenGame(Work);
        return bridge;
    }

    [AvaloniaFact]
    public void ANewTabAndAClosedWorkspaceAreEmpty()
    {
        var bridge = new ExplorerViewModel();

        Assert.False(bridge.HasWorkspace);
        Assert.False(bridge.HasGame);
        Assert.False(bridge.HasArchive);
        Assert.Equal("No game", bridge.ArchiveName);
        Assert.Equal(0, bridge.VisibleCount);
        Assert.Empty(bridge.TreeModel);
        Assert.Equal(-1, bridge.SelectedIndex);
        Assert.Equal(0, bridge.SelectionCount);
        Assert.Equal("list", bridge.ViewMode);
        Assert.Equal("New tab", bridge.TabTitle);
        Assert.Equal("No game loaded  ·  Configure game paths in Settings", bridge.Status);

        // A workspace closed goes back to that.
        var closed = OpenGameWith("a.txt");
        closed.CloseWorkspace();
        Assert.False(closed.HasWorkspace);
        Assert.Empty(closed.EntriesModel);
        Assert.Empty(closed.TreeModel);
        Assert.Equal(".", closed.CurrentPath);
        Assert.Equal(-1, closed.TreeFocusIndex);
        Assert.Equal("No game loaded  ·  Configure game paths in Settings", closed.Status);
    }

    [AvaloniaFact]
    public void ViewModeAcceptsOnlyListAndGrid()
    {
        var bridge = new ExplorerViewModel();
        int changes = PropertyChanges(bridge, nameof(ExplorerViewModel.ViewMode), () =>
        {
            bridge.SetViewMode("grid");
            bridge.SetViewMode("unsupported");
            bridge.SetViewMode("GRID");
        });
        Assert.Equal("grid", bridge.ViewMode);
        Assert.Equal(1, changes);

        changes += PropertyChanges(bridge, nameof(ExplorerViewModel.ViewMode), () => bridge.SetViewMode("list"));
        Assert.Equal("list", bridge.ViewMode);
        Assert.Equal(2, changes);
    }

    [AvaloniaFact]
    public void EntrySelectionSupportsControlShiftAndSelectAll()
    {
        var bridge = OpenGameWith("a.txt", "b.txt", "c.txt", "d.txt");

        bridge.SelectEntry(1);
        bridge.SelectEntry(3, KeyModifiers.Shift);
        Assert.Equal(3, bridge.SelectionCount);
        Assert.Equal(3, bridge.SelectedIndex);
        Assert.Equal("3 items", bridge.SelectedName);
        Assert.True(bridge.EntriesModel[2].Selected);

        bridge.SelectEntry(2, KeyModifiers.Control);
        Assert.Equal(2, bridge.SelectionCount);
        Assert.False(bridge.EntriesModel[2].Selected);

        bridge.SelectAllEntries();
        Assert.Equal(bridge.VisibleCount, bridge.SelectionCount);
        Assert.True(bridge.HasSelection);
        Assert.True(bridge.SelectionDeletable);
    }

    [AvaloniaFact]
    public void SingleSelectionReportsNameAndSize()
    {
        var bridge = OpenGameWith("a.txt");
        bridge.SelectEntry(RowFor(bridge, "a.txt"));
        Assert.Equal("a.txt", bridge.SelectedName);
        Assert.Equal("5 B", bridge.SelectedSize);
        bridge.ClearEntrySelection();
        Assert.Equal("", bridge.SelectedName);
        Assert.Equal("", bridge.SelectedSize);
        Assert.All(bridge.EntriesModel, item => Assert.False(item.Selected));
    }

    [AvaloniaFact]
    public void HeadersSortByNameTypeAndNumericSize()
    {
        MakeGame();
        Directory.CreateDirectory(Path.Combine(Work, "z_folder"));
        Directory.CreateDirectory(Path.Combine(Work, "a_folder"));
        File.WriteAllBytes(Path.Combine(Work, "small.ydr"), new byte[1]);
        File.WriteAllBytes(Path.Combine(Work, "large.ytd"), new byte[100]);
        File.WriteAllBytes(Path.Combine(Work, "medium.txt"), new byte[10]);
        var bridge = new ExplorerViewModel();
        bridge.OpenGame(Work);

        bridge.SortEntries("name");
        Assert.False(bridge.SortAscending);
        Assert.Equal(["z_folder", "a_folder"], ListedNames(bridge).Take(2));

        List<long> FileSizes() => bridge.EntriesModel.Where(item => !item.IsDirectory).Select(item => item.Size).ToList();
        // Sizes start from the largest; the folders stay in name order from A either way.
        bridge.SortEntries("size");
        Assert.Equal("size", bridge.SortColumn);
        Assert.False(bridge.SortAscending);
        Assert.Equal(FileSizes().OrderDescending(), FileSizes());
        Assert.Equal(["a_folder", "z_folder"], ListedNames(bridge).Take(2));
        bridge.SortEntries("size");
        Assert.Equal(FileSizes().Order(), FileSizes());
        Assert.Equal(["a_folder", "z_folder"], ListedNames(bridge).Take(2));

        bridge.SortEntries("type");
        var kinds = bridge.EntriesModel.Where(item => !item.IsDirectory).Select(item => item.Kind.ToLowerInvariant()).ToList();
        Assert.Equal(kinds.Order(StringComparer.Ordinal), kinds);

        bridge.SortEntries("unknown");
        Assert.Equal("type", bridge.SortColumn);
    }

    [AvaloniaFact]
    public void SortingPreservesSelection()
    {
        MakeGame();
        File.WriteAllBytes(Path.Combine(Work, "small.txt"), new byte[1]);
        File.WriteAllBytes(Path.Combine(Work, "large.txt"), new byte[100]);
        var bridge = new ExplorerViewModel();
        bridge.OpenGame(Work);
        bridge.SelectEntry(RowFor(bridge, "small.txt"));

        bridge.SortEntries("size");

        Assert.Equal("small.txt", bridge.SelectedName);
        Assert.Equal(1, bridge.SelectionCount);
        Assert.Equal("small.txt", bridge.EntriesModel[bridge.SelectedIndex].Name);
        Assert.True(bridge.EntriesModel[bridge.SelectedIndex].Selected);
    }

    [AvaloniaFact]
    public void SearchFiltersCaseInsensitively()
    {
        var bridge = OpenGameWith("Alpha.txt", "beta.txt");
        bridge.SetSearch("ALP");
        Assert.Equal("ALP", bridge.SearchQuery);
        Assert.Equal(["Alpha.txt"], ListedNames(bridge));
        Assert.Equal(1, bridge.VisibleCount);
        Assert.Equal(3, bridge.TotalCount);
    }

    [AvaloniaFact]
    public void MarqueeSelectionReplacesAddsAndToggles()
    {
        var bridge = OpenGameWith("a.txt", "b.txt", "c.txt", "d.txt");
        bridge.BeginMarqueeSelection(KeyModifiers.None);
        bridge.UpdateMarqueeSelection(1, 3);
        bridge.UpdateMarqueeSelection(2, 3);
        bridge.EndMarqueeSelection();
        Assert.Equal(2, bridge.SelectionCount);

        bridge.BeginMarqueeSelection(KeyModifiers.Shift);
        bridge.UpdateMarqueeSelection(0, 1);
        bridge.EndMarqueeSelection();
        Assert.Equal(4, bridge.SelectionCount);

        bridge.BeginMarqueeSelection(KeyModifiers.Control);
        bridge.UpdateMarqueeSelection(1, 2);
        bridge.EndMarqueeSelection();
        Assert.Equal(2, bridge.SelectionCount);
        Assert.True(bridge.EntriesModel[0].Selected);
        Assert.True(bridge.EntriesModel[3].Selected);
    }

    [AvaloniaFact]
    public void GridMarqueeSelectsNonContiguousRows()
    {
        var bridge = OpenGameWith("a.txt", "b.txt", "c.txt", "d.txt");

        bridge.BeginMarqueeSelection(KeyModifiers.None);
        bridge.UpdateMarqueeRows([0, 2, 4, 99]);
        bridge.EndMarqueeSelection();

        Assert.Equal(3, bridge.SelectionCount);
        Assert.Equal([0, 2, 4], bridge.EntriesModel.Select((item, row) => (item, row))
            .Where(pair => pair.item.Selected).Select(pair => pair.row));
    }

    [AvaloniaFact]
    public void TreeSelectionUpdatesWithoutResettingTheModel()
    {
        MakeGame();
        Directory.CreateDirectory(Path.Combine(Work, "mods", "nested"));
        var bridge = new ExplorerViewModel();
        bridge.OpenGame(Work);
        // The tree starts inside the root: at the root nothing in it is selected.
        TreeItem mods = bridge.TreeModel[0];
        Assert.Equal("mods", mods.Label);
        Assert.False(mods.Selected);
        var actions = new List<NotifyCollectionChangedAction>();
        bridge.TreeModel.CollectionChanged += (_, e) => actions.Add(e.Action);

        bridge.Navigate("mods");

        Assert.Empty(actions);
        Assert.Same(mods, bridge.TreeModel[0]);
        Assert.True(mods.Selected);
    }

    [AvaloniaFact]
    public void TreeExpansionInsertsAndRemovesRowsWithoutReset()
    {
        MakeGame();
        Directory.CreateDirectory(Path.Combine(Work, "a", "child"));
        Directory.CreateDirectory(Path.Combine(Work, "b"));
        var bridge = new ExplorerViewModel();
        bridge.OpenGame(Work);
        TreeItem sibling = TreeRow(bridge, "b");
        var actions = new List<NotifyCollectionChangedAction>();
        bridge.TreeModel.CollectionChanged += (_, e) => actions.Add(e.Action);

        bridge.ToggleTreeNode("game://a");
        Assert.Equal([NotifyCollectionChangedAction.Add], actions);
        Assert.Equal(["a", "child", "b"], TreeLabels(bridge));
        Assert.Same(sibling, bridge.TreeModel[2]);

        bridge.ToggleTreeNode("game://a");
        Assert.Equal([NotifyCollectionChangedAction.Add, NotifyCollectionChangedAction.Remove], actions);
        Assert.Equal(2, bridge.TreeModel.Count);
    }

    [AvaloniaFact]
    public void TreeClickNavigatesWithoutExpandingFolder()
    {
        MakeGame();
        Directory.CreateDirectory(Path.Combine(Work, "mods", "nested"));
        var bridge = new ExplorerViewModel();
        bridge.OpenGame(Work);

        bridge.NavigateTree("game://mods");

        TreeItem mods = bridge.TreeModel[0];
        Assert.True(mods.Selected);
        Assert.False(mods.Expanded);
        Assert.Equal(1, bridge.TreeModel.Count);
    }

    [AvaloniaFact]
    public void TreeRowActivationNavigatesAndExpandsFolder()
    {
        MakeGame();
        Directory.CreateDirectory(Path.Combine(Work, "mods", "nested"));
        var bridge = new ExplorerViewModel();
        bridge.OpenGame(Work);

        bridge.ActivateTreeRow(0);

        Assert.Equal("mods", bridge.CurrentPath);
        Assert.True(bridge.TreeModel[0].Expanded);
        Assert.Equal("nested", bridge.TreeModel[1].Label);
    }

    [AvaloniaFact]
    public void OpensARealFiveFuryArchive()
    {
        string path = SaveArchive(Path.Combine(Work, "sample.rpf"), ("folder/readme.txt", "hello"));
        var bridge = new ExplorerViewModel();

        bridge.OpenArchive(path);

        Assert.True(bridge.HasArchive);
        Assert.True(bridge.HasWorkspace);
        Assert.Equal("sample.rpf", bridge.ArchiveName);
        Assert.Equal("sample.rpf", bridge.TabTitle);
        Assert.Equal(1, bridge.VisibleCount);
        Assert.Equal(["folder"], TreeLabels(bridge));
        Assert.Equal(-1, bridge.SelectedIndex);
        Assert.Equal("Opened sample.rpf", bridge.Status);
    }

    [AvaloniaFact]
    public void ArchivedFilesShowWhatTheyTakeAndWhetherTheyAreCompressed()
    {
        string text = string.Concat(Enumerable.Repeat("the same line again and again\n", 400));
        var archive = new FiveFury.Rpf.RpfArchive("sizes.rpf");
        archive.AddBinary("deflated.txt", Bytes(text), FiveFury.Rpf.RpfBinaryCompression.Deflate);
        archive.AddBinary("plain.txt", Bytes(text));
        archive.AddResource("textures.ytd", Textures.TextureTestKit.Bytes(Textures.TextureTestKit.Dictionary("paint", "detail")));
        string path = Path.Combine(Work, "sizes.rpf");
        archive.Save(path);
        var bridge = new ExplorerViewModel();
        bridge.OpenArchive(path);
        EntryItem Row(string name) => bridge.EntriesModel.Single(item => item.Name == name);

        // A compressed file shows the bytes it takes in the archive; its whole size is kept for reading it.
        EntryItem deflated = Row("deflated.txt");
        // Its type is just what it is, compressed or not.
        Assert.Equal("Text Document", deflated.TypeText);
        Assert.Equal(text.Length, deflated.Size);
        Assert.True(deflated.Record.StoredSize < text.Length / 10);
        Assert.Equal(Formatting.FormatSize(deflated.Record.StoredSize), deflated.SizeText);

        EntryItem plain = Row("plain.txt");
        Assert.Equal("Text Document", plain.TypeText);
        Assert.Equal(Formatting.FormatSize(text.Length), plain.SizeText);

        // A resource is always kept deflated; its padded in-memory size isn't what's shown.
        EntryItem ytd = Row("textures.ytd");
        Assert.Equal("Texture Dictionary", ytd.TypeText);
        Assert.True(ytd.Record.StoredSize < ytd.Size);
        Assert.Equal(Formatting.FormatSize(ytd.Record.StoredSize), ytd.SizeText);
        Assert.Equal("Texture Dictionary", ytd.Kind);

        // Sorted by size, by the size shown, the largest first.
        bridge.SortEntries("size");
        Assert.Equal(bridge.EntriesModel.OrderByDescending(item => item.Record.ShownSize).Select(item => item.Name),
            bridge.EntriesModel.Select(item => item.Name));
    }

    [AvaloniaFact]
    public void NestedArchiveOpensFromFolderTree()
    {
        string outer = SaveArchive(Path.Combine(Work, "outer.rpf"),
            ("nested.rpf", Archive("nested.rpf", ("inside/readme.txt", "nested"))));
        var bridge = new ExplorerViewModel();
        bridge.OpenArchive(outer);
        Assert.Equal(outer, bridge.Provider.ArchivePath);

        Assert.Equal("nested.rpf", bridge.TreeModel[0].Label);
        string nestedPath = bridge.TreeModel[0].Path;
        bridge.NavigateTree(nestedPath);

        Assert.Equal("nested.rpf", bridge.ArchiveName);
        Assert.Equal("nested.rpf", bridge.TabTitle); // The tab names where it is.
        Assert.Equal(1, bridge.VisibleCount);
        Assert.Equal("inside", bridge.EntriesModel[0].Name);
        Assert.Equal(["nested.rpf", "inside"], TreeLabels(bridge));
        Assert.True(bridge.TreeModel[0].Expanded);
        Assert.True(bridge.TreeModel[0].Selected);
        Assert.Equal(nestedPath, bridge.TreeFocusPath);
        Assert.Equal(0, bridge.TreeFocusIndex);
        Assert.Equal("Opened nested archive", bridge.Status);
        // Saves still go to the root archive's file, inside the nested one and after a refresh.
        Assert.Equal(outer, bridge.Provider.ArchivePath);
        bridge.Refresh();
        Assert.Equal(outer, bridge.Provider.ArchivePath);
    }

    [AvaloniaFact]
    public void FolderActivationInsideNestedArchiveUsesLocalPath()
    {
        var nested = Archive("netflix-force-4k-main.rpf", ("netflix-force-4k-main", null!));
        string outer = SaveArchive(Path.Combine(Work, "outer.rpf"), ("New folder/netflix-force-4k-main.rpf", nested));
        var bridge = new ExplorerViewModel();
        bridge.OpenArchive(outer);

        bridge.ActivateEntry(0);
        bridge.ActivateEntry(0);
        bridge.ActivateEntry(0);

        Assert.Equal("netflix-force-4k-main", bridge.CurrentPath);
        Assert.Equal(["new folder", "netflix-force-4k-main.rpf", "netflix-force-4k-main"],
            bridge.NavigationPathSegments.Select(segment => segment.Label));
        Assert.Equal(["new folder", "netflix-force-4k-main.rpf", "netflix-force-4k-main"], TreeLabels(bridge));
        Assert.Equal("netflix-force-4k-main", bridge.TabTitle);
    }

    [AvaloniaFact]
    public void GameFolderIsThePrimaryWorkspace()
    {
        MakeGame();
        Directory.CreateDirectory(Path.Combine(Work, "mods", "nested"));
        SaveArchive(Path.Combine(Work, "x64a.rpf"), ("common/data/example.xml", "<example />"));
        string name = Path.GetFileName(Work);
        var bridge = new ExplorerViewModel();
        var opened = new List<string>();
        bridge.GameOpened += (_, path) => opened.Add(path);
        bridge.OpenGame(Work);

        Assert.Equal([Work], opened);
        Assert.True(bridge.HasWorkspace);
        Assert.True(bridge.HasGame);
        Assert.False(bridge.HasArchive);
        Assert.Equal(Work, bridge.GamePath);
        Assert.Equal(3, bridge.VisibleCount);
        Assert.Equal(["mods", "x64a.rpf"], TreeLabels(bridge));
        Assert.Equal(-1, bridge.SelectedIndex);
        Assert.Equal("Loaded GTA V Legacy", bridge.Status);
        Assert.Equal("Home", bridge.TabTitle);

        bridge.SelectEntry(0);
        Assert.Equal(0, bridge.SelectedIndex);
        bridge.Navigate("mods");
        Assert.Equal("mods", bridge.TabTitle);
        Assert.Equal(-1, bridge.SelectedIndex);
        Assert.True(bridge.CanGoBack);
        bridge.GoBack();
        Assert.Equal(".", bridge.CurrentPath);
        Assert.True(bridge.CanGoForward);
        bridge.GoForward();
        Assert.Equal("mods", bridge.CurrentPath);
        bridge.GoUp();
        Assert.Equal(".", bridge.CurrentPath);
        Assert.False(bridge.CanGoUp);
        Assert.Equal("Home", bridge.TabTitle);

        bridge.ActivateEntry(RowFor(bridge, "x64a.rpf"));

        Assert.True(bridge.HasArchive);
        Assert.True(bridge.InArchive);
        Assert.Equal("x64a.rpf", bridge.ArchiveName);
        Assert.Equal("x64a.rpf", bridge.TabTitle);
        Assert.Equal(["x64a.rpf"], bridge.ArchiveGamePathParts);
        Assert.Equal(["mods", "x64a.rpf", "common"], TreeLabels(bridge));

        bridge.ToggleTreeNode(bridge.TreeModel[2].Path);
        Assert.Equal("data", bridge.TreeModel[3].Label);
        Assert.False(bridge.TreeModel[3].HasChildren);

        bridge.ToggleTreeNode("rpf://x64a.rpf");
        Assert.Equal(["mods", "x64a.rpf"], TreeLabels(bridge));

        bridge.ToggleTreeNode("game://mods");
        Assert.Equal("nested", bridge.TreeModel[1].Label);
        Assert.False(bridge.TreeModel[1].HasChildren);
        bridge.ToggleTreeNode("game://mods");
        Assert.Equal(2, bridge.TreeModel.Count);
    }

    [AvaloniaFact]
    public void AnRpfOpenedFromOutsideTheGameIsTheTabsRootUntilItCloses()
    {
        MakeGame();
        Directory.CreateDirectory(Path.Combine(Work, "mods"));
        string elsewhere = Path.Combine(Path.GetTempPath(), $"hh-external-{Guid.NewGuid():N}");
        Directory.CreateDirectory(elsewhere);
        try
        {
            string external = SaveArchive(Path.Combine(elsewhere, "addon.rpf"), ("stream/readme.txt", "addon"));
            var bridge = new ExplorerViewModel();
            bridge.OpenGame(Work);
            Assert.Equal(["mods"], TreeLabels(bridge));

            // The RPF is the root now: the tree holds only its folders, not the game's mixed in, and the
            // tab names it.
            bridge.OpenArchive(external);
            Assert.True(bridge.HasGame);
            Assert.True(bridge.ArchiveIsRoot);
            Assert.Equal(["stream"], TreeLabels(bridge));
            Assert.Equal("addon.rpf", bridge.TabTitle);
            Assert.Empty(bridge.NavigationPathSegments);

            // Inside it, then back to its root, which is the RPF, not the game.
            bridge.ActivateEntry(RowFor(bridge, "stream"));
            Assert.Equal("stream", bridge.TabTitle);
            bridge.NavigateTree("archive://.");
            Assert.True(bridge.InArchive);
            Assert.Equal("addon.rpf", bridge.TabTitle);

            // Closing it gives the tab back to the game.
            bridge.CloseArchive();
            Assert.False(bridge.ArchiveIsRoot);
            Assert.Equal(["mods"], TreeLabels(bridge));
            Assert.Equal("Home", bridge.TabTitle);
            bridge.CloseWorkspace();
        }
        finally
        {
            Directory.Delete(elsewhere, recursive: true);
        }
    }

    [AvaloniaFact]
    public void NestedArchiveKeepsCompleteGameTreeRoute()
    {
        MakeGame();
        string name = Path.GetFileName(Work);
        var inner = Archive("inner.rpf", ("final/readme.txt", "inner"));
        SaveArchive(Path.Combine(Work, "outer.rpf"), ("branch/keep.txt", "outer"), ("branch/inner.rpf", inner));
        var bridge = new ExplorerViewModel();
        bridge.OpenGame(Work);
        bridge.NavigateTree(TreeRow(bridge, "outer.rpf").Path);
        string branchPath = TreeRow(bridge, "branch").Path;
        bridge.ToggleTreeNode(branchPath);

        bridge.NavigateTree(TreeRow(bridge, "inner.rpf").Path);

        Assert.Equal(["outer.rpf", "branch", "inner.rpf", "final"], TreeLabels(bridge));
        Assert.True(bridge.TreeModel[0].Expanded);
        Assert.True(bridge.TreeModel[1].Expanded);
        Assert.True(bridge.TreeModel[2].Expanded);
        Assert.True(bridge.TreeModel[2].Selected);
        Assert.Equal(["outer.rpf", "branch", "inner.rpf"], bridge.ArchiveGamePathParts);
        Assert.Equal(["outer.rpf", "branch", "inner.rpf"], bridge.NavigationPathSegments.Select(segment => segment.Label));
        Assert.Equal([true, false, true], bridge.NavigationPathSegments.Select(segment => segment.Archive));
        Assert.Equal("rpf://outer.rpf", bridge.NavigationPathSegments[0].Target);

        bridge.NavigateTree(branchPath);

        Assert.Equal("outer.rpf", bridge.ArchiveName);
        Assert.Equal("branch", bridge.CurrentPath);
        Assert.Equal(branchPath, bridge.TreeFocusPath);
        Assert.Equal(["outer.rpf", "branch", "inner.rpf", "final"], TreeLabels(bridge));
    }

    [AvaloniaFact]
    public void ComingBackToTheRootLeavesNoTreeRowFocused()
    {
        MakeGame();
        Directory.CreateDirectory(Path.Combine(Work, "mods"));
        Directory.CreateDirectory(Path.Combine(Work, "zz"));
        var bridge = new ExplorerViewModel();
        bridge.OpenGame(Work);
        Assert.Equal(-1, bridge.TreeFocusIndex);

        // In a folder, focus follows it; back at the root, no row is focused, so Enter opens nothing.
        bridge.Navigate("mods");
        Assert.Equal("game://mods", bridge.TreeFocusPath);
        bridge.GoBack();
        Assert.Equal(".", bridge.CurrentPath);
        Assert.Equal(-1, bridge.TreeFocusIndex);
        Assert.Equal("", bridge.TreeFocusPath);

        // A row focused at the root keeps its focus while the tree refreshes.
        bridge.FocusTreeRow(1);
        bridge.Refresh();
        Assert.Equal("game://zz", bridge.TreeFocusPath);
        Assert.Equal(1, bridge.TreeFocusIndex);

        // Another game opened in the tab is somewhere new: its root has no row focused either, even where
        // it has a folder of the same name.
        string other = Path.Combine(Work, "zz");
        File.WriteAllText(Path.Combine(other, "GTA5.exe"), "");
        Directory.CreateDirectory(Path.Combine(other, "zz"));
        bridge.OpenGame(other);
        Assert.Equal(".", bridge.CurrentPath);
        Assert.Equal(-1, bridge.TreeFocusIndex);
    }

    [AvaloniaFact]
    public void TreeFocusFollowsPathWhenRowsAreInserted()
    {
        MakeGame();
        Directory.CreateDirectory(Path.Combine(Work, "a_folder", "child"));
        SaveArchive(Path.Combine(Work, "z_archive.rpf"), ("readme.txt", "archive"));
        var bridge = new ExplorerViewModel();
        bridge.OpenGame(Work);
        string archivePath = TreeRow(bridge, "z_archive.rpf").Path;
        bridge.FocusTreePath(archivePath);
        int previousIndex = bridge.TreeFocusIndex;

        bridge.Navigate("a_folder/child");

        Assert.Equal(archivePath, bridge.TreeFocusPath);
        Assert.Equal(previousIndex + 1, bridge.TreeFocusIndex);
    }

    [AvaloniaFact]
    public void DeeplyNestedArchiveKeepsEveryArchiveNode()
    {
        MakeGame();
        string name = Path.GetFileName(Work);
        var deepest = Archive("deepest.rpf", ("final/readme.txt", "deepest"));
        var middle = Archive("middle.rpf", ("next/deepest.rpf", deepest));
        SaveArchive(Path.Combine(Work, "outer.rpf"), ("branch/middle.rpf", middle));
        var bridge = new ExplorerViewModel();
        bridge.OpenGame(Work);
        bridge.NavigateTree("rpf://outer.rpf");
        bridge.ToggleTreeNode(TreeRow(bridge, "branch").Path);
        bridge.NavigateTree(TreeRow(bridge, "middle.rpf").Path);
        bridge.ToggleTreeNode(TreeRow(bridge, "next").Path);
        string deepestPath = TreeRow(bridge, "deepest.rpf").Path;

        bridge.NavigateTree(deepestPath);

        Assert.Equal(["outer.rpf", "branch", "middle.rpf", "next", "deepest.rpf", "final"], TreeLabels(bridge));
        Assert.Equal(deepestPath, bridge.TreeFocusPath);
        Assert.Equal(["outer.rpf", "branch", "middle.rpf", "next", "deepest.rpf"], bridge.ArchiveGamePathParts);
    }

    [AvaloniaFact]
    public void LoadedFlatRpfHasNoTreeExpansionControl()
    {
        var flat = Archive("flat.rpf", ("navmesh.ynv", "flat"));
        var structured = Archive("structured.rpf", ("folder/readme.txt", "structured"));
        string outer = SaveArchive(Path.Combine(Work, "outer.rpf"), ("flat.rpf", flat), ("structured.rpf", structured));
        var bridge = new ExplorerViewModel();
        bridge.OpenArchive(outer);

        bridge.NavigateTree(TreeRow(bridge, "flat.rpf").Path);
        TreeItem flatRow = TreeRow(bridge, "flat.rpf");
        Assert.True(flatRow.Selected);
        Assert.False(flatRow.HasChildren);
        Assert.False(flatRow.Expanded);

        bridge.NavigateTree(TreeRow(bridge, "structured.rpf").Path);
        TreeItem structuredRow = TreeRow(bridge, "structured.rpf");
        Assert.True(structuredRow.HasChildren);
        Assert.True(structuredRow.Expanded);
    }

    [AvaloniaFact]
    public void UnopenedFlatGameRpfsLoseTheirExpandArrow()
    {
        MakeGame();
        SaveArchive(Path.Combine(Work, "flat.rpf"), ("navmesh.ynv", "flat"));
        SaveArchive(Path.Combine(Work, "structured.rpf"), ("folder/readme.txt", "structured"));
        var bridge = new ExplorerViewModel();
        bridge.OpenGame(Work);

        // Until its table has been read in the background, an unopened RPF may have children.
        Assert.True(TreeRow(bridge, "flat.rpf").HasChildren);
        WaitFor(() => !TreeRow(bridge, "flat.rpf").HasChildren);
        Assert.True(TreeRow(bridge, "structured.rpf").HasChildren);
    }

    [AvaloniaFact]
    public void UnopenedFlatNestedRpfsLoseTheirExpandArrow()
    {
        var flat = Archive("flat.rpf", ("navmesh.ynv", "flat"));
        var structured = Archive("structured.rpf", ("inner.rpf", Archive("inner.rpf", ("a.txt", "a"))));
        string outer = SaveArchive(Path.Combine(Work, "outer.rpf"), ("flat.rpf", flat), ("structured.rpf", structured));
        var bridge = new ExplorerViewModel();
        bridge.OpenArchive(outer);

        WaitFor(() => !TreeRow(bridge, "flat.rpf").HasChildren);
        // A nested RPF counts as something to expand, like a folder.
        Assert.True(TreeRow(bridge, "structured.rpf").HasChildren);
        Assert.False(TreeRow(bridge, "flat.rpf").Expanded);
    }

    /// <summary>Runs the UI thread's queued work until <paramref name="condition"/> holds, for up to five seconds.</summary>
    private static void WaitFor(Func<bool> condition)
    {
        var clock = System.Diagnostics.Stopwatch.StartNew();
        while (!condition())
        {
            Assert.True(clock.Elapsed < TimeSpan.FromSeconds(5), "Timed out waiting for the background archive read");
            Avalonia.Threading.Dispatcher.UIThread.RunJobs();
            Thread.Sleep(10);
        }
    }

    [AvaloniaFact]
    public void ArchiveKeepsItsGameRelativeBreadcrumb()
    {
        MakeGame();
        string archive = SaveArchive(Path.Combine(Work, "mods", "update", "update.rpf"), ("x64/data/example.xml", "<example />"));
        var bridge = new ExplorerViewModel();
        bridge.OpenGame(Work);
        bridge.OpenArchive(archive);

        Assert.Equal(["mods", "update", "update.rpf"], bridge.ArchiveGamePathParts);
        Assert.Empty(bridge.PathParts);

        bridge.Navigate("x64/data");

        Assert.Equal(["mods", "update", "update.rpf"], bridge.ArchiveGamePathParts);
        Assert.Equal(["x64", "data"], bridge.PathParts);
        Assert.Equal(["mods", "update", "update.rpf", "x64", "data"],
            bridge.NavigationPathSegments.Select(segment => segment.Label));
        Assert.Equal("game://mods", bridge.NavigationPathSegments[0].Target);
    }

    [AvaloniaFact]
    public void DirectoryNamedRpfNavigatesAsFolder()
    {
        MakeGame();
        Directory.CreateDirectory(Path.Combine(Work, "mods", "update", "update.rpf", "x64"));
        var bridge = new ExplorerViewModel();
        bridge.OpenGame(Work);
        bridge.ToggleTreeNode("game://mods");
        bridge.ToggleTreeNode("game://mods/update");

        TreeItem row = TreeRow(bridge, "update.rpf");
        Assert.Equal("folder", row.Kind);
        Assert.Equal("game://mods/update/update.rpf", row.Path);

        bridge.NavigateTree(row.Path);

        Assert.False(bridge.InArchive);
        Assert.Equal("mods/update/update.rpf", bridge.CurrentPath);
        Assert.Equal(1, bridge.VisibleCount);
    }

    [AvaloniaFact]
    public void CopiesNamesAndPathsToTheClipboard()
    {
        var bridge = OpenGameWith("a.txt", "b.txt");
        bridge.SelectEntry(RowFor(bridge, "a.txt"));
        bridge.CopySelectedName();
        Assert.Equal("a.txt", Clipboard.Text);
        Assert.Equal("Copied name", bridge.Status);

        bridge.SelectAllEntries();
        bridge.CopySelectedPath();
        Assert.Equal(string.Join("\n", ListedNames(bridge).Select(name => Path.Combine(Work, name))), Clipboard.Text);
        Assert.Equal("Copied 3 paths", bridge.Status);

        string archive = SaveArchive(Path.Combine(Work, "inner.rpf"), ("data/file.txt", "x"));
        bridge.OpenArchive(archive);
        bridge.SelectEntry(0);
        bridge.CopySelectedPath();
        Assert.Equal($"{archive}::data", Clipboard.Text);
        Assert.Equal("Copied path", bridge.Status);
    }

    [AvaloniaFact]
    public void ArchivedDragStagesStandaloneCopiesThatOutliveTheNextDrag()
    {
        string archive = SaveArchive(Path.Combine(Work, "sample.rpf"),
            ("data/root.txt", "root"), ("data/nested/child.txt", "child"), ("loose.txt", "loose"));
        var bridge = new ExplorerViewModel();
        bridge.OpenArchive(archive);

        IReadOnlyList<string> first = bridge.StartEntryDrag(RowFor(bridge, "data"));
        string folder = Assert.Single(first);
        Assert.Equal("data", Path.GetFileName(folder));
        Assert.StartsWith("HikariHopper-", Path.GetFileName(Path.GetDirectoryName(folder)));
        Assert.Equal("Dragging one item as a copy", bridge.Status);
        // Empty while it's dragged: written only as it's dropped.
        Assert.True(bridge.EntryDragPending);
        Assert.Empty(Directory.GetFileSystemEntries(folder));
        Task<bool> dropped = bridge.FinishEntryDrag();
        Settle(bridge);
        Assert.True(dropped.Result);
        Assert.False(bridge.EntryDragPending);
        Assert.Equal("root", File.ReadAllText(Path.Combine(folder, "root.txt")));
        Assert.Equal("child", File.ReadAllText(Path.Combine(folder, "nested", "child.txt")));
        Assert.Equal("Dropped data", bridge.Status);
        // Written once: a second drop of the same drag has nothing more to write.
        Assert.True(bridge.FinishEntryDrag().Result);

        bridge.SelectAllEntries();
        IReadOnlyList<string> second = bridge.StartEntryDrag(0);
        Assert.Equal(2, second.Count);
        // Explorer copies what was dropped on its own time, and may still be at it.
        Assert.Equal("child", File.ReadAllText(Path.Combine(folder, "nested", "child.txt")));
        Assert.Equal("Dragging 2 items as copies", bridge.Status);

        // One never dropped goes at once.
        string undropped = Path.GetDirectoryName(second[0])!;
        Assert.Single(bridge.StartEntryDrag(RowFor(bridge, "loose.txt")).Take(1));
        Assert.False(Directory.Exists(undropped));
        Directory.Delete(Path.GetDirectoryName(folder)!, recursive: true);
    }

    [AvaloniaFact]
    public void LooseDragUsesTheGameFilesDirectly()
    {
        var bridge = OpenGameWith("a.txt");
        IReadOnlyList<string> paths = bridge.StartEntryDrag(RowFor(bridge, "a.txt"));
        Assert.Equal([Path.Combine(Work, "a.txt")], paths);
        Assert.Equal(1, bridge.SelectionCount);
        Assert.False(bridge.EntryDragPending);
    }

    [AvaloniaFact]
    public void An_archived_drag_stands_in_with_empty_files_and_a_cancelled_drop_writes_nothing()
    {
        string archive = SaveArchive(Path.Combine(Work, "sample.rpf"), ("one.txt", "one"), ("two.txt", "two"));
        var bridge = new ExplorerViewModel();
        bridge.OpenArchive(archive);
        bridge.SelectAllEntries();
        IReadOnlyList<string> paths = bridge.StartEntryDrag(0);
        Assert.Equal(["one.txt", "two.txt"], paths.Select(Path.GetFileName));
        Assert.All(paths, path => Assert.Equal(0, new FileInfo(path).Length));

        // Cancelled as it starts writing: the drop doesn't happen, and says why.
        using var gate = new SemaphoreSlim(0);
        bridge.WorkStarting = _ => Assert.True(gate.Wait(TimeSpan.FromSeconds(10)));
        Task<bool> dropped = bridge.FinishEntryDrag();
        Assert.True(bridge.CancelWork());
        gate.Release(5);
        Settle(bridge);
        Assert.False(dropped.Result);
        Assert.Equal("Cancelled copying 2 items: nothing was dropped", bridge.Status);
    }

    [AvaloniaFact]
    public void A_drag_out_writes_its_files_when_let_go_over_a_target_that_takes_them()
    {
        int writes = 0;
        bool written = true;
        var source = new Infrastructure.ShellFileDrag.CursorDropSource(0, 0, () =>
        {
            writes++;
            return written;
        });
        // Held: the drag goes on, nothing is written.
        source.GiveFeedback(1);
        Assert.Equal(0, source.QueryContinueDrag(0, 1));
        Assert.Equal(0, writes);
        // Let go over nothing that takes it: no drop to write for.
        source.GiveFeedback(0);
        Assert.Equal(0x00040100, source.QueryContinueDrag(0, 0));
        Assert.Equal(0, writes);
        // Let go over a folder: written, then dropped.
        source.GiveFeedback(1);
        Assert.Equal(0x00040100, source.QueryContinueDrag(0, 0));
        Assert.Equal(1, writes);
        // Not written (cancelled, or failed): the drop is called off.
        written = false;
        Assert.Equal(0x00040101, source.QueryContinueDrag(0, 0));
        // Escape cancels before anything is written.
        Assert.Equal(0x00040101, source.QueryContinueDrag(1, 1));
        Assert.Equal(2, writes);
    }

    [AvaloniaFact]
    public async Task OpenArchiveDialogOpensThePickedArchive()
    {
        string archive = SaveArchive(Path.Combine(Work, "picked.rpf"), ("file.txt", "x"));
        var bridge = new ExplorerViewModel();
        Dialogs.OpenFiles.Enqueue([archive]);

        await bridge.OpenArchiveDialog();

        Assert.Equal("picked.rpf", bridge.ArchiveName);
        var request = Assert.Single(Dialogs.Requests);
        Assert.Equal("Open Archive", request.Title);
        Assert.Single(request.Filters![0].Patterns, pattern => pattern == "*.rpf");
    }

    [AvaloniaFact]
    public async Task RpfSourcesSuggestArchiveNames()
    {
        var bridge = new ExplorerViewModel();
        bridge.OpenGame(MakeGame());
        Assert.Equal(new RpfSource("", ""), await bridge.ChooseRpfFolderSource());
        string folder = Directory.CreateDirectory(Path.Combine(Work, "stream")).FullName;
        Dialogs.Folders.Enqueue(folder);
        Assert.Equal(new RpfSource(folder, "stream.rpf"), await bridge.ChooseRpfFolderSource());
        string zip = Path.Combine(Work, "pack.zip");
        Dialogs.OpenFiles.Enqueue([zip]);
        Assert.Equal(new RpfSource(zip, "pack.rpf"), await bridge.ChooseRpfZipSource());
    }

    [AvaloniaFact]
    public void TabsKeepIndependentExplorerState()
    {
        string enhanced = MakeGame("Enhanced", "GTA5_Enhanced.exe");
        Directory.CreateDirectory(Path.Combine(enhanced, "mods"));
        string legacy = MakeGame("Legacy");
        Directory.CreateDirectory(Path.Combine(legacy, "update"));

        var tabs = new ExplorerTabsViewModel();
        ExplorerViewModel first = tabs.ActiveBridge;
        first.OpenGame(enhanced);
        first.Navigate("mods");
        first.SetViewMode("grid");

        tabs.NewTab();
        ExplorerViewModel second = tabs.ActiveBridge;
        second.OpenGame(legacy);
        second.Navigate("update");

        Assert.Equal(2, tabs.Tabs.Count);
        Assert.Equal(1, tabs.ActiveIndex);
        Assert.True(second.TabActive);
        Assert.False(first.TabActive);
        Assert.Equal(legacy, second.GamePath);
        Assert.Equal("update", second.CurrentPath);
        Assert.Equal("list", second.ViewMode);
        Assert.Same(second.EntriesModel, tabs.ActiveEntryModel);

        tabs.ActivateTab(0);

        Assert.Same(first, tabs.ActiveBridge);
        Assert.True(first.TabActive);
        Assert.Equal(enhanced, first.GamePath);
        Assert.Equal("mods", first.CurrentPath);
        Assert.Equal("grid", first.ViewMode);

        tabs.CloseActiveTab();

        Assert.Single(tabs.Tabs);
        Assert.Same(second, tabs.ActiveBridge);
        Assert.True(second.TabActive);
        Assert.Equal("update", second.CurrentPath);
    }

    [AvaloniaFact]
    public void ClosingTheLastTabClearsItsWorkspace()
    {
        var tabs = new ExplorerTabsViewModel();
        MakeGame();
        tabs.ActiveBridge.OpenGame(Work);
        tabs.CloseTab(0);
        Assert.Single(tabs.Tabs);
        Assert.False(tabs.ActiveBridge.HasWorkspace);
    }

    [AvaloniaFact]
    public void ReopenKeepsOnlyTheLastTenClosedWorkspacesInThisSession()
    {
        var tabs = new ExplorerTabsViewModel();
        tabs.ActiveBridge.OpenGame(MakeGame());
        for (int i = 0; i < 11; i++)
        {
            string folder = Directory.CreateDirectory(Path.Combine(Work, $"folder{i}")).FullName;
            tabs.OpenFolderInNewTab(folder, Work);
            tabs.CloseActiveTab();
        }
        tabs.NewTab();
        tabs.CloseActiveTab();
        Assert.False(new ExplorerTabsViewModel().CanReopenClosedTab);
        for (int i = 10; i > 0; i--)
        {
            tabs.ReopenClosedTab();
            Assert.Equal(Path.Combine(Work, $"folder{i}"), tabs.ActiveBridge.FolderPath);
        }
        Assert.False(tabs.CanReopenClosedTab);
        tabs.ReopenClosedTab();
        Assert.Equal(11, tabs.Tabs.Count);
    }

    [AvaloniaFact]
    public void OnlyAConfirmedCloseCanReopenAStandaloneArchive()
    {
        var tabs = new ExplorerTabsViewModel();
        string archive = SaveArchive(Path.Combine(Work, "cars.rpf"), ("data/car.txt", "x"));
        tabs.ActiveBridge.OpenArchive(archive);
        Assert.True(tabs.ActiveBridge.GoToAddress(@"cars.rpf\data"));
        tabs.NewTab();
        tabs.ConfirmClose = (_, _) => { };
        tabs.CloseTab(0);
        Assert.False(tabs.CanReopenClosedTab);
        tabs.ConfirmClose = null;
        tabs.CloseTab(0);
        tabs.ReopenClosedTab();
        Assert.False(tabs.ActiveBridge.HasGame);
        Assert.Equal(@"cars.rpf\data", tabs.ActiveBridge.AddressText);
        Assert.Equal(["car.txt"], ListedNames(tabs.ActiveBridge));
    }

    [AvaloniaFact]
    public void TabCloseUsesIdentityAfterAnotherTabCloses()
    {
        var tabs = new ExplorerTabsViewModel();
        tabs.NewTab();
        tabs.NewTab();
        ExplorerViewModel survivor = tabs.ActiveBridge;
        tabs.CloseTab(1);
        tabs.CloseTab(0);
        Assert.Equal([survivor], tabs.Tabs);
        Assert.Equal(0, tabs.ActiveIndex);
    }

    [AvaloniaFact]
    public void FileKindsUseFiveFuryLabels()
    {
        Assert.Equal("Drawable", RpfProvider.FileKind("model.ydr"));
        Assert.Equal("Texture Dictionary", RpfProvider.FileKind("textures.ytd"));
        Assert.Equal("RPF Package", RpfProvider.FileKind("american_rel.rpf"));
        // What the image and text viewers open is named too, not left a plain file.
        Assert.Equal("DDS Texture", RpfProvider.FileKind("paint.dds"));
        Assert.Equal("PNG Image", RpfProvider.FileKind("photo.png"));
        Assert.Equal("JPEG Image", RpfProvider.FileKind("photo.jpg"));
        Assert.Equal("JPEG Image", RpfProvider.FileKind("photo.JPEG"));
        Assert.Equal("WEBP Image", RpfProvider.FileKind("photo.webp"));
        Assert.Equal("Text Document", RpfProvider.FileKind("settings.ini"));
        Assert.Equal("Vehicle Definitions", RpfProvider.FileKind("vehicles.meta"));
        Assert.Equal("File", RpfProvider.FileKind("unknown.bin"));
    }
}
