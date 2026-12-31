using HikariHopper.Core;
using HikariHopper.Core.Search;
using HikariHopper.Rendering;
using HikariHopper.Textures;
using HikariHopper.ViewModels;
using HikariHopper.Views;

namespace HikariHopper.Tests;

[Collection(ExplorerCollection.Name)]
public sealed class ThirdGameTests : ExplorerTestBase
{
    [Fact]
    public void A_module_can_recognise_an_installation_without_a_fixed_executable()
    {
        File.WriteAllText(Path.Combine(Work, "other.bundle"), "other");
        Assert.Equal("", GameSettings.GameEditionForPath(Work));
        string file = Path.Combine(Work, "Sample-1.bundle");
        File.WriteAllBytes(file, []);
        Assert.Equal("", GameSettings.GameEditionForPath(Work));
        File.WriteAllText(file, "first");
        Assert.Equal("sample", GameSettings.GameEditionForPath(Work));
        File.Move(file, Path.Combine(Work, "Sample-2.bundle"));
        Assert.Equal("sample", RpfProvider.LoadGame(Work).Edition);
        var group = GameCatalog.Launcher(id => id == "sample" ? Work : "", []).Single(g => g.Game.Id == "sample");
        Assert.Equal(Work, Assert.Single(group.Entries).Path);
    }

    [AvaloniaFact]
    public void Opening_a_model_finds_the_dictionary_named_by_its_game()
    {
        MakeGame(executable: "Sample.exe");
        File.WriteAllText(Path.Combine(Work, "house.SHAPE"), "SHAP");
        File.WriteAllText(Path.Combine(Work, "house.swatch"), "SWAT");
        File.WriteAllText(Path.Combine(Work, "other.SWATCH"), "SWAT");
        LoadHook = RpfProvider.LoadGame;
        var bridge = new ExplorerViewModel();
        bridge.OpenGame(Work);
        Settle(bridge);
        ModelFile? opened = null;
        bridge.ModelFileOpened += (_, file) => opened = file;
        bridge.ActivateEntry(Enumerable.Range(0, bridge.EntriesModel.Count).Single(i => bridge.EntriesModel[i].Name == "house.SHAPE"));

        Assert.NotNull(opened);
        Assert.Equal("other.SWATCH", Assert.Single(opened.Nearby).Name);
        Assert.Same(bridge.Provider.Game!.Module!.Models, ModelFormat.Of(opened.Name, opened.Data));
        Assert.Throws<InvalidDataException>(() => ModelFormat.Of("wrong.ydr", opened.Data));
        TextureSet dictionary = YtdSaving.Read(Assert.Single(opened.Dictionaries));
        Assert.Same(bridge.Provider.Game.Module.TextureDictionaries, dictionary.Source.Format);
        bridge.Provider.Close();
    }

    [AvaloniaFact]
    public async Task A_game_with_its_own_archive_extension_can_be_browsed_searched_and_extracted()
    {
        MakeGame(executable: "Sample.exe");
        string path = Path.Combine(Work, "demo.BUNDLE");
        File.WriteAllText(path, "hi");
        var bridge = new ExplorerViewModel();
        LoadHook = RpfProvider.LoadGame;
        bridge.OpenGame(Work);
        Settle(bridge);
        Assert.Equal("sample", bridge.GameEditionId);
        Assert.False(bridge.HasWorld);
        Assert.True(bridge.CanCreateHere);

        var menu = new ExplorerContextMenu { DataContext = bridge };
        menu.Refresh();
        Assert.False(menu.CreateEmptyRpfMenuItem.IsEnabled);
        Assert.False(menu.CreateRpfFromFolderMenuItem.IsEnabled);
        Assert.False(menu.CreateRpfFromZipMenuItem.IsEnabled);
        Assert.False(menu.CreateYtdMenuItem.IsEnabled);
        Assert.False(bridge.CreateEmptyRpf("wrong"));
        Assert.Throws<ArgumentException>(() => EntryOperations.CreateEmptyRpfAt(bridge.Provider.CreationTarget(), "wrong"));
        Assert.Equal(2, Directory.GetFiles(Work).Length);

        EntryRecord bundle = Assert.Single(bridge.Provider.Entries(), entry => entry.Name == "demo.BUNDLE");
        Assert.True(ExplorerViewModel.Opens(bundle));
        string extracted = bridge.Provider.ExtractArchiveContents(bundle, Path.GetDirectoryName(Work)!);
        Assert.Equal("hi", File.ReadAllText(Path.Combine(extracted, "note.txt")));

        SearchIndex index = SearchIndex.ForGame(Work, bridge.Provider.Keys);
        await index.Refresh();
        SearchPattern pattern = SearchPattern.Parse("note", false, null, false, out _)!;
        Assert.Equal("demo.BUNDLE/note.txt", Assert.Single(index.State.Search(pattern, "", 10)).Path);

        Dialogs.OpenFiles.Enqueue([path]);
        await bridge.OpenArchiveDialog();
        Assert.Contains("*.bundle", Assert.Single(Dialogs.Requests).Filters![0].Patterns);
        Assert.Equal("demo.BUNDLE", bridge.ArchiveName);
        Assert.False(bridge.CanCreateHere);
        Assert.Equal("hi"u8.ToArray(), bridge.Provider.ReadEntryBytes(Assert.Single(bridge.Provider.Entries())));
        Assert.Throws<ArgumentException>(() => bridge.Provider.CreationTarget());
        bridge.Provider.Close();
    }
}
