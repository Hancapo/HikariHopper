using HikariHopper.ViewModels;
using HikariHopper.Tests.Textures;

namespace HikariHopper.Tests;

[Collection(ExplorerCollection.Name)]
public sealed class RecentFileTests : ExplorerTestBase
{
    [AvaloniaFact]
    public void OnlyTheLastTenDistinctFilesSurviveAndMissingFilesDoNotOpenTheSelection()
    {
        var tabs = new ExplorerTabsViewModel();
        for (int i = 0; i < 11; i++)
            Write(Path.Combine(Work, $"file{i}.txt"), "data");
        var tab = tabs.ActiveBridge;
        tab.OpenGame(MakeGame());
        for (int i = 0; i < 11; i++)
            tab.ActivateEntry(RowFor(tab, $"file{i}.txt"));
        tab.ActivateEntry(RowFor(tab, "file1.txt"));
        var recent = RecentFile.Read().ToList();
        Assert.Equal(10, recent.Count);
        Assert.Equal("file1.txt", recent[0].Name);
        Assert.Equal("file10.txt", recent[1].Name);
        Assert.Equal("file2.txt", recent[^1].Name);
        File.Delete(recent[1].Address);
        Func<TextFile?> opened = TextsOpened(tabs);
        tabs.OpenRecentFile(recent[1]);
        Assert.Null(opened());
        Assert.Contains(recent[1].Name, tabs.ActiveBridge.Status);
        Assert.Equal("file1.txt", tabs.ActiveBridge.FileName);
        Assert.Equal(recent, RecentFile.Read());
        RecentFile.Clear();
        Assert.Empty(RecentFile.Read());
        Assert.True(File.Exists(recent[0].Address));
        Assert.Single(tabs.RecentGames);
    }

    [AvaloniaFact]
    public void ANewSessionReopensANestedFileWithItsGameAndWorkspace()
    {
        string game = MakeGame("legacy");
        string folder = Path.Combine(Work, "project");
        SaveArchive(Path.Combine(folder, "outer.rpf"), ("packs/inner.rpf", Archive("inner.rpf", ("data/readme.txt", "inner"))));
        Write(Path.Combine(folder, "readme.txt"), "loose");
        var source = new ExplorerViewModel();
        source.OpenGame(game);
        Assert.True(source.OpenFolder(folder));
        source.ActivateEntry(RowFor(source, "readme.txt"));
        const string parent = @"outer.rpf\packs\inner.rpf\data";
        Assert.True(source.GoToAddress(parent));
        source.ActivateEntry(RowFor(source, "readme.txt"));
        source.CloseWorkspace();
        Assert.Equal([parent, "project"], RecentFile.Read().Select(file => file.Parent));

        var tabs = new ExplorerTabsViewModel();
        Func<TextFile?> opened = TextsOpened(tabs);
        tabs.OpenRecentFile(RecentFile.Read().First());
        Settle(tabs);
        Assert.Equal(game, tabs.ActiveBridge.GamePath);
        Assert.Equal(folder, tabs.ActiveBridge.FolderPath);
        Assert.Equal(parent, tabs.ActiveBridge.AddressText);
        Assert.Equal("readme.txt", tabs.ActiveBridge.FileName);
        Assert.NotNull(opened()?.SaveTarget);
        // The folder, and the file in a tab that the next one takes.
        tabs.OpenRecentFile(RecentFile.Read().Last());
        Assert.Equal(2, tabs.Tabs.Count);
        Assert.Equal("loose", opened()?.Document.Text);
        Assert.Equal("project", RecentFile.Read().First().Parent);
    }

    [AvaloniaFact]
    public void SwitchingInstallationsKeepsTheOriginalTabAndBothCopiesOfAFile()
    {
        string legacy = MakeGame("legacy"), enhanced = MakeGame("enhanced", "GTA5_Enhanced.exe");
        var tabs = new ExplorerTabsViewModel();
        foreach (string root in new[] { legacy, enhanced })
        {
            Write(Path.Combine(root, "handling.meta"), "<Item />");
            tabs.TabToOpenIn().OpenGame(root);
            tabs.ActiveBridge.ActivateEntry(RowFor(tabs.ActiveBridge, "handling.meta"));
        }
        Assert.Equal(["enhanced", "legacy"], RecentFile.Read().Select(file => file.Edition));
        tabs.OpenRecentFile(RecentFile.Read().Last());
        Settle(tabs);
        Assert.Equal([legacy, legacy, enhanced], tabs.Tabs.Select(tab => tab.GamePath));
        Assert.Equal("handling.meta", tabs.ActiveBridge.FileName);
        Assert.Equal(["legacy", "enhanced"], RecentFile.Read().Select(file => file.Edition));
    }

    [AvaloniaFact]
    public void AStandaloneArchiveReopensWithoutAGame()
    {
        var tabs = new ExplorerTabsViewModel();
        var tab = tabs.ActiveBridge;
        tab.OpenArchive(SaveArchive(Path.Combine(Work, "solo.rpf"), ("entry.txt", "data")));
        tab.ActivateEntry(RowFor(tab, "entry.txt"));
        tabs.CloseActiveTab();
        tab.CloseWorkspace();
        Func<TextFile?> opened = TextsOpened(tabs);
        tabs.OpenRecentFile(Assert.Single(RecentFile.Read()));
        Assert.Equal("entry.txt", opened()?.Document.Name);
        Assert.False(tab.HasGame);
        Assert.Equal("solo.rpf", tab.AddressText);
    }

    [AvaloniaFact]
    public void OnlyReadableTextureDictionariesEnterHistory()
    {
        var tab = new ExplorerViewModel();
        Write(Path.Combine(Work, "bad.ytd"), "invalid");
        File.WriteAllBytes(Path.Combine(Work, "car.ytd"), TextureTestKit.Bytes(TextureTestKit.Dictionary("paint")));
        tab.OpenGame(MakeGame());
        tab.ActivateEntry(RowFor(tab, "bad.ytd"));
        TextureTestKit.Settle(tab.TextureViewer);
        Assert.Empty(RecentFile.Read());
        tab.ActivateEntry(RowFor(tab, "car.ytd"));
        TextureTestKit.Settle(tab.TextureViewer);
        Assert.Equal("car.ytd", Assert.Single(RecentFile.Read()).Name);
        tab.TextureViewer.Shutdown();
    }
}
