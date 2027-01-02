using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.VisualTree;
using FiveFury;
using HikariHopper.Core;
using HikariHopper.Games.Gta5.World;
using HikariHopper.Rendering.World;
using HikariHopper.ViewModels;
using HikariHopper.Views;
using Xunit;

namespace HikariHopper.Tests;

// A mod's folder open as a project.
public sealed partial class MapEditingTests
{
    // A map's file with a bench in it for each X.
    private static byte[] MapOf(params float[] across)
    {
        MapEdits edits = Edits();
        EditedMap map = edits.New("made");
        foreach (float x in across)
            Put(edits, map, Bench, At(x, 0, 0));
        return new GtaMapFormat(GameTarget.Legacy).Write(map);
    }

    private static string FileOf(string folder, string name, byte[]? data = null)
    {
        string file = Path.Combine(folder, name);
        Directory.CreateDirectory(Path.GetDirectoryName(file)!);
        File.WriteAllBytes(file, data ?? "x"u8.ToArray());
        return file;
    }

    // The lines as they read: a heading's name and count, but the project's own; a map's or a file's name.
    private static string[] Read(WorldView world) => [.. world.MapsPanel.Shown.Select(line => line switch
    {
        RootLine root => root.Project?.Name ?? "Outside",
        KindLine kind => $"{MapsPanel.NameOf(kind.Kind)} {world.MapsPanel.CountOf(line)}",
        ContentLine content => $" {MapsPanel.NameOf(content.Content)} {world.MapsPanel.CountOf(line)}",
        MapLine { Object: { } placed } => $"  {placed.Item.Name}",
        MapLine map => map.Map.Name,
        FileLine file => $"{file.File.Name}.{file.File.Extension}",
        _ => "?",
    })];

    [AvaloniaFact]
    public void A_mods_folder_opens_as_a_project_with_its_maps_in_the_world()
    {
        var (window, tab, world) = Open(root => GameWorldOf(root, GameTarget.Legacy));
        MapEdits maps = tab.Maps!;
        WorldToolSettings.Maps = true;
        TestWait.Pump(50);
        string mod = Directory.CreateDirectory(Path.Combine(tab.Provider.GamePath, "..", "beach_club")).FullName, stream = Path.Combine(mod, "stream");
        string club = FileOf(mod, @"stream\club.ymap", MapOf(1, 2)), broken = FileOf(mod, @"stream\broken.ymap");
        FileOf(mod, @"stream\club.ytyp", Types());
        FileOf(mod, @"stream\bar.ydr");
        FileOf(mod, @"stream\signs.ytd");
        FileOf(mod, @".git\config.ymap");
        string manifest = FileOf(mod, "fxmanifest.lua", "fx_version 'cerulean'"u8.ToArray());

        // With nothing open and none before, the panel is empty and the menu opens one; a map made before stays, and is saved into the project.
        Assert.True(world.MapsPanel.Invites);
        Assert.Empty(world.MapsPanel.Recent);
        Dialogs.Folders.Enqueue(mod);
        world.MapsPanel.ProjectButton.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
        Hikari.MenuRowItem? OpenRow() => world.MapsPanel.ProjectMenu!.GetVisualDescendants().OfType<Hikari.MenuRowItem>().FirstOrDefault(row => row.Text == "Open folder…");
        TestWait.Until(() => OpenRow() is not null, "the menu's rows");
        OpenRow()!.Trigger();
        TestWait.Until(() => maps.Project?.Problems.Count == 1 && maps.Failed, "the project opened");
        Assert.StartsWith("Couldn't open broken: ", maps.Note);
        Assert.Equal((mod, "beach_club", stream), (maps.Project!.Folder, maps.Project.Name, maps.Project.MapsFolder));
        Assert.Equal(["beach_club", "Map Data 2", "club", "broken.ymap", "Archetype Definitions 1", "club.ytyp", "Drawables 1", "bar.ydr", "Texture Dictionaries 1", "signs.ytd", "Other Files 1"], Read(world));
        EditedMap map = Assert.Single(maps.Maps);
        Assert.Equal((club, 2, false), (map.File, map.Objects.Count, map.Changed));
        Assert.False(world.MapsPanel.Dotted);

        // A heading folds; a file of a kind that doesn't open does nothing.
        PanelLine Line(string name) => world.MapsPanel.Shown[Array.IndexOf(Read(world), name)];
        world.MapsPanel.Click(Line("Drawables 1"));
        world.MapsPanel.Click(Line("Other Files 1"));
        Assert.Equal(["Drawables 1", "Texture Dictionaries 1", "signs.ytd", "Other Files 1", "fxmanifest.lua"], Read(world)[6..]);
        world.MapsPanel.Filter.Text = "bar";
        Assert.Equal(["beach_club", "Drawables 1", "bar.ydr"], Read(world));
        world.MapsPanel.Filter.Text = "";
        world.MapsPanel.Click(Line("club.ytyp"));
        Assert.Single(session!.Tabs.Tabs);

        // Hidden, it's out of the world as if closed, and what's changed of it shows it.
        Assert.Equal(2, maps.Drawn().Shown.Count);
        maps.Hide(map, true);
        Assert.Empty(maps.Drawn().Shown);
        Assert.False(map.Changed);
        maps.Move(map.Objects[0], At(5, 0, 0));
        Assert.Equal((false, 2), (map.Hidden, maps.Drawn().Shown.Count));

        // One made is saved among the others without asking; renamed, its file is too.
        EditedMap bar = maps.New("bar");
        Put(maps, bar, Bench, At(3, 0, 0));
        Task<bool> saved = SaveMapsDialog.Save(world, maps, direct: true);
        TestWait.Until(() => saved.IsCompleted, "the maps saved");
        Assert.True(saved.Result);
        Assert.Equal((Path.Combine(stream, "bar.ymap"), 0), (bar.File, maps.Unsaved));
        Assert.Equal("Another map has this name", maps.NameProblem(bar, "broken"));
        Assert.True(maps.Rename(bar, "terrace", fileToo: true));
        Assert.Equal((Path.Combine(stream, "terrace.ymap"), false, true), (bar.File, bar.Changed, File.Exists(bar.File)));
        Assert.False(File.Exists(Path.Combine(stream, "bar.ymap")));
        // One there already isn't written over unasked.
        EditedMap taken = maps.New("later");
        Put(maps, taken, Bench, At(3, 0, 0));
        Assert.Equal(Path.Combine(stream, "later.ymap"), MapSaving.PlaceOf(maps, taken));
        FileOf(mod, @"stream\later.ymap", MapOf(9));
        Assert.Null(MapSaving.PlaceOf(maps, taken));
        maps.Close(taken);

        // What comes and goes in the folder does in the project.
        TestWait.Until(() => maps.Maps.Any(open => open.Name == "later"), "the map that came");
        File.Delete(bar.File!);
        FileOf(mod, @"stream\door.ydr");
        TestWait.Until(() => !maps.Maps.Contains(bar) && Read(world).Contains("Drawables 2"), "the map that went");
        // Put right, it opens.
        File.WriteAllBytes(broken, MapOf(4));
        world.MapsPanel.Click(Line("broken.ymap"));
        TestWait.Until(() => maps.Maps.Any(open => open.Name == "broken"), "the map put right");
        Assert.Empty(maps.Project.Problems);

        // A text opens in a tab of its own.
        world.MapsPanel.Click(Line("fxmanifest.lua"));
        TestWait.Until(() => session.Tabs.Tabs.Count == 2, "the file's tab");
        Assert.Equal((manifest, true), (session.Tabs.ActiveBridge.FilePath, session.Tabs.ActiveBridge.IsTextTab));
        session.Tabs.ActivateTab(0);
        TestWait.Pump(50);

        // Maps outside it are closed together, and it stays with its own.
        int own = maps.Maps.Count;
        Assert.Empty(world.MapsPanel.Closable);
        string outside = Directory.CreateDirectory(Path.Combine(mod, "..", "outside")).FullName;
        foreach (string name in new[] { "one.ymap", "two.ymap" })
        {
            File.WriteAllBytes(Path.Combine(outside, name), MapOf(1));
            Assert.NotNull(world.OpenMapFile(Path.Combine(outside, name)));
        }
        Assert.Equal(["one", "two"], world.MapsPanel.Closable.Select(open => open.Name));
        Finished(world.CloseMaps().ContinueWith(_ => true));
        Assert.Equal((own, 0), (maps.Maps.Count, world.MapsPanel.Closable.Count));

        // Closed, its maps leave the world, once what isn't saved is let go; it's offered again.
        map.Changed = false;
        Task closing = world.CloseProject();
        TestWait.Until(() => closing.IsCompleted, "the project closed");
        Assert.Null(maps.Project);
        Assert.Empty(maps.Maps);
        Assert.True(world.MapsPanel.Invites);
        // It's among the last ones, which the filter goes through; a click opens it.
        Assert.Equal(["beach_club"], world.MapsPanel.Recent.Select(row => row.Text));
        world.MapsPanel.Filter.Text = "pier";
        Assert.Empty(world.MapsPanel.Recent);
        world.MapsPanel.Filter.Text = "";
        Assert.Single(world.MapsPanel.Recent).Trigger();
        TestWait.Until(() => maps.Project?.Folder == mod && maps.Maps.Count > 0, "it opened from the panel");
        TestWait.Pump(100);
        Assert.Empty(world.MapsPanel.Recent);
        closing = world.CloseProject();
        TestWait.Until(() => closing.IsCompleted, "it closed again");
        // With none, all of them are.
        maps.New();
        maps.New();
        foreach (EditedMap each in maps.Maps)
            each.Changed = false;
        Assert.Equal(2, world.MapsPanel.Closable.Count);
        Finished(world.CloseMaps().ContinueWith(_ => true));
        Assert.Empty(maps.Maps);
        // The menu has it to open again.
        world.MapsPanel.ProjectButton.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
        Hikari.DropdownWindow menu = world.MapsPanel.ProjectMenu!;
        Hikari.MenuRowItem? Row(Hikari.DropdownWindow? of, string text) => of?.GetVisualDescendants().OfType<Hikari.MenuRowItem>().FirstOrDefault(row => row.Text == text);
        TestWait.Until(() => Row(menu, "Open recent") is not null, "the menu's rows");
        Assert.Null(Row(menu, "beach_club"));
        Row(menu, "Open recent")!.Trigger();
        TestWait.Until(() => Row(menu.Beside, "beach_club") is not null, "it in the submenu");
        Assert.True(Row(menu, "Open recent")!.Open);
        // Escape closes the submenu, then the menu; the project opens from it, and both go.
        menu.KeyPressQwerty(PhysicalKey.Escape, RawInputModifiers.None);
        Assert.Equal((null, true), (menu.Beside, menu.IsVisible));
        Row(menu, "Open recent")!.Trigger();
        Row(menu.Beside, "beach_club")!.Trigger();
        TestWait.Until(() => maps.Project?.Folder == mod, "it opened again");
        Assert.False(menu.IsVisible);
        TestWait.Until(() => maps.Maps.Count > 0, "its maps");
        TestWait.Pump(100);

        // With one open, the menu's what's done to it. One submenu takes the place of another.
        world.MapsPanel.ProjectButton.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
        menu = world.MapsPanel.ProjectMenu!;
        TestWait.Until(() => Row(menu, "New file") is not null, "the menu's rows");
        Assert.Equal(["New file", "Add files…", "Show in Explorer", "Save all", "Save to folder…", "Project settings…", "Convert to Enhanced…", "Close project", "New project…", "Open project…", "Open folder…", "Open recent"],
            menu.GetVisualDescendants().OfType<Hikari.MenuRowItem>().Select(row => row.Text));
        Row(menu, "New file")!.Trigger();
        TestWait.Until(() => Row(menu.Beside, "Map Data") is not null, "the kinds of file");
        Assert.Equal((".ymap", false), (Row(menu.Beside, "Map Data")!.Shortcut, Row(menu.Beside, "Archetype Definition")!.IsEnabled));
        if (Row(menu, "Open recent") is { IsEnabled: true } recents)
        {
            recents.Trigger();
            Assert.Equal((false, true), (Row(menu, "New file")!.Open, recents.Open));
            Row(menu, "New file")!.Trigger();
        }
        TestWait.Until(() => Row(menu.Beside, "Map Data") is not null, "the kinds again");
        int had = maps.Maps.Count;
        Row(menu.Beside, "Map Data")!.Trigger();
        Assert.Equal((had + 1, false), (maps.Maps.Count, menu.IsVisible));
        maps.Close(maps.Maps[^1]);

        // One made: a folder with its own file, for the game shown, open in the place of the other.
        string made = Path.Combine(mod, "..", "made");
        Assert.True(Finished(world.MakeProject(made)));
        Assert.Equal(("made", true, ProjectSettings.KeyOf(maps.Edition)), (maps.Project!.Name, File.Exists(Path.Combine(made, "made.hhproj")), maps.Project.Settings.Game));
        Assert.Empty(maps.Maps);
        Finished(world.CloseProject().ContinueWith(_ => true));
        window.Close();
    }

    [AvaloniaFact]
    public void A_new_projects_name_and_place_are_ones_a_folder_can_have()
    {
        string place = Directory.CreateDirectory(Path.Combine(Work, "mods")).FullName;
        Directory.CreateDirectory(Path.Combine(place, "taken"));
        var dialog = new NewProjectDialog(place);
        (bool, string) Of(string name, string? at = null)
        {
            (dialog.NameField.Text, dialog.PlaceField.Text) = (name, at ?? place);
            return (dialog.CreateButton.IsEnabled, dialog.Wrong);
        }
        Assert.Equal((false, ""), Of(""));
        Assert.Equal((true, ""), Of("my mod"));
        Assert.Equal("Create", dialog.CreateButton.Text);
        // A folder that's there is opened; a file's name can't be one's.
        Assert.Equal((true, ""), Of("taken"));
        Assert.Equal("Open", dialog.CreateButton.Text);
        File.WriteAllText(Path.Combine(place, "file"), "");
        Assert.Equal((false, "There's already a file called file there"), Of("file"));
        foreach (string wrong in new[] { "a/b", "a:b", "what?", "mod.", "..", "con" })
        {
            var (can, said) = Of(wrong);
            Assert.False(can);
            Assert.NotEmpty(said);
        }
        Assert.Equal((false, "There's no such folder to put it in"), Of("my mod", Path.Combine(place, "gone")));
        Assert.Equal((false, "There's no such folder to put it in"), Of("my mod", "mods"));
    }

    [AvaloniaFact]
    public void Another_project_takes_the_place_of_the_one_open_once_whats_not_saved_is_answered()
    {
        var (window, tab, world) = Open(root => GameWorldOf(root, GameTarget.Legacy));
        MapEdits maps = tab.Maps!;
        string Mod(string name)
        {
            string mod = Directory.CreateDirectory(Path.Combine(tab.Provider.GamePath, "..", name)).FullName;
            FileOf(mod, $"{name}.ymap", MapOf(1));
            return mod;
        }
        string first = Mod("first"), second = Mod("second");
        EditedMap own = maps.New("own");
        Put(maps, own, Bench, At(1, 0, 0));
        Assert.True(Done(world.OpenProject(first)));
        TestWait.Until(() => maps.Maps.Count == 2, "the first's map");
        // No question asked of one not saved yet, which is the project's now.
        Assert.Equal(["own", "first"], maps.Maps.Select(map => map.Name));
        Assert.Equal(["first", "Map Data 2", "own", " Entities 1", "  prop_bench", "first"], Read(world));
        // Left goes to what a line is under, folding it the next time; Right opens it again.
        world.MapsPanel.Click(world.MapsPanel.Lines[1], chevron: false, twice: false);
        void Press(PhysicalKey key) => window.KeyPressQwerty(key, RawInputModifiers.None);
        Press(PhysicalKey.ArrowLeft);
        Press(PhysicalKey.ArrowLeft);
        Assert.Equal(["first", "Map Data 2", "own", " Entities 1", "first"], Read(world));
        for (int i = 0; i < 6; i++)
            Press(PhysicalKey.ArrowLeft);
        Assert.Equal(["first"], Read(world));
        Press(PhysicalKey.ArrowRight);
        Assert.Equal(["first", "Map Data 2"], Read(world));
        // Picked in the world, an object's line is shown with all it's under.
        world.MapsPanel.Show([own.Objects[0]]);
        Assert.Equal(["first", "Map Data 2", "own", " Entities 1", "  prop_bench", "first"], Read(world));
        // A map from another folder is apart from the project's.
        EditedMap stray = world.OpenMapFile(FileOf(Path.Combine(second, ".."), "stray.ymap", MapOf(1)))!;
        Assert.Equal(["Outside", "stray"], Read(world)[^2..]);
        maps.Close(stray);
        Assert.Equal("first", Read(world)[^1]);

        Task<bool> opening = world.OpenProject(second);
        UnsavedFilesDialog? prompt = null;
        TestWait.Until(() => (prompt = Prompt()) is { IsOpen: true }, "the question");
        prompt!.CancelButton.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
        Assert.False(Done(opening));
        Assert.Equal((first, 2), (maps.Project!.Folder, maps.Maps.Count));

        opening = world.OpenProject(second);
        TestWait.Until(() => (prompt = Prompt()) is { IsOpen: true }, "the question again");
        prompt!.SaveButton.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
        Assert.True(Done(opening));
        TestWait.Until(() => maps.Maps.Count == 1, "the second's map");
        Assert.Equal(("second", second), (maps.Maps[0].Name, maps.Project!.Folder));
        Assert.True(File.Exists(Path.Combine(first, "own.ymap")));

        // Opened while another's maps still come in, its own do too.
        for (int i = 0; i < 40; i++)
            FileOf(first, $"more_{i}.ymap", MapOf(i));
        Task<bool> one = world.OpenProject(first);
        TestWait.Until(() => one.IsCompleted && maps.Project!.Folder == first, "the first again");
        Assert.True(Done(world.OpenProject(second)));
        TestWait.Until(() => maps.Maps.Count == 1 && maps.Maps[0].Name == "second", "the second's map again");

        // One that isn't there says so, and leaves the one open.
        Assert.False(Done(world.OpenProject(Path.Combine(first, "gone"))));
        Assert.True(maps.Failed);
        Assert.Equal(second, maps.Project.Folder);
        Done(world.CloseProject().ContinueWith(_ => true));
        window.Close();

        UnsavedFilesDialog? Prompt() => window.OwnedWindows.Prepend(window).SelectMany(each => each.GetVisualDescendants()).OfType<UnsavedFilesDialog>().LastOrDefault(each => each.IsOpen);
        static bool Done(Task<bool> task)
        {
            TestWait.Until(() => task.IsCompleted, "it done");
            return task.Result;
        }
    }
}
