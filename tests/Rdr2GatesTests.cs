using HikariHopper.Core;
using HikariHopper.ViewModels;
using RedFury.Resources;
using RedFury.Rpf;
using Hash32 = CommonFury.Hashing.Hash32;
using HikariHopper.Games.Rdr2;
using Avalonia.Headless.XUnit;

namespace HikariHopper.Tests;

/// <summary>Red Dead Redemption 2's archives in the explorer: read and changed through RedFury.</summary>
[Collection(ExplorerCollection.Name)]
public sealed class Rdr2GatesTests : ExplorerTestBase
{
    // An RPF8 holding a drawable, a collision and a binary file, opened on its own in a tab.
    private ExplorerViewModel OpenRpf8()
    {
        var archive = new RpfBuilder();
        archive.Files.Add(RpfFile.FromBytes(new Hash32(0x12345678), "hello"u8));
        archive.Files.Add(RpfFile.FromResource(new Hash32(0x00C0FFEE), new Rsc8Resource(new Rsc8Header(0xA2, 0, 255, 0, 0x1A, 0x12), new byte[32]), 2));
        archive.Files.Add(RpfFile.FromResource(new Hash32(0x00B0B0B0), new Rsc8Resource(new Rsc8Header(0xA2, 0, 255, 0, 0x1A, 0x12), new byte[32]), 6));
        string path = Path.Combine(Work, "x.rpf");
        File.WriteAllBytes(path, archive.Write());
        var tab = new ExplorerViewModel();
        tab.OpenArchive(path);
        Assert.True(tab.Provider.InArchive);
        return tab;
    }

    private static int RowOf(ExplorerViewModel tab, string name) =>
        tab.EntriesModel.Select((item, row) => (item, row)).First(pair => pair.item.Record.Name == name).row;

    [AvaloniaFact]
    public async Task An_RDR2_archive_takes_pastes_renames_and_deletions_and_shows_their_names_again()
    {
        ExplorerViewModel tab = OpenRpf8();
        Assert.True(tab.Provider.ArchiveWritable);
        Assert.True(tab.CanCreateHere);
        string outside = Directory.CreateDirectory(Path.Combine(Trash, "outside")).FullName;
        Directory.CreateDirectory(Path.Combine(outside, "pack", "deep"));
        File.WriteAllText(Path.Combine(outside, "pack", "deep", "b.txt"), "b");
        File.WriteAllText(Path.Combine(outside, "readme.txt"), "readme");
        Clipboard.Files.AddRange([Path.Combine(outside, "pack"), Path.Combine(outside, "readme.txt")]);
        Assert.True(tab.CanPaste);

        Assert.True(await tab.Paste());
        Settle(tab);
        Assert.Contains("pack", Names(tab));
        Assert.Contains("readme.txt", Names(tab));
        // A file the archive had under its hash only takes a name, and keeps its bytes.
        tab.SelectEntry(RowOf(tab, "0x12345678"));
        Assert.True(tab.CanRenameSelection);
        Assert.True(tab.RenameSelected("hello.txt"));
        Settle(tab);
        tab.SelectEntry(RowOf(tab, "0x00B0B0B0.ybn"));
        Assert.True(tab.SelectionDeletable);
        Assert.True(tab.DeleteSelectedFiles());
        Settle(tab);

        // Read again in another tab, the names written are the ones shown.
        var again = new ExplorerViewModel();
        again.OpenArchive(Path.Combine(Work, "x.rpf"));
        Assert.Equal(["0x00C0FFEE.ydr", "hello.txt", "pack", "readme.txt"], Names(again).Order());
        Assert.Equal("hello"u8.ToArray(), again.Provider.ReadEntryBytes(again.Provider.Entries().First(entry => entry.Name == "hello.txt")));
        Assert.Equal("readme"u8.ToArray(), again.Provider.ReadEntryBytes(again.Provider.Entries().First(entry => entry.Name == "readme.txt")));
        Assert.True(again.GoToAddress(Path.Combine(Work, "x.rpf", "pack", "deep")));
        Assert.Equal("b"u8.ToArray(), again.Provider.ReadEntryBytes(again.EntriesModel.First(item => item.Record.Name == "b.txt").Record));
    }

    private static List<string> Names(ExplorerViewModel tab) => [.. tab.EntriesModel.Select(item => item.Record.Name)];

    [Fact]
    public void Its_drawables_and_collisions_open_in_the_3D_viewer()
    {
        ExplorerViewModel tab = OpenRpf8();
        var opened = new List<ModelFile>();
        tab.ModelFileOpened += (_, file) => opened.Add(file);
        foreach (string name in new[] { "0x00C0FFEE.ydr", "0x00B0B0B0.ybn" })
        {
            int row = RowOf(tab, name);
            tab.SelectEntry(row);
            Assert.True(tab.CanOpenSelection);
            tab.ActivateEntry(row);
        }
        Assert.Equal(["0x00C0FFEE.ydr", "0x00B0B0B0.ybn"], opened.Select(file => file.Name));
    }

    [Fact]
    public void A_loose_RDR2_resource_shows_its_format_and_version()
    {
        string root = Directory.CreateDirectory(Path.Combine(Work, "Red Dead Redemption 2")).FullName;
        File.WriteAllBytes(Path.Combine(root, "RDR2.exe"), []);
        byte[] file = new Rsc8Resource(new Rsc8Header(0xA2, 0, 255, 0, 0x1A, 0x12), new byte[32]).Write();
        File.WriteAllBytes(Path.Combine(root, "bench.ydr"), file);
        var provider = new RpfProvider();
        provider.ApplyLoadedGame(new LoadedGame(root, Rdr2Game.Edition, Rdr2Keys.Bundled));
        EntryRecord bench = provider.Entries().First(entry => entry.Name == "bench.ydr");
        PropertySection resource = provider.DescribeEntry(bench).Sections.First(section => section.Heading == "RESOURCE");
        Assert.Contains(("Format", "RSC8 · version 162"), resource.Rows);
        Assert.Contains(("Game", "RDR2"), resource.Rows);
    }

    [Avalonia.Headless.XUnit.AvaloniaFact]
    public void A_text_file_from_the_installed_games_archives_opens_with_its_archive_to_save_to()
    {
        string game = TestGames.Rdr2();
        ExplorerViewModel.GameLoader = path => RpfProvider.LoadGame(path);
        var tab = new ExplorerViewModel();
        TextFile? opened = null;
        tab.TextFileOpened += (_, file) => opened = file;
        tab.OpenGame(game);
        tab.GoToAddress("common_0.rpf/data");
        Assert.True(tab.Provider.InArchive);
        EntryItem text = tab.EntriesModel.First(item => !item.Record.IsDirectory && TextDocument.IsTextName(item.Record.Name)
            && item.Record.Size is > 0 and < 200_000);
        tab.ActivateEntry(tab.EntriesModel.IndexOf(text));
        Settle(tab);
        Assert.NotNull(opened);
        Assert.NotNull(opened.SaveTarget);
    }

    [Avalonia.Headless.XUnit.AvaloniaFact]
    public void A_texture_dictionary_from_the_installed_games_archives_opens_with_its_archive_to_save_to()
    {
        string game = TestGames.Rdr2();
        ExplorerViewModel.GameLoader = path => RpfProvider.LoadGame(path);
        var tab = new ExplorerViewModel();
        tab.OpenGame(game);
        tab.GoToAddress("textures_0.rpf");
        Assert.True(tab.Provider.InArchive);
        EntryItem dictionary = tab.EntriesModel.First(item => !item.Record.IsDirectory && item.Record.Name.EndsWith(".ytd", StringComparison.OrdinalIgnoreCase));
        tab.ActivateEntry(tab.EntriesModel.IndexOf(dictionary));
        var clock = System.Diagnostics.Stopwatch.StartNew();
        while ((tab.TextureViewer.Loading || tab.TextureViewer.TextureCount == 0) && clock.ElapsedMilliseconds < 15_000)
            TestWait.Pump(20);
        Assert.DoesNotContain("Could not", tab.Status);
        Assert.Equal(dictionary.Record.Name, tab.TextureViewer.SourceName);
        Assert.True(tab.TextureViewer.TextureCount > 0);
        Assert.True(tab.TextureViewer.CanSave);
        Assert.True(tab.TextureViewer.CanSaveAs);
    }
}
