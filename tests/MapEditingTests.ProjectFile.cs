using System.Text;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.VisualTree;
using FiveFury;
using HikariHopper.Core;
using HikariHopper.Games.Gta5;
using HikariHopper.Views;
using HikariHopper.Views.Controls;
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
            Assert.Equal(("gta5-legacy", true, false, true), (ProjectSettings.KeyOf(legacy), ProjectSettings.IsFor("gta5-legacy", legacy), ProjectSettings.IsFor("gta5-legacy", enhanced), ProjectSettings.IsFor(null, enhanced)));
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
        Assert.False(File.Exists(own));

        // Files from elsewhere are named in its own file, made for the game it's open in; a map among them opens.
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
        Assert.Equal(("Kept in pier.hhproj", here, false), (sheet.KeptText.Text, sheet.GameCombo.CurrentValue, sheet.GameNote.IsVisible));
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

        // For another game it closes here, and doesn't open again.
        editing = world.EditProject();
        sheet = Sheet();
        sheet.GameCombo.SelectedIndex = ((IEnumerable<FlatComboOption>)sheet.GameCombo.ItemsSource!).ToList().FindIndex(option => other.Equals(option.Value));
        sheet.SaveButton.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
        TestWait.Until(() => editing.IsCompleted, "the project closed");
        Assert.Equal((true, 0), (maps.Project is null, maps.Maps.Count));
        Assert.False(Finished(world.OpenProject(mod)));
        Assert.Equal($"Del Perro Pier is for {ProjectSettings.NameOf(other)}: open it there", maps.Note);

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

    private static bool Finished(Task<bool> task)
    {
        TestWait.Until(() => task.IsCompleted, "it done");
        return task.Result;
    }
}
