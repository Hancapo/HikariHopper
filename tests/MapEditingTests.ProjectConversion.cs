using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.VisualTree;
using FiveFury;
using FiveFury.Ydr;
using FiveFury.Ytd;
using HikariHopper.Core;
using HikariHopper.Games.Gta5;
using HikariHopper.Views;
using Xunit;

namespace HikariHopper.Tests;

// A project made for the other edition of its game.
public sealed partial class MapEditingTests
{
    [AvaloniaFact]
    public void A_project_is_converted_into_another_folder_and_opened_there()
    {
        var (window, tab, world) = Open(root => GameWorldOf(root, GameTarget.Legacy));
        MapEdits maps = tab.Maps!;
        GameTarget was = Gta5Game.TargetOf(maps.Edition.Id), other = was == GameTarget.Legacy ? GameTarget.Enhanced : GameTarget.Legacy;
        GameEditionInfo to = GameCatalog.Edition(Gta5Game.EditionOf(other))!;
        string place = Path.GetFullPath(Path.Combine(tab.Provider.GamePath, "..")), mod = Directory.CreateDirectory(Path.Combine(place, "dock")).FullName;
        byte[] model = new Ydr(ModelAnimationTests.Signs(), was).Write(), map = MapOf(1);
        FileOf(mod, "dock.ymap", map);
        FileOf(Path.Combine(mod, "models"), "sign.ydr", model);
        FileOf(mod, "signs.ytd", new Ytd(was).Write());
        FileOf(mod, "done.ytd", new Ytd(other).Write());
        FileOf(mod, "fxmanifest.lua", "this_is_a_map 'yes'"u8.ToArray());
        FileOf(Path.Combine(place, "shared"), "extra.ytd", new Ytd(was).Write());
        FileOf(mod, "dock.hhproj", new ProjectSettings { Game = ProjectSettings.KeyOf(maps.Edition), Outside = ["../shared/extra.ytd"], Replaces = new Dictionary<string, string> { ["dock.ymap"] = "area" } }.Write());
        Assert.True(Finished(world.OpenProject(mod)));
        TestWait.Until(() => maps.Maps.Count == 1, "its map");
        Dictionary<string, byte[]> before = Contents(mod);

        // The folder beside it, by the edition's name; not in the project, nor one with something in it.
        Task converting = world.ConvertProject();
        ConvertProjectDialog sheet = Sheet();
        string made = Path.Combine(place, $"dock_{to.Id}");
        Assert.Equal(($"CONVERT TO {to.Title.ToUpperInvariant()}", made, true, ""), (sheet.Heading, sheet.PlaceField.Text, sheet.ConvertButton.IsEnabled, sheet.Wrong));
        foreach (string wrong in new[] { mod, Path.Combine(mod, "in"), place, Path.Combine(mod, "signs.ytd"), "dock" })
        {
            sheet.PlaceField.Text = wrong;
            Assert.False(sheet.ConvertButton.IsEnabled);
            Assert.NotEmpty(sheet.Wrong);
        }
        sheet.PlaceField.Text = made;
        Press(sheet.ConvertButton);
        TestWait.Until(() => converting.IsCompleted && maps.Project?.Folder == made, "the project converted");

        // What each edition has in its own way is for the other, and the rest as it was.
        Dictionary<string, byte[]> now = Contents(made);
        Assert.Equal(["dock.ymap", $"dock_{to.Id}.hhproj", "done.ytd", "fxmanifest.lua", "models/sign.ydr", "outside/extra.ytd", "signs.ytd"], now.Keys.Order(StringComparer.Ordinal));
        Assert.Equal((other, other, other), (Ydr.Read(now["models/sign.ydr"]).Target, Ytd.Read(now["signs.ytd"]).Target, Ytd.Read(now["outside/extra.ytd"]).Target));
        Assert.Equal(Ydr.Read(model).Drawable.Materials.Count, Ydr.Read(now["models/sign.ydr"]).Drawable.Materials.Count);
        foreach (string same in new[] { "done.ytd", "dock.ymap", "fxmanifest.lua" })
            Assert.Equal(before[same], now[same]);
        Assert.Equal((ProjectSettings.KeyOf(to), 0, "area"), (maps.Project!.Settings.Game, maps.Project.Settings.Outside.Count, maps.Project.Settings.Replaces["dock.ymap"]));
        // The one it was made from hasn't changed.
        Assert.Equal(before.Keys.Order(), Contents(mod).Keys.Order());
        Assert.All(before, pair => Assert.Equal(pair.Value, Contents(mod)[pair.Key]));

        // A copy of the game's saved into it is for its edition; one over a file, for that file's; elsewhere, as it is.
        byte[] game = new Ytd(was).Write();
        foreach ((string file, GameTarget target) in new[] { (Path.Combine(made, "new.ytd"), other), (Path.Combine(made, "signs.ytd"), other), (Path.Combine(mod, "signs.ytd"), was) })
        {
            MapEdits.WriteFile(file, game);
            Assert.Equal(target, Ytd.Read(File.ReadAllBytes(file)).Target);
        }
        MapEdits.WriteFile(Path.Combine(made, "new.ytd"), new Ytd(other).Write());
        Assert.Equal(other, Ytd.Read(File.ReadAllBytes(Path.Combine(made, "new.ytd"))).Target);
        File.Delete(Path.Combine(made, "new.ytd"));

        // And back, beside them: what can't be read is left out, and said.
        FileOf(made, "broken.ydr", "FXAP and more than a header"u8.ToArray());
        converting = world.ConvertProject();
        sheet = Sheet();
        string back = Path.Combine(place, $"dock_{Gta5Game.EditionOf(was)}");
        Assert.Equal(back, sheet.PlaceField.Text);
        Press(sheet.ConvertButton);
        TestWait.Until(() => sheet.Left.IsVisible, "what was left out");
        Assert.Equal("4 files converted, 2 copied. 1 could not be converted and is left out:", sheet.LeftText.Text);
        Assert.Equal(["broken.ydr", "Encrypted"], sheet.LeftRows.GetVisualDescendants().OfType<TextBlock>().Select(text => text.Text));
        Assert.Equal((false, 6), (File.Exists(Path.Combine(back, "broken.ydr")), Contents(back).Count - 1));
        Press(sheet.ConvertButton);
        TestWait.Until(() => converting.IsCompleted && maps.Project?.Folder == back, "that one open");
        window.Close();

        static void Press(Button button) => button.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
        static Dictionary<string, byte[]> Contents(string folder) => Directory.GetFiles(folder, "*", SearchOption.AllDirectories)
            .ToDictionary(file => Path.GetRelativePath(folder, file).Replace('\\', '/'), File.ReadAllBytes);
        ConvertProjectDialog Sheet()
        {
            ConvertProjectDialog? found = null;
            TestWait.Until(() => (found = window.OwnedWindows.Prepend(window).SelectMany(each => each.GetVisualDescendants()).OfType<ConvertProjectDialog>().LastOrDefault(each => each.IsOpen)) is not null, "the folder asked for");
            return found!;
        }
    }

    [Fact]
    public async Task A_conversion_stopped_or_without_room_leaves_nothing_behind()
    {
        string place = Directory.CreateTempSubdirectory("hikari-convert-").FullName, mod = Directory.CreateDirectory(Path.Combine(place, "res", "stream")).FullName, made = Path.Combine(place, "a", "b");
        try
        {
            GameEditionInfo from = GameCatalog.Edition(Gta5Game.Legacy)!, to = GameCatalog.Edition(Gta5Game.Enhanced)!;
            MapFormat format = from.Game.Module.MapFormat(from)!;
            for (int i = 0; i < 20; i++)
                File.WriteAllBytes(Path.Combine(mod, $"t{i}.ytd"), new Ytd(GameTarget.Legacy).Write());
            using Project project = await Project.Open(mod, format);
            // A resource's stream goes in a resource of its own.
            Assert.Equal(Path.Combine(place, "res_enhanced", "stream"), ProjectConversion.PlaceFor(project, from, to));

            using var stop = new CancellationTokenSource();
            var progress = new Stopper(stop);
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => ProjectConversion.Run(project, project.Settings, made, to, format, progress, stop.Token));
            Assert.False(Directory.Exists(Path.Combine(place, "a")));

            // Something put there meanwhile is neither written over nor taken away.
            Directory.CreateDirectory(made);
            File.WriteAllText(Path.Combine(made, "t7.ytd"), "mine");
            await Assert.ThrowsAnyAsync<IOException>(() => ProjectConversion.Run(project, project.Settings, made, to, format, null, default));
            Assert.Equal("mine", File.ReadAllText(Assert.Single(Directory.GetFiles(made))));
        }
        finally
        {
            Directory.Delete(place, recursive: true);
        }
    }

    private sealed class Stopper(CancellationTokenSource stop) : IProgress<double>
    {
        public void Report(double value) => stop.Cancel();
    }
}
