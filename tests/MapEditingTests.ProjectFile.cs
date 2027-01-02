using System.Text;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.VisualTree;
using Hikari;
using FiveFury;
using HikariHopper.Core;
using HikariHopper.Games.Gta5;
using HikariHopper.Views;
using Xunit;

namespace HikariHopper.Tests;

// A project's own file.
public sealed partial class MapEditingTests
{
    [Fact]
    public void A_projects_own_file_keeps_what_it_doesnt_know_and_isnt_read_when_it_cant_be()
    {
        string folder = Directory.CreateTempSubdirectory("hikari-project-").FullName, file = Path.Combine(folder, "mod.hhproj");
        ProjectSettings Of(string text)
        {
            File.WriteAllText(file, text);
            return ProjectSettings.Read(file);
        }
        try
        {
            ProjectSettings read = Of("""{ "version": 1, "name": "Club", "game": "gta5-legacy", "export": { "as": "fivem" }, "outside": ["../shared/a.ytd", 3], "replaces": { "x.ymap": "area" }, }""");
            Assert.Equal(("Club", "gta5-legacy", null), (read.Name, read.Game, read.Level));
            Assert.Equal(["../shared/a.ytd"], read.Outside);
            Assert.Equal("area", read.Replaces["X.ymap"]);
            string written = Encoding.UTF8.GetString((read with { Name = "Añejo", Outside = [], Level = "mpheist" }).Write());
            Assert.Contains("\"as\": \"fivem\"", written);
            Assert.Contains("\"name\": \"Añejo\"", written);
            Assert.DoesNotContain("outside", written);
            Assert.Equal("mpheist", Of(written).Level);
            Assert.True(read.Same(Of(Encoding.UTF8.GetString(read.Write()))));

            Assert.Contains("later version", Assert.Throws<InvalidDataException>(() => Of("""{ "version": 2 }""")).Message);
            foreach (string broken in (string[])["<<<<<<< HEAD", "[]", "", """{ "name": "a", "name": "b" }"""])
                Assert.Throws<InvalidDataException>(() => Of(broken));

            GameEditionInfo legacy = GameCatalog.Edition(Gta5Game.Legacy)!, enhanced = GameCatalog.Edition(Gta5Game.Enhanced)!;
            // A project opens in either edition of its game.
            Assert.Equal(("gta5-legacy", true, true, true), (ProjectSettings.KeyOf(legacy), ProjectSettings.IsFor("gta5-legacy", legacy), ProjectSettings.IsFor("gta5-legacy", enhanced), ProjectSettings.IsFor(null, enhanced)));
            Assert.Equal((false, false), (ProjectSettings.IsFor("rdr2", enhanced), ProjectSettings.IsFor("chess", legacy)));
            Assert.Equal(("mod", "mod/stream"), (Project.NameOf(@"C:\mods\mod"), Project.NameOf(@"C:\mods\mod\stream")));
            Assert.Equal(("GTA V Legacy", "chess"), (ProjectSettings.NameOf("gta5-legacy"), ProjectSettings.NameOf("chess")));
        }
        finally
        {
            Directory.Delete(folder, recursive: true);
        }
    }

    [AvaloniaFact]
    public void A_project_has_files_from_elsewhere_and_its_settings_and_only_opens_in_its_game()
    {
        var (window, tab, world) = Open(root => GameWorldOf(root, GameTarget.Legacy));
        MapEdits maps = tab.Maps!;
        string here = ProjectSettings.KeyOf(maps.Edition), other = here == "gta5-legacy" ? "gta5-enhanced" : "gta5-legacy";
        string mod = Directory.CreateDirectory(Path.Combine(tab.Provider.GamePath, "..", "pier")).FullName, shared = Path.Combine(mod, "..", "shared");
        FileOf(mod, "pier.ymap", MapOf(1));
        string signs = Path.GetFullPath(FileOf(shared, "signs.ytd")), extra = Path.GetFullPath(FileOf(shared, "extra.ymap", MapOf(2)));
        string own = Path.Combine(mod, "pier.hhproj");
        Assert.True(Finished(world.OpenProject(mod)));
        TestWait.Until(() => maps.Maps.Count == 1, "its map");
        // A folder opened is a project from then on, for the game it's open in.
        Assert.Equal((true, here), (maps.Project!.HasSettings, ProjectSettings.Read(own).Game));

        // Files from elsewhere are named in its own file; a map among them opens.
        Dialogs.OpenFiles.Enqueue([signs, extra, Path.Combine(mod, "pier.ymap")]);
        Finished(world.AddProjectFiles().ContinueWith(_ => true));
        TestWait.Until(() => maps.Maps.Count == 2, "the map from elsewhere");
        Assert.Equal(["pier", "Map Data 2", "pier", "extra", "Texture Dictionaries 1", "signs.ytd"], Read(world));
        Assert.True(maps.Project!.IsOutside(extra));
        ProjectSettings kept = ProjectSettings.Read(own);
        Assert.Equal((here, null), (kept.Game, kept.Name));
        Assert.Equal(["../shared/signs.ytd", "../shared/extra.ymap"], kept.Outside);
        // New maps still go in the folder.
        Assert.Equal(mod, maps.Project.MapsFolder);

        // One of the game's saved under another name is still the game's when it's opened again.
        EditedMap area = world.OpenGameMap(Number("area"))!;
        maps.Move(area.Objects[0], At(3, 3, 0));
        Task<bool> saved = HikariHopper.ViewModels.MapSaving.Save(maps, [(area, Path.Combine(mod, "area_v2.ymap"))]);
        Assert.True(Finished(saved));
        Assert.Equal("area", ProjectSettings.Read(own).Replaces["area_v2.ymap"]);
        Finished(world.CloseProject().ContinueWith(_ => true));
        Assert.True(Finished(world.OpenProject(mod)));
        TestWait.Until(() => maps.Maps.Count == 3, "all of them again");
        Assert.Equal(Number("area"), maps.Maps.Single(map => map.Name == "area").Game);

        // Its settings: a name, and a file taken out, which stays where it is.
        Task editing = world.EditProject();
        ProjectSettingsDialog sheet = Sheet();
        Assert.Equal((here, false), (sheet.GameCombo.CurrentValue, sheet.GameNote.IsVisible));
        sheet.NameField.Text = "Del Perro Pier";
        sheet.Remove("../shared/extra.ymap");
        sheet.SaveButton.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
        TestWait.Until(() => editing.IsCompleted, "the settings saved");
        Assert.Equal(("Del Perro Pier", 2, true), (maps.Project!.Name, maps.Maps.Count, File.Exists(extra)));

        // A file that's gone says so; one on another computer isn't looked for.
        File.Delete(signs);
        File.WriteAllBytes(own, (ProjectSettings.Read(own) with { Outside = ["../shared/signs.ytd", @"\\elsewhere\share\bait.ymap"] }).Write());
        FileOf(mod, "nudge.txt");
        TestWait.Until(() => maps.Project.Problems.Count == 2, "what's wrong with them");
        Assert.Equal(["it's on another computer than the project", "it isn't there"], maps.Project.Problems.OrderBy(pair => pair.Key, StringComparer.Ordinal).Select(pair => pair.Value).Order().Reverse());

        // For the other edition it stays open; one for another game isn't opened.
        editing = world.EditProject();
        sheet = Sheet();
        sheet.GameCombo.SelectedIndex = ((IEnumerable<FlatComboOption>)sheet.GameCombo.ItemsSource!).ToList().FindIndex(option => other.Equals(option.Value));
        sheet.SaveButton.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
        TestWait.Until(() => editing.IsCompleted, "the edition saved");
        Assert.Equal((other, other), (maps.Project?.Settings.Game, ProjectSettings.Read(own).Game));
        Finished(world.CloseProject().ContinueWith(_ => true));
        Assert.Empty(maps.Maps);
        File.WriteAllBytes(own, (ProjectSettings.Read(own) with { Game = "rdr2" }).Write());
        Assert.False(Finished(world.OpenProject(mod)));
        Assert.Equal($"Del Perro Pier is for {ProjectSettings.NameOf("rdr2")}: open it there", maps.Note);

        // One damaged isn't opened, nor written over.
        File.WriteAllText(own, "<<<<<<< HEAD");
        Assert.False(Finished(world.OpenProject(mod)));
        Assert.StartsWith("Couldn't open pier: pier.hhproj can't be read: it's damaged", maps.Note);
        Assert.Equal("<<<<<<< HEAD", File.ReadAllText(own));
        window.Close();

        ProjectSettingsDialog Sheet()
        {
            ProjectSettingsDialog? found = null;
            TestWait.Until(() => (found = window.OwnedWindows.Prepend(window).SelectMany(each => each.GetVisualDescendants()).OfType<ProjectSettingsDialog>().LastOrDefault(each => each.IsOpen)) is not null, "the settings");
            return found!;
        }
    }

    [AvaloniaFact]
    public void A_project_for_the_other_edition_opens_and_its_maps_stay_for_it()
    {
        var (window, tab, world) = Open(root => GameWorldOf(root, GameTarget.Legacy));
        MapEdits maps = tab.Maps!;
        GameTarget here = Gta5Game.TargetOf(maps.Edition.Id), other = here == GameTarget.Legacy ? GameTarget.Enhanced : GameTarget.Legacy;
        string otherKey = ProjectSettings.KeyOf(GameCatalog.Edition(Gta5Game.EditionOf(other))!);
        string mod = Directory.CreateDirectory(Path.Combine(tab.Provider.GamePath, "..", "other")).FullName, own = Path.Combine(mod, "other.hhproj");
        FileOf(mod, "signs.ytd", new FiveFury.Ytd.Ytd(other).Write());
        string MadeFor(string name, GameTarget target) => FileOf(mod, name, FiveFury.Ymap.Ymap.Read(MapOf(1, 2)).Write(target));
        string pier = MadeFor("pier.ymap", other), old = MadeFor("old.ymap", here);
        GameTarget? EditionOf(string file) => FiveFury.Ymap.Ymap.Read(File.ReadAllBytes(file)).SourceTarget;
        bool Save(EditedMap map, string file) => Finished(HikariHopper.ViewModels.MapSaving.Save(maps, [(map, file)]));

        // It says it's for the edition it was opened in first: its textures say otherwise.
        FileOf(mod, "other.hhproj", new ProjectSettings { Game = ProjectSettings.KeyOf(maps.Edition) }.Write());
        Assert.True(Finished(world.OpenProject(mod)));
        TestWait.Until(() => maps.Maps.Count == 2, "its maps");
        Assert.Equal((otherKey, Gta5Game.EditionOf(other)), (maps.Project!.Settings.Game, maps.Project.EditionIn(maps.Edition).Id));

        // Each map stays for the edition it was for.
        foreach ((string file, GameTarget target) in new[] { (pier, other), (old, here) })
        {
            EditedMap map = maps.Maps.Single(each => each.File == file);
            maps.Move(map.Objects[0], At(5, 5, 0));
            Assert.True(Save(map, file));
            Assert.Equal(target, EditionOf(file));
        }
        // A new one, and a copy of the game's, are for the project's, however many times they're saved.
        EditedMap made = maps.New("made"), area = world.OpenGameMap(Number("area"))!;
        Put(maps, made, Bench, At(1, 0, 0));
        for (int times = 0; times < 2; times++)
            foreach (EditedMap map in new[] { made, area })
            {
                maps.Move(map.Objects[0], At(3 + times, 3, 0));
                string file = Path.Combine(mod, map.Name + ".ymap");
                Assert.True(Save(map, file));
                Assert.Equal(other, EditionOf(file));
            }
        // Outside the project they're for the game open.
        string outside = Path.GetFullPath(Path.Combine(mod, "..", "outside.ymap"));
        Assert.True(Save(made, outside));
        Assert.Equal(here, EditionOf(outside));

        // With some for each it's for the one it says.
        FileOf(mod, "more.ytd", new FiveFury.Ytd.Ytd(here).Write());
        TestWait.Until(() => maps.Project!.FilesEdition is null, "the folder read again");
        window.Close();
    }

    [AvaloniaFact]
    public void A_project_is_opened_by_its_own_file_or_by_any_folder()
    {
        var (window, tab, world) = Open(root => GameWorldOf(root, GameTarget.Legacy));
        MapEdits maps = tab.Maps!;
        string mod = Directory.CreateDirectory(Path.Combine(tab.Provider.GamePath, "..", "quay")).FullName;
        string named = FileOf(mod, "named.hhproj", new ProjectSettings { Name = "The quay" }.Write());
        FileOf(mod, "quay.hhproj", new ProjectSettings { Name = "Quay" }.Write());

        // By its file, that one's settings, of several there; they're still its after it's read again, and what's saved goes in it.
        Dialogs.OpenFiles.Enqueue([named]);
        Finished(world.PickProject(folder: false).ContinueWith(_ => true));
        Assert.Equal(("The quay", mod), (maps.Project?.Name, maps.Project!.Folder));
        FileOf(mod, "note.txt");
        TestWait.Until(() => maps.Project.Files.Count == 1, "the file that came");
        Assert.Equal("The quay", maps.Project.Name);
        // By its folder, it's the one open.
        Project open = maps.Project;
        Assert.True(Finished(world.OpenProject(mod)));
        Assert.Same(open, maps.Project);
        Assert.True(Finished(world.OpenProject(Path.Combine(mod, "quay.hhproj"))));
        Assert.Equal("Quay", maps.Project.Name);

        // Any folder is one from then on, with nothing else of it changed.
        string plain = Directory.CreateDirectory(Path.Combine(mod, "..", "plain")).FullName;
        FileOf(plain, "sign.ytd");
        Dialogs.Folders.Enqueue(plain);
        Finished(world.PickProject(folder: true).ContinueWith(_ => true));
        Assert.Equal(("plain", true), (maps.Project.Name, maps.Project.HasSettings));
        Assert.Equal(["plain.hhproj", "sign.ytd"], Directory.EnumerateFiles(plain).Select(file => Path.GetFileName(file)!).Order());
        // As is one there already that a new one is made in.
        string taken = Directory.CreateDirectory(Path.Combine(mod, "..", "taken")).FullName;
        FileOf(taken, "sign.ytd");
        Assert.True(Finished(world.MakeProject(taken)));
        Assert.Equal((taken, 1, true), (maps.Project.Folder, maps.Project.Files.Count, File.Exists(Path.Combine(taken, "taken.hhproj"))));
        // One whose file can't be made is open all the same, and it's said.
        string shut = Directory.CreateDirectory(Path.Combine(mod, "..", "shut")).FullName;
        Directory.CreateDirectory(Path.Combine(shut, "shut.hhproj"));
        Assert.True(Finished(world.OpenProject(shut)));
        TestWait.Until(() => maps.Note?.StartsWith("Couldn't make shut.hhproj") == true, "why it has none");
        Assert.Equal((shut, false), (maps.Project.Folder, maps.Project.HasSettings));
        Finished(world.CloseProject().ContinueWith(_ => true));
        window.Close();
    }

    [AvaloniaFact]
    public void The_projects_row_has_a_menu_of_its_own()
    {
        var (window, tab, world) = Open(root => GameWorldOf(root, GameTarget.Legacy));
        MapEdits maps = tab.Maps!;
        string mod = Directory.CreateDirectory(Path.Combine(tab.Provider.GamePath, "..", "dock")).FullName;
        FileOf(mod, "dock.ymap", MapOf(1, 2));
        FileOf(mod, "signs.ytd");
        string stray = Path.GetFullPath(FileOf(Path.Combine(mod, "..", "loose"), "stray.ymap", MapOf(3)));
        Assert.True(Finished(world.OpenProject(mod)));
        TestWait.Until(() => maps.Maps.Count == 1, "its map");
        EditedMap own = maps.Maps[0], other = world.OpenMapFile(stray)!;
        Hikari.MenuRowItem[] Rows(Project? of)
        {
            world.MapsPanel.OpenMenu(new RootLine(of), new Avalonia.Point(20, 20));
            Hikari.MenuRowItem[] rows = [];
            TestWait.Until(() => (rows = [.. world.Menu!.GetVisualDescendants().OfType<Hikari.MenuRowItem>()]).Length > 0, "the menu's rows");
            return rows;
        }
        Hikari.MenuRowItem Row(Project? of, string text) => Rows(of).Single(row => row.Text == text);

        Assert.Equal(["Go to it", "Hide maps", "New file", "Add files…", "Save all", "Save to folder…", "Show in Explorer", "Copy path", "Collapse all", "Project settings…", "Convert to Enhanced…", "Close project"],
            Rows(maps.Project).Select(row => row.Text));
        // Its maps hidden and shown together, and not the others; and the other way round.
        Row(maps.Project, "Hide maps").Trigger();
        Assert.Equal((true, false), (own.Hidden, other.Hidden));
        Row(maps.Project, "Show maps").Trigger();
        Row(null, "Hide maps").Trigger();
        Assert.Equal((false, true), (own.Hidden, other.Hidden));
        // Folded, only the headings are left.
        world.MapsPanel.Click(world.MapsPanel.Lines.First(line => line.Map == own), chevron: true, twice: false);
        Row(maps.Project, "Collapse all").Trigger();
        Assert.Equal(["dock", "Map Data 1", "Texture Dictionaries 1", "Outside", "stray"], Read(world));
        Row(null, "Close all").Trigger();
        TestWait.Until(() => maps.Maps.Count == 1, "the other closed");
        Row(maps.Project, "Close project").Trigger();
        TestWait.Until(() => maps.Project is null, "the project closed");
        window.Close();
    }

    [AvaloniaFact]
    public void The_model_of_an_object_in_a_map_opens_from_the_panel()
    {
        var (window, tab, world) = Open(root => GameWorldOf(root, GameTarget.Legacy));
        MapEdits maps = tab.Maps!;
        string mod = Directory.CreateDirectory(Path.Combine(tab.Provider.GamePath, "..", "jetty")).FullName;
        FileOf(mod, "jetty.ymap", MapOf(1, 2));
        string bench = FileOf(mod, "bench.ydr", TestDrawables.Triangle());
        ((Wall)tab.WorldIndex!).Files[Bench.Asset.Hash] = new WorldFile(bench, new FileInfo(bench).Length) { Loose = true };
        Assert.True(Finished(world.OpenProject(mod)));
        TestWait.Until(() => maps.Maps.Count == 1, "its map");
        PlacedObject[] objects = [.. maps.Maps[0].Objects];
        Hikari.MenuRowItem[] Rows(PlacedObject of)
        {
            world.MapsPanel.OpenMenu(new MapLine(of.Map!, of), new Avalonia.Point(20, 20));
            Hikari.MenuRowItem[] rows = [];
            TestWait.Until(() => (rows = [.. world.Menu!.GetVisualDescendants().OfType<Hikari.MenuRowItem>()]).Length > 0, "the menu's rows");
            return rows;
        }

        // Several have no one model.
        world.MapsPanel.Show(objects);
        Assert.Equal(["Go to them", "Duplicate", "Delete", "Copy names"], Rows(objects[0]).Select(row => row.Text));
        world.MapsPanel.Show([objects[0]]);
        Hikari.MenuRowItem[] one = Rows(objects[0]);
        Assert.Equal(["Open model", "Go to it", "Duplicate", "Delete", "Copy", "Show model in Explorer"], one.Select(row => row.Text));
        one[0].Trigger();
        TestWait.Until(() => session.Tabs.Tabs.Count == 2, "the model's tab");
        Assert.Equal((Path.GetFullPath(bench), true), (Path.GetFullPath(session.Tabs.ActiveBridge.FilePath), session.Tabs.ActiveBridge.IsModelTab));
        // One with no model to be found says so.
        session.Tabs.ActivateTab(0);
        ((Wall)tab.WorldIndex!).Files.Clear();
        TestWait.Pump(50);
        Assert.False(Rows(objects[0])[0].IsEnabled);
        window.Close();
    }

    private static bool Finished(Task<bool> task)
    {
        TestWait.Until(() => task.IsCompleted, "it done");
        return task.Result;
    }
}
