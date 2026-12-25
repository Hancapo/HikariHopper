using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.VisualTree;
using HikariHopper.Core;
using HikariHopper.Rendering;
using HikariHopper.Rendering.World;
using HikariHopper.ViewModels;
using HikariHopper.Views;

namespace HikariHopper.Tests;

/// <summary>The shelf of a game's objects under its world: found by name, their pictures made as they come into sight.</summary>
[Collection(ExplorerCollection.Name)]
public sealed class ObjectShelfTests : ExplorerTestBase
{
    // Its objects' models are all one triangle; those called "broken" have none.
    private sealed class Stocked(string root, params string[] names) : WorldIndex(root, 1, new WorldLodGraph([]))
    {
        public readonly HashSet<uint> Read = [];

        public override IReadOnlyList<WorldObject> Objects { get; } = [.. names.Order(StringComparer.Ordinal).Select((name, i) =>
            new WorldObject((uint)i + 1, name, new WorldAssetKey((uint)i + 1, name.Contains("broken", StringComparison.Ordinal) ? (byte)3 : (byte)2), 1))];

        public override DrawableScene LoadScene(WorldAssetKey key)
        {
            lock (Read)
                Read.Add(key.Hash);
            return key.Extension == 3 ? throw new FileNotFoundException() : ModelContent.Read("prop.ydr", TestDrawables.Triangle()).Surfaces!;
        }

        public override WorldAsset LoadAsset(WorldAssetKey key) => throw new FileNotFoundException();

        public override Func<WorldLodNode, CancellationToken, WorldLodNode>? CreateGrass() => null;

        public override WorldFile? Locate(uint hash, byte extension) => extension == 2 ? new WorldFile("x64/props.rpf/sign.ydr", 1) : null;

        public override string NameOf(uint hash) => $"0x{hash:X8}";

        public override Rendering.World.WorldEnvironment CreateEnvironment() => Rendering.World.WorldEnvironment.None;
    }

    private ExplorerSession? session;

    private static string[] Many => [.. Enumerable.Range(0, 200).Select(i => $"prop_bench_{i:000}"), "prop_broken_sign", "prop_palm_fan_01", "dt1_palm_row", "plant_palm_01"];

    private (MainWindow Window, ExplorerViewModel Tab, WorldView World) Open(string[] names, out Stocked index)
    {
        Stocked? made = null;
        GameWorld.Builder = (root, _, _, _, _) => made = new Stocked(root, names);
        string root = MakeGame("Grand Theft Auto V");
        SaveArchive(Path.Combine(root, "x64", "props.rpf"), ("sign.ydr", ShaderValuesTests.Triangle()));
        session = new ExplorerSession();
        var window = new MainWindow { Width = 1360, Height = 840 };
        session.Attach(window);
        window.Show();
        ExplorerViewModel tab = session.Tabs.ActiveBridge;
        tab.OpenGame(root);
        Settle(session.Tabs);
        tab.ShowWorld();
        TestWait.Until(() => tab.WorldReady, "the world's index");
        TestWait.Pump((int)WorldView.SettleTime.TotalMilliseconds + 100);
        index = made!;
        return (window, tab, window.GetVisualDescendants().OfType<WorldView>().First());
    }

    [AvaloniaFact]
    public void The_shelf_opens_under_the_world_from_the_toolbar_or_O_and_makes_the_pictures_in_sight()
    {
        TestGpu.Device();
        var (window, tab, world) = Open(Many, out Stocked index);
        ObjectShelf shelf = world.Shelf;
        // The toolbar's, so not without it.
        world.Shortcut('O');
        Assert.False(shelf.IsVisible);
        WorldToolSettings.Toolbar = true;
        double whole = world.Viewport.Bounds.Height;
        world.Shortcut('O');
        TestWait.Pump(50);
        Assert.True(WorldToolSettings.Objects);
        Assert.True(shelf.IsVisible);
        Assert.True(world.Toolbar.Objects.Sunken);
        Assert.True(world.Viewport.Bounds.Height < whole - 150);
        // Ready to type into, the first props first.
        Assert.True(shelf.Search.IsKeyboardFocusWithin);
        Assert.Equal("prop_bench_000", shelf.Tiles[0].Item!.Name);
        Assert.InRange(shelf.Tiles.Count, 8, 16);
        // Those in sight have theirs; the rest of the two hundred aren't read.
        TestWait.Until(() => shelf.Tiles.All(tile => tile.HasPicture), "the pictures in sight", 20_000);
        lock (index.Read)
            Assert.InRange(index.Read.Count, shelf.Tiles.Count, 20);

        // Hidden with the toolbar, and on the Files side; closed by its button.
        world.Shortcut('T');
        Assert.False(shelf.IsVisible);
        window.FocusManager!.Focus(null);
        world.Shortcut('T');
        Assert.True(shelf.IsVisible);
        // Back with the toolbar, it leaves the keyboard where it is: the camera's.
        Assert.False(shelf.Search.IsKeyboardFocusWithin);
        tab.ShowFiles();
        TestWait.Pump(50);
        Assert.False(shelf.IsVisible);
        tab.ShowWorld();
        TestWait.Pump(50);
        shelf.CloseButton.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
        Assert.False(shelf.IsVisible);
        Assert.False(WorldToolSettings.Objects);
        window.Close();
    }

    [AvaloniaFact]
    public void Its_search_finds_objects_the_keys_go_through_them_and_Enter_opens_the_one_picked()
    {
        WorldToolSettings.Toolbar = WorldToolSettings.Objects = true;
        var (window, tab, world) = Open(Many, out _);
        ObjectShelf shelf = world.Shelf;
        shelf.FocusSearch();
        window.KeyTextInput("palm");
        TestWait.Pump(50);
        Assert.Equal(["prop_palm_fan_01", "dt1_palm_row", "plant_palm_01"], shelf.Found.Select(item => item.Name));
        window.KeyPressQwerty(PhysicalKey.ArrowDown, RawInputModifiers.None);
        Assert.Equal("prop_palm_fan_01", shelf.Picked!.Name);
        window.KeyPressQwerty(PhysicalKey.End, RawInputModifiers.None);
        Assert.Equal("plant_palm_01", shelf.Picked!.Name);
        window.KeyPressQwerty(PhysicalKey.ArrowLeft, RawInputModifiers.None);
        Assert.Equal("dt1_palm_row", shelf.Picked!.Name);
        // One the search leaves out isn't picked any more; none found says so.
        shelf.Search.Text = "bench 19";
        Assert.Null(shelf.Picked);
        Assert.Equal(12, shelf.Found.Count);
        shelf.Search.Text = "nothing like it";
        Assert.Equal("No object is called “nothing like it”", shelf.Nothing);
        // Escape clears the search, then gives the world the keyboard.
        shelf.Search.Focus();
        window.KeyPressQwerty(PhysicalKey.Escape, RawInputModifiers.None);
        Assert.Equal("", shelf.Search.Text);
        Assert.Equal(Many.Length, shelf.Found.Count);

        // The last, far along, comes into sight as it's picked.
        shelf.Pick(shelf.Found[^1]);
        TestWait.Pump(100);
        Assert.Contains(shelf.Tiles, tile => tile.Item == shelf.Picked);
        shelf.FocusTiles();
        window.KeyPressQwerty(PhysicalKey.Enter, RawInputModifiers.None);
        TestWait.Pump(50);
        TestWait.Until(() => session!.Tabs.Tabs.Count == 2, "the model's tab");
        Assert.True(session!.Tabs.Tabs[1].IsModelTab);
        Assert.True(tab.InWorld);
        window.Close();
    }

    [AvaloniaFact]
    public void A_tile_is_picked_by_a_click_and_its_right_click_menu_opens_the_model_and_copies_the_name()
    {
        TestGpu.Device();
        WorldToolSettings.Toolbar = WorldToolSettings.Objects = true;
        var (window, _, world) = Open(["prop_broken_sign", "prop_bench_01"], out _);
        ObjectShelf shelf = world.Shelf;
        Point At(ObjectTile tile) => tile.TranslatePoint(new Point(40, 40), window)!.Value;
        ObjectTile bench = shelf.Tiles[0], broken = shelf.Tiles[1];
        window.MouseDown(At(bench), MouseButton.Left);
        window.MouseUp(At(bench), MouseButton.Left);
        Assert.Equal("prop_bench_01", shelf.Picked!.Name);
        window.MouseDown(At(bench), MouseButton.Right);
        window.MouseUp(At(bench), MouseButton.Right);
        TestWait.Pump(50);
        List<PartsPanel.MenuRowItem> items = [.. world.Menu!.GetVisualDescendants().OfType<PartsPanel.MenuRowItem>()];
        Assert.Equal(["Open model", "Show model in Files", "Copy name"], items.Select(item => item.Text));
        Assert.All(items, item => Assert.True(item.IsEnabled));
        items[2].Trigger();
        Assert.Equal("prop_bench_01", Clipboard.Text);
        // One whose model isn't there has no picture, and nothing to open.
        TestWait.Until(() => shelf.PictureOf(broken.Item!).None, "the picture it can't have", 20_000);
        shelf.OpenMenu(broken.Item!, new Point(10, 10));
        TestWait.Pump(50);
        items = [.. world.Menu!.GetVisualDescendants().OfType<PartsPanel.MenuRowItem>()];
        Assert.Equal([false, false, true], items.Select(item => item.IsEnabled));
        window.Close();
    }

    [AvaloniaFact]
    public void A_world_whose_objects_arent_listed_has_no_shelf()
    {
        WorldToolSettings.Toolbar = WorldToolSettings.Objects = true;
        var (window, _, world) = Open([], out _);
        Assert.False(world.Toolbar.HasObjects);
        Assert.False(world.Shelf.IsVisible);
        world.Shortcut('O');
        Assert.True(WorldToolSettings.Objects);
        window.Close();
    }

    [Fact]
    public void Names_that_start_with_the_word_come_first_and_props_before_the_rest()
    {
        WorldObject[] objects = [.. new[] { "ap1_repalmed", "dt1_palm_row", "palm_big", "plant_palm_01", "prop_bench", "prop_palm_fan", "prop_pot_palm" }
            .Select((name, i) => new WorldObject((uint)i, name, default, 1))];
        IEnumerable<string> Names(string text) => WorldObjectSearch.Find(objects, text).Select(item => item.Name);
        Assert.Equal(["prop_palm_fan", "palm_big", "prop_pot_palm", "dt1_palm_row", "plant_palm_01", "ap1_repalmed"], Names("palm"));
        Assert.Equal(["prop_palm_fan"], Names(" PALM  fan "));
        Assert.Equal(["prop_bench", "prop_palm_fan", "prop_pot_palm", "ap1_repalmed", "dt1_palm_row", "palm_big", "plant_palm_01"], Names(""));
        Assert.Equal("palm_fan", WorldObjectSearch.Short("prop_palm_fan"));
        Assert.Equal("dt1_palm_row", WorldObjectSearch.Short("dt1_palm_row"));
    }
}
