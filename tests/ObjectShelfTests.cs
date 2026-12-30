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
using HikariHopper.Views.Controls;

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
            new WorldObject((uint)i + 1, name, new WorldAssetKey((uint)i + 1, name.Contains("broken", StringComparison.Ordinal) ? (byte)3 : (byte)2), name.Contains("palm", StringComparison.Ordinal) ? 6 : 1,
                $"x64/props.rpf/v_{name.Split('_')[1]}.ytyp"))];

        // The benches and the signs in Street, the palms in Nature.
        public override IReadOnlyList<WorldObjectFolder> ObjectFolders => field ??= Objects.Count == 0 ? [] :
        [
            Of("Street", ("Seating", "bench"), ("Signs", "sign")),
            Of("Nature", ("Palms", "palm")),
            .. BySource ? [new WorldObjectFolder("DLC", [], [.. Objects.Take(1)]) { BySource = true }] : Array.Empty<WorldObjectFolder>(),
            .. Places ? Placed() : [],
        ];

        // Whether its folders are by where its objects are from too.
        public static bool BySource;

        // Or by more places: the benches are the base game's, the palms Heists' and the signs Bikers'.
        public static bool Places;

        private IEnumerable<WorldObjectFolder> Placed()
        {
            WorldObject[] Those(string word) => [.. Objects.Where(item => item.Name.Contains(word, StringComparison.Ordinal))];
            yield return new WorldObjectFolder("Base game props", [], Those("bench")) { BySource = true };
            yield return new WorldObjectFolder("DLC", [new("Heists", [], Those("palm")) { BySource = true }, new("Bikers", [], Those("sign")) { BySource = true }], [.. Those("palm"), .. Those("sign")]) { BySource = true, Updates = true };
        }

        private WorldObjectFolder Of(string name, params (string Name, string Word)[] folders) => new(name,
            [.. folders.Select(folder => new WorldObjectFolder(folder.Name, [], [.. Objects.Where(item => item.Name.Contains(folder.Word, StringComparison.Ordinal))]))],
            [.. Objects.Where(item => folders.Any(folder => item.Name.Contains(folder.Word, StringComparison.Ordinal)))]);

        public override DrawableScene LoadScene(WorldAssetKey key)
        {
            lock (Read)
                Read.Add(key.Hash);
            if (key.Extension == 3)
                throw new FileNotFoundException();
            DrawableScene scene = ModelContent.Read("prop.ydr", TestDrawables.Triangle()).Surfaces!;
            // The palms have collision, and the signs lights too.
            string name = Objects.First(item => item.Asset == key).Name;
            scene.Facts = new ObjectFacts(name.Contains("sign", StringComparison.Ordinal) ? 2 : 0, !name.Contains("bench", StringComparison.Ordinal));
            return scene;
        }

        public override ObjectModelKind? KindOf(WorldAssetKey key) => key.Extension == 3 ? ObjectModelKind.Fragment : ObjectModelKind.Drawable;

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
    public void The_asset_browser_toggles_from_the_bottom_left_tab_or_O_and_makes_the_pictures_in_sight()
    {
        TestGpu.Device();
        var (window, tab, world) = Open(Many, out Stocked index);
        ObjectShelf shelf = world.Shelf;
        Window overlay = world.BrowserOverlay.Window!;
        ViewportPanelTab button = Assert.IsType<ViewportPanelTab>(overlay.Content);
        void CheckTab(bool open)
        {
            Assert.True(world.BrowserOverlay.IsShown);
            Assert.Equal(26, button.Bounds.Height);
            Assert.Equal(open, button.IsChecked);
            Assert.Equal(open ? "chevron-down" : "chevron-up", button.Chevron);
            Assert.Equal((open ? Ui.Theme.SidebarBg : Ui.Theme.WindowBg).Color, TestPixels.At(overlay, 0, 16));
            Assert.Equal(world.Viewport.PointToScreen(new Point(0, world.Viewport.Bounds.Height)),
                button.PointToScreen(new Point(0, button.Bounds.Height)));
        }
        void ClickTab(double x)
        {
            var at = new Point(x, button.Bounds.Height / 2);
            overlay.MouseDown(at, MouseButton.Left);
            overlay.MouseUp(at, MouseButton.Left);
            TestWait.Pump(50);
        }
        CheckTab(false);
        Assert.False(shelf.IsVisible);
        double whole = world.Viewport.Bounds.Height;
        ClickTab(80);
        Assert.True(WorldToolSettings.Objects);
        Assert.True(shelf.IsVisible);
        CheckTab(true);
        Assert.Equal(shelf.PointToScreen(default), button.PointToScreen(new Point(0, button.Bounds.Height)));
        Assert.True(world.Viewport.Bounds.Height < whole - 150);
        // Ready to type into, the first props first.
        Assert.True(shelf.Search.IsKeyboardFocusWithin);
        Assert.Equal("prop_bench_000", shelf.Tiles[0].Item!.Name);
        Assert.InRange(shelf.Tiles.Count, 2 * shelf.Columns, 4 * shelf.Columns);
        // Those in sight have theirs; the rest of the two hundred aren't read.
        TestWait.Until(() => shelf.Tiles.All(tile => tile.HasPicture), "the pictures in sight", 20_000);
        lock (index.Read)
            Assert.InRange(index.Read.Count, shelf.Tiles.Count, 4 * shelf.Columns);

        // The toolbar comes and goes over it, the keyboard left where it is: the camera's.
        window.FocusManager!.Focus(null);
        world.Shortcut('T');
        Assert.True(shelf.IsVisible);
        CheckTab(true);
        Assert.False(shelf.Search.IsKeyboardFocusWithin);
        // Hidden on the Files side, with its button; closed by the button.
        tab.ShowFiles();
        TestWait.Pump(50);
        Assert.False(shelf.IsVisible);
        Assert.False(world.BrowserOverlay.IsShown);
        tab.ShowWorld();
        TestWait.Until(() => world.BrowserOverlay.IsShown, "the Asset Browser tab back over the world");
        Assert.True(shelf.IsVisible);
        ClickTab(button.Bounds.Width - TabStripTab.FootRadius - 13);
        Assert.False(shelf.IsVisible);
        Assert.False(WorldToolSettings.Objects);
        TestWait.Until(() => world.Viewport.Bounds.Height == whole, "the view its room back");
        CheckTab(false);
        world.Shortcut('O');
        TestWait.Pump(50);
        CheckTab(true);
        window.Close();
    }

    [AvaloniaFact]
    public void A_wide_selection_strip_clears_the_asset_browser_tab()
    {
        var (window, _, world) = Open(["prop_bench_01"], out _);
        world.Strip.Width = world.Viewport.Bounds.Width - 200;
        world.StripOverlay.IsWanted = true;
        TestWait.Pump(50);
        Assert.True(world.Strip.PointToScreen(new Point(0, world.Strip.Bounds.Height)).Y < world.BrowserOverlay.Window!.Position.Y);
        window.Close();
    }

    [AvaloniaFact]
    public void It_slides_up_and_can_turn_round_halfway()
    {
        SidePanelSlide.Duration = TimeSpan.FromMilliseconds(400);
        Ui.Motion.ReducedOverride = false;
        try
        {
            var (window, _, world) = Open(["prop_bench_01"], out _);
            double Height() => world.Shelf.FindAncestorOfType<BottomDrawer>()!.Bounds.Height;
            world.Shortcut('O');
            double before = 0;
            // Up, every frame at least as far as the last.
            TestWait.Until(() =>
            {
                double now = Height();
                Assert.True(now >= before);
                before = now;
                return now > 60;
            }, "the shelf on its way up");
            Assert.True(world.Shelf.IsVisible);
            Assert.True(Height() < WorldToolSettings.ObjectsHeight);
            world.Shortcut('O');
            TestWait.Until(() => !world.Shelf.IsVisible, "the shelf back down");
            Assert.Equal(0, Height());
            world.Shortcut('O');
            TestWait.Until(() => Height() == WorldToolSettings.ObjectsHeight, "the shelf up");
            window.Close();
        }
        finally
        {
            TestMotion.Restore();
        }
    }

    [AvaloniaTheory]
    [InlineData(320, 1)]
    [InlineData(328, 2)]
    public void Tiles_show_whole_names_even_when_they_wrap_or_are_recycled(int height, int wholeRows)
    {
        WorldToolSettings.ObjectsHeight = height;
        WorldToolSettings.Objects = true;
        const string longName = "prop_ammunation_sign_entrance_double_sided_01";
        var (window, _, world) = Open(["prop_amb_donut", "prop_amb_handbag_01", longName, .. Many], out _);
        ObjectShelf shelf = world.Shelf;
        static void CheckLabel(ObjectTile tile)
        {
            TextBlock label = Assert.Single(tile.GetVisualDescendants().OfType<TextBlock>());
            Assert.Equal(tile.Item!.Name, label.Text);
            Assert.All(label.TextLayout.TextLines, line => Assert.False(line.HasCollapsed));
            var runs = label.TextLayout.TextLines.SelectMany(line => line.TextRuns);
            Assert.Equal(tile.Item.Name, string.Concat(runs.Select(run => run.Text.ToString())));
            Assert.True(label.TextLayout.Height <= label.Bounds.Height);
            Assert.True(label.TranslatePoint(new Point(0, label.Bounds.Height), tile)!.Value.Y <= tile.Bounds.Height);
        }
        Assert.All(shelf.Tiles, CheckLabel);
        Assert.Equal(longName, shelf.Tiles[2].Item!.Name);
        Assert.True(shelf.Tiles[2].GetVisualDescendants().OfType<TextBlock>().Single().TextLayout.TextLines.Count > 1);
        shelf.FocusTiles();
        shelf.Pick(shelf.Found[0]);
        window.KeyPressQwerty(PhysicalKey.PageDown, RawInputModifiers.None);
        Assert.Same(shelf.Found[wholeRows * shelf.Columns], shelf.Picked);
        shelf.Pick(shelf.Found[99]);
        TestWait.Pump(50);
        WorldObject first = Top(shelf)[0].Item!;
        window.Width = 1000;
        TestWait.Pump(100);
        Assert.Contains(first, shelf.Tiles.Select(tile => tile.Item));
        Assert.All(shelf.Tiles, CheckLabel);
        window.KeyPressQwerty(PhysicalKey.End, RawInputModifiers.None);
        TestWait.Pump(100);
        Assert.Same(shelf.Found[^1], shelf.Tiles[^1].Item);
        Assert.All(shelf.Tiles, CheckLabel);
        window.KeyPressQwerty(PhysicalKey.Home, RawInputModifiers.None);
        TestWait.Pump(100);
        Assert.Same(shelf.Found[0], shelf.Tiles[0].Item);
        Assert.All(shelf.Tiles, CheckLabel);
        window.Close();
    }

    private static ScrollViewer Area(ObjectShelf shelf) =>
        shelf.GetVisualDescendants().OfType<ScrollViewer>().First(viewer => viewer.GetVisualDescendants().OfType<ObjectTile>().Any());

    // The first row that's mostly in sight.
    private static ObjectTile[] Top(ObjectShelf shelf) =>
        [.. shelf.Tiles.SkipWhile(tile => tile.TranslatePoint(new Point(0, tile.Bounds.Height / 2), Area(shelf))!.Value.Y <= 0).Take(shelf.Columns)];

    [AvaloniaFact]
    public void Its_tiles_fill_the_width_with_the_same_gap_on_both_sides()
    {
        WorldToolSettings.Objects = true;
        var (window, _, world) = Open(Many, out _);
        ObjectShelf shelf = world.Shelf;
        shelf.Pick(shelf.Found[100]);
        TestWait.Pump(50);
        Control area = Area(shelf);
        WorldObject first = Top(shelf)[0].Item!;
        for (int width = 1360; width >= 1000; width -= 45)
        {
            window.Width = width;
            TestWait.Pump(30);
            Rect[] row = [.. Top(shelf).Select(tile => new Rect(tile.TranslatePoint(default, area)!.Value, tile.Bounds.Size))];
            Assert.InRange(Math.Abs(row[0].Left - (area.Bounds.Width - row[^1].Right)), 0, 1);
            Assert.All(row, tile => Assert.InRange(tile.Width, ObjectShelf.TileWidth * 0.9, ObjectShelf.TileWidth * 1.1));
            Assert.InRange(row.Max(tile => tile.Width) - row.Min(tile => tile.Width), 0, 1);
            // The row at the top still has the object it began with.
            Assert.Contains(first, Top(shelf).Select(tile => tile.Item));
            Assert.InRange(row[0].Top, width == 1360 ? -100 : -1, width == 1360 ? 100 : 1);
            first = Top(shelf)[0].Item!;
        }
        window.Close();
    }

    [AvaloniaFact]
    public void Its_objects_are_in_rows_the_keys_go_up_and_down_and_its_edge_is_dragged_for_more_of_them()
    {
        WorldToolSettings.Objects = true;
        var (window, _, world) = Open(Many, out _);
        ObjectShelf shelf = world.Shelf;
        BottomDrawer drawer = shelf.FindAncestorOfType<BottomDrawer>()!;
        int columns = shelf.Columns;
        Assert.InRange(columns, 7, 10);
        shelf.FocusTiles();
        shelf.Pick(shelf.Found[1]);
        window.KeyPressQwerty(PhysicalKey.ArrowDown, RawInputModifiers.None);
        window.KeyPressQwerty(PhysicalKey.ArrowDown, RawInputModifiers.None);
        Assert.Same(shelf.Found[1 + 2 * columns], shelf.Picked);
        window.KeyPressQwerty(PhysicalKey.ArrowUp, RawInputModifiers.None);
        Assert.Same(shelf.Found[1 + columns], shelf.Picked);
        // Up from the first row, to the search.
        window.KeyPressQwerty(PhysicalKey.ArrowUp, RawInputModifiers.None);
        window.KeyPressQwerty(PhysicalKey.ArrowUp, RawInputModifiers.None);
        Assert.True(shelf.Search.IsKeyboardFocusWithin);

        // Its edge, dragged up by a row and kept so; never down past one row, nor over most of the view.
        double before = drawer.Bounds.Height, foot = drawer.TranslatePoint(new Point(0, before), window)!.Value.Y;
        Assert.Equal(WorldToolSettings.ObjectsHeight, before);
        void Drag(double by)
        {
            Point edge = drawer.TranslatePoint(new Point(500, 4), window)!.Value;
            window.MouseDown(edge, MouseButton.Left);
            window.MouseMove(edge.WithY(edge.Y + by / 2));
            TestWait.Pump(20);
            window.MouseMove(edge.WithY(edge.Y + by));
            TestWait.Pump(20);
            window.MouseUp(edge.WithY(edge.Y + by), MouseButton.Left);
            TestWait.Pump(20);
        }
        Drag(-80);
        Assert.Equal(before + 80, drawer.Bounds.Height);
        Assert.Equal(before + 80, WorldToolSettings.ObjectsHeight);
        Assert.Equal(foot, drawer.TranslatePoint(new Point(0, drawer.Bounds.Height), window)!.Value.Y);
        Drag(700);
        Assert.Equal(ObjectShelf.LeastHeight, drawer.Bounds.Height);
        Drag(-900);
        Assert.InRange(drawer.Bounds.Height, before + 100, 600);

        // A narrower window has fewer in a row, the one at the top still in it.
        shelf.Pick(shelf.Found[^1]);
        window.Width = 1000;
        TestWait.Pump(100);
        Assert.True(shelf.Columns < columns);
        Assert.Equal(shelf.Found, shelf.Found.Distinct());
        Assert.All(shelf.Tiles, tile => Assert.NotNull(tile.Item));
        window.Close();
    }

    [AvaloniaFact]
    public void Its_folders_open_and_show_their_objects()
    {
        WorldToolSettings.Objects = true;
        var (window, _, world) = Open(Many, out _);
        ObjectShelf shelf = world.Shelf;
        ObjectFolderTree folders = shelf.Folders;
        void Click(string name, double x)
        {
            ObjectFolderRow row = folders.Rows.First(row => row.Line!.Name == name);
            Point at = row.TranslatePoint(new Point(x, 12), window)!.Value;
            window.MouseDown(at, MouseButton.Left);
            window.MouseUp(at, MouseButton.Left);
            TestWait.Pump(50);
        }
        string[] Lines() => [.. folders.Lines.Select(line => line.Name)];
        Assert.Equal(["All objects", "Favourites", "Street", "Nature"], Lines());
        // These have no icon of their own, so they're plain folders; every object's has its own, and the favourites their star.
        Assert.Equal(["hh-all", null, null, null], folders.Rows.OrderBy(row => row.Bounds.Y + row.TranslatePoint(default, folders)!.Value.Y).Select(row => row.Icon));
        Assert.Equal("204 objects", shelf.Counted);

        // One of folders shows all of theirs, and opens; one inside it its own, and the file they're from.
        Click("Street", 60);
        Assert.Equal(["All objects", "Favourites", "Street", "Seating", "Signs", "Nature"], Lines());
        Assert.Equal("201 objects", shelf.Counted);
        Click("Signs", 60);
        Assert.Equal("prop_broken_sign", Assert.Single(shelf.Found).Name);
        Assert.Equal("v_broken.ytyp · 1", shelf.Counted);

        // The arrow keys: up the folders, closing the one they're in, to all of them; Enter to the objects.
        window.KeyPressQwerty(PhysicalKey.ArrowUp, RawInputModifiers.None);
        Assert.Equal("Seating", folders.Picked!.Name);
        window.KeyPressQwerty(PhysicalKey.ArrowLeft, RawInputModifiers.None);
        Assert.Equal("Street", folders.Picked!.Name);
        window.KeyPressQwerty(PhysicalKey.ArrowLeft, RawInputModifiers.None);
        Assert.Equal(["All objects", "Favourites", "Street", "Nature"], Lines());
        window.KeyPressQwerty(PhysicalKey.ArrowRight, RawInputModifiers.None);
        window.KeyPressQwerty(PhysicalKey.ArrowRight, RawInputModifiers.None);
        Assert.Equal("Seating", folders.Picked!.Name);
        window.KeyPressQwerty(PhysicalKey.Enter, RawInputModifiers.None);
        Assert.Equal("prop_bench_000", shelf.Picked!.Name);

        // Its chevron only opens and closes it, the folder picked inside giving way to it.
        Click("Nature", 8);
        Assert.Equal(["All objects", "Favourites", "Street", "Seating", "Signs", "Nature", "Palms"], Lines());
        Assert.Equal("Seating", folders.Picked!.Name);
        Click("Street", 8);
        Assert.Equal("Street", folders.Picked!.Name);
        Click("All objects", 60);
        Assert.Null(folders.Picked);
        Assert.Equal(Many.Length, shelf.Found.Count);
        window.Close();
    }

    [AvaloniaFact]
    public void Its_search_is_of_every_object_and_leaves_the_folders_with_some_open_on_what_it_is()
    {
        WorldToolSettings.Objects = true;
        var (window, _, world) = Open(["prop_bench_01", "prop_bench_02", "prop_broken_sign", "prop_palm_01", "ap1_seat"], out _);
        ObjectShelf shelf = world.Shelf;
        ObjectFolderTree folders = shelf.Folders;
        string[] Lines() => [.. folders.Lines.Select(line => $"{new string('-', line.Depth)}{line.Name} {line.Count}")];
        folders.Pick(folders.Lines.Single(line => line.Name == "Nature"));
        Assert.Equal("prop_palm_01", Assert.Single(shelf.Found).Name);

        // By what they are and by name, wherever they are; the folder it's of is open, its name marked.
        shelf.Search.Text = "seat";
        TestWait.Pump(50);
        Assert.Equal(["ap1_seat", "prop_bench_01", "prop_bench_02"], shelf.Found.Select(item => item.Name));
        Assert.Equal(["All objects 3", "Street 2", "-Seating 2"], Lines());
        Assert.Null(folders.Picked);
        TextBlock Label(int row) => folders.Rows.Single(each => each.Line == folders.Lines[row]).GetVisualDescendants().OfType<TextBlock>().First();
        string Marked(TextBlock label) => string.Join("|", label.Inlines!.OfType<Avalonia.Controls.Documents.Run>().Where(run => run.Background is not null).Select(run => run.Text));
        string Said(ObjectFolderRow row) => string.Concat(row.GetVisualDescendants().OfType<TextBlock>().SelectMany(text => text.Text is { Length: > 0 } said ? [said] : text.Inlines!.OfType<Avalonia.Controls.Documents.Run>().Select(run => run.Text!)));
        Assert.Contains("All results", Said(folders.Rows.Single(row => row.Line!.Folder is null)));
        ObjectFolderRow seating = folders.Rows.Single(row => row.Line!.Name == "Seating");
        Assert.Contains("Seating", Said(seating));
        Assert.Contains("Seat", seating.GetVisualDescendants().OfType<TextBlock>().Select(text => text.Inlines is null ? "" : Marked(text)));

        // One of the folders found narrows it, and stays as more is typed.
        folders.Pick(folders.Lines[2]);
        Assert.Equal(["prop_bench_01", "prop_bench_02"], shelf.Found.Select(item => item.Name));
        shelf.Search.Text = "seat 02";
        Assert.Equal(("Seating", "prop_bench_02"), (folders.Picked!.Name, Assert.Single(shelf.Found).Name));
        // With nothing looked for any more, it's still the one picked, among all of them.
        shelf.Search.Text = "";
        Assert.Equal(["All objects 5", "Favourites 0", "Street 3", "-Seating 2", "-Signs 1", "Nature 1"], Lines());
        Assert.Equal(("Seating", 2), (folders.Picked!.Name, shelf.Found.Count));
        // With none picked of those found, the one before is again, and the folders as they were.
        shelf.Search.Text = "palm";
        Assert.Equal(["All objects 1", "Nature 1", "-Palms 1"], Lines());
        shelf.Search.Text = "";
        Assert.Equal(["All objects 5", "Favourites 0", "Street 3", "-Seating 2", "-Signs 1", "Nature 1"], Lines());
        Assert.Equal("Seating", folders.Picked!.Name);
        window.Close();
    }

    [AvaloniaFact]
    public void Its_filters_leave_the_objects_of_a_size_with_what_they_have_from_where_theyre_wanted()
    {
        WorldToolSettings.Objects = true;
        Stocked.Places = true;
        try
        {
            var (window, _, world) = Open(["prop_bench_01", "prop_bench_02", "prop_broken_sign", "prop_palm_01", "prop_palm_02"], out _);
            ObjectShelf shelf = world.Shelf;
            ObjectFilterBar bar = shelf.Filters;
            string[] Names() => [.. shelf.Found.Select(item => item.Name)];
            string[] Lines() => [.. shelf.Folders.Lines.Select(line => $"{line.Name} {line.Count}")];
            void Click(Control on, double x, Window at)
            {
                Point to = on.TranslatePoint(new Point(x, on.Bounds.Height / 2), at)!.Value;
                at.MouseMove(to);
                at.MouseDown(to, MouseButton.Left);
                at.MouseUp(to, MouseButton.Left);
                TestWait.Pump(30);
            }
            ObjectFilterRow Row(ObjectFilterButton button, string name) => button.Rows!.All.Single(row => row.Label == name);
            void Choose(ObjectFilterButton button, string name) => Click(Row(button, name), 60, (Window)TopLevel.GetTopLevel(button.Rows!)!);
            string[] Counts(ObjectFilterButton button) => [.. button.Rows!.All.Select(row => $"{row.Label} {row.Counted}")];

            // By size: the palms are the large ones. The counts in the folders are of what's left.
            Click(bar.BySize, 20, window);
            Assert.Equal([0, 3, 2, 0, 0], bar.BySize.Rows!.All.Select(row => int.Parse(row.Counted!)));
            bar.BySize.Rows.All[2].Turn();
            Assert.Equal(["prop_palm_01", "prop_palm_02"], Names());
            Assert.Equal(["All objects 2", "Favourites 0", "Nature 2"], Lines());
            Assert.NotNull(bar.BySize.Says);
            bar.BySize.Rows.All[1].Turn();
            Assert.Equal(5, Names().Length);
            Assert.Contains("–", bar.BySize.Says);
            bar.BySize.Toggle();
            TestWait.Pump(30);
            // Its cross lets go of it.
            Click(bar.BySize, bar.BySize.Bounds.Width - 12, window);
            Assert.Equal((null, true), (bar.BySize.Says, bar.Filter.IsEmpty));

            // By what they have.
            Click(bar.ByTrait, 20, window);
            Choose(bar.ByTrait, "Pieces that break or move");
            Assert.Equal("prop_broken_sign", Assert.Single(shelf.Found).Name);
            Choose(bar.ByTrait, "Lights");
            Assert.Equal("No object gets through the filters", shelf.Nothing);
            bar.ByTrait.Toggle();
            TestWait.Pump(30);
            bar.Clear();
            Assert.Equal((5, null), (Names().Length, shelf.Nothing));

            // By where they're from, each update by itself or all of them at once.
            Click(bar.BySource, 20, window);
            Assert.Equal(["Base game props 2", "DLC 3", "Heists 2", "Bikers 1"], Counts(bar.BySource));
            Choose(bar.BySource, "Bikers");
            Assert.Equal(["prop_bench_01", "prop_bench_02", "prop_palm_01", "prop_palm_02"], Names());
            Assert.Null(Row(bar.BySource, "DLC").IsOn());
            // What's left out is still counted, to know what it would bring.
            Assert.Equal("Bikers 1", Counts(bar.BySource)[3]);
            Assert.Equal("2 sources", bar.BySource.Says);
            Row(bar.BySource, "Heists").Only!();
            Assert.Equal(("Heists", 2), (bar.BySource.Says, Names().Length));
            Assert.True(Row(bar.BySource, "Heists").IsOnly!());
            Row(bar.BySource, "DLC").Only!();
            Assert.Equal(("DLC", 3), (bar.BySource.Says, Names().Length));
            Row(bar.BySource, "DLC").Only!();
            Assert.Null(bar.BySource.Says);
            Choose(bar.BySource, "DLC");
            Assert.Equal(("Base game props", 2), (bar.BySource.Says, Names().Length));
            bar.BySource.Toggle();
            TestWait.Pump(30);

            // With something looked for too; and the button in the empty shelf lets go of the filters.
            shelf.Search.Text = "palm";
            Assert.Equal("Nothing called “palm” gets through the filters", shelf.Nothing);
            bar.Clear();
            Assert.Equal(["prop_palm_01", "prop_palm_02"], Names());

            // With little room, the count goes first and then their names.
            Assert.False(bar.BySize.Compact);
            window.Width = 620;
            TestWait.Pump(50);
            Assert.True(bar.TranslatePoint(new Point(bar.Bounds.Width, 0), shelf)!.Value.X <= shelf.Bounds.Width);
            window.Close();
        }
        finally
        {
            Stocked.Places = false;
        }
    }

    [AvaloniaFact]
    public void The_switch_over_the_folders_puts_them_by_type_or_by_source_in_every_world()
    {
        WorldToolSettings.Objects = true;
        Stocked.BySource = true;
        try
        {
            var (window, _, world) = Open(["prop_bench_01", "prop_palm_01"], out _);
            ObjectShelf shelf = world.Shelf;
            string[] Lines() => [.. shelf.Folders.Lines.Select(line => line.Name)];
            Assert.True(shelf.Sorting.IsVisible);
            Assert.Equal(["All objects", "Favourites", "Street", "Nature"], Lines());
            shelf.Folders.Pick(shelf.Folders.Lines[2]);
            Point source = shelf.Sorting.TranslatePoint(new Point(shelf.Sorting.Bounds.Width - 20, 12), window)!.Value;
            window.MouseDown(source, MouseButton.Left);
            window.MouseUp(source, MouseButton.Left);
            Assert.True(WorldToolSettings.ObjectsBySource);
            Assert.Equal(["All objects", "Favourites", "DLC"], Lines());
            // The one picked isn't there: every object, as it says.
            Assert.Equal((null, 1, 2), (shelf.Folders.Picked, shelf.Sorting.SelectedIndex, shelf.Found.Count));
            // Changed from another world's shelf.
            WorldToolSettings.ObjectsBySource = false;
            Assert.Equal(["All objects", "Favourites", "Street", "Nature"], Lines());
            Assert.Equal(0, shelf.Sorting.SelectedIndex);
            window.Close();
        }
        finally
        {
            Stocked.BySource = WorldToolSettings.ObjectsBySource = false;
        }
    }

    [AvaloniaFact]
    public void A_folder_inside_another_opens_too_and_those_of_the_same_name_open_apart()
    {
        static WorldObjectFolder Of(string name, params WorldObjectFolder[] inside) => new(name, inside, []);
        IReadOnlyList<WorldObjectFolder> Made() => [Of("DLC", Of("Heists", Of("Signs"), Of("Nature")), Of("Lowriders", Of("Signs"))), Of("Signs", Of("Road signs"))];
        var tree = new ObjectFolderTree();
        var window = new Window { Width = 220, Height = 400, Content = tree };
        window.Show();
        string[] Lines() => [.. tree.Lines.Skip(2).Select(line => new string('-', line.Depth) + line.Name)];
        ObjectFolderLine Line(string path) => tree.Lines.Single(line => line.Path == path);
        tree.Show(Made(), 0, Of("Favourites"));
        tree.Toggle(Line("DLC"));
        tree.Toggle(Line("DLC/Heists"));
        Assert.Equal(["DLC", "-Heists", "--Signs", "--Nature", "-Lowriders", "Signs"], Lines());
        // Each further in than the one it's in.
        TestWait.Pump(50);
        double Across(string path) => tree.Rows.Single(row => row.Line == Line(path)).GetVisualDescendants().OfType<TextBlock>().First(text => text.Text == Line(path).Name).TranslatePoint(default, tree)!.Value.X;
        Assert.Equal((16, 16), (Across("DLC/Heists") - Across("DLC"), Across("DLC/Heists/Signs") - Across("DLC/Heists")));

        // The folders made again, the same are open and the same one is picked.
        tree.Pick(Line("DLC/Heists/Signs"));
        IReadOnlyList<WorldObjectFolder> again = Made();
        tree.Show(again, 0, Of("Favourites"));
        Assert.Equal(["DLC", "-Heists", "--Signs", "--Nature", "-Lowriders", "Signs"], Lines());
        Assert.Same(again[0].Folders[0].Folders[0], tree.Picked);

        // Closed two folders over the one picked, it's picked in its place; opened, those in it are as they were.
        tree.Toggle(Line("DLC"));
        Assert.Equal(["DLC", "Signs"], Lines());
        Assert.Equal("DLC", tree.Picked!.Name);
        tree.Toggle(Line("DLC"));
        Assert.Equal(["DLC", "-Heists", "--Signs", "--Nature", "-Lowriders", "Signs"], Lines());
        window.Close();
    }

    [AvaloniaFact]
    public void Its_search_finds_objects_the_keys_go_through_them_and_Enter_places_the_one_picked()
    {
        WorldToolSettings.Objects = true;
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
        Assert.Equal("No object or category is called “nothing like it”", shelf.Nothing);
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
        WorldObject? placed = null;
        shelf.PlaceRequested += item => placed = item;
        window.KeyPressQwerty(PhysicalKey.Enter, RawInputModifiers.None);
        Assert.Same(shelf.Picked, placed);
        shelf.Open(shelf.Picked!);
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
        WorldToolSettings.Objects = true;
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
        Assert.Equal(["Open model", "Show model in Files", "Add to favourites", "Copy name"], items.Select(item => item.Text));
        Assert.All(items, item => Assert.True(item.IsEnabled));
        items[3].Trigger();
        Assert.Equal("prop_bench_01", Clipboard.Text);
        // One whose model isn't there has no picture, and nothing to open.
        TestWait.Until(() => shelf.PictureOf(broken.Item!).None, "the picture it can't have", 20_000);
        shelf.OpenMenu(broken.Item!, new Point(10, 10));
        TestWait.Pump(50);
        items = [.. world.Menu!.GetVisualDescendants().OfType<PartsPanel.MenuRowItem>()];
        Assert.Equal([false, false, true, true], items.Select(item => item.IsEnabled));
        window.Close();
    }

    [AvaloniaFact]
    public void The_icons_on_a_picture_say_what_its_model_is_and_carries()
    {
        TestGpu.Device();
        WorldToolSettings.Objects = true;
        var (window, _, world) = Open(["prop_bench_01", "prop_palm_01", "prop_sign_01", "prop_broken_01"], out _);
        ObjectShelf shelf = world.Shelf;
        ObjectTile Tile(string name) => shelf.Tiles.Single(tile => tile.Item!.Name == name);
        // The kind at once, the rest once the model's read.
        TestWait.Until(() => shelf.Tiles.All(tile => tile.HasPicture || shelf.PictureOf(tile.Item!).None), "the pictures", 20_000);
        TestWait.Pump(50);
        Assert.Equal(["Drawable"], Tile("prop_bench_01").Marks.Said);
        Assert.Equal(["Drawable", "Embedded collision"], Tile("prop_palm_01").Marks.Said);
        Assert.Equal(["Drawable", "Embedded collision", "2 lights"], Tile("prop_sign_01").Marks.Said);
        Assert.Equal(["Fragment: can break or move"], Tile("prop_broken_01").Marks.Said);

        // Each says so when it's pointed at.
        WindowToolTip.Attach();
        foreach (Control mark in Tile("prop_sign_01").Marks.Children)
        {
            window.MouseMove(mark.TranslatePoint(new Point(9, 9), window)!.Value);
            string says = ((ObjectMark)mark).Says;
            TestWait.Until(() => WindowToolTip.ShownText == says, $"the tooltip that says {says}");
        }

        // In the bottom left corner, and in no one's way: a click there is on the object.
        ObjectTile palm = Tile("prop_palm_01");
        Point corner = palm.Marks.TranslatePoint(new Point(0, palm.Marks.Bounds.Height), palm)!.Value;
        Assert.InRange(corner.X, 0, 14);
        double foot = palm.GetVisualDescendants().OfType<ObjectPictureFrame>().Single().Bounds.Bottom;
        Assert.InRange(corner.Y, foot - 10, foot + 4);
        Point at = palm.Marks.TranslatePoint(new Point(9, 9), window)!.Value;
        window.MouseDown(at, MouseButton.Left);
        window.MouseUp(at, MouseButton.Left);
        Assert.Equal("prop_palm_01", shelf.Picked!.Name);
        window.Close();
    }

    [AvaloniaFact]
    public void The_star_on_a_picture_keeps_its_object_in_the_favourites_folder()
    {
        WorldToolSettings.Objects = true;
        var (window, _, world) = Open(["prop_bench_01", "prop_bench_02", "prop_palm_01"], out _);
        ObjectShelf shelf = world.Shelf;
        bool placed = false;
        shelf.PlaceRequested += _ => placed = true;
        ObjectTile Tile(string name) => shelf.Tiles.Single(tile => tile.Item!.Name == name);
        ObjectFolderLine Line() => shelf.Folders.Lines.Single(line => line.Favourites);
        void Star(string name)
        {
            Point at = Tile(name).Star.TranslatePoint(new Point(14, 14), window)!.Value;
            window.MouseDown(at, MouseButton.Left);
            window.MouseUp(at, MouseButton.Left);
            TestWait.Pump(50);
        }
        Assert.Equal(("Favourites", 0, false), (Line().Name, Line().Count, Tile("prop_palm_01").Star.On));
        shelf.Folders.Pick(Line());
        Assert.StartsWith("No favourites yet", shelf.Nothing);
        shelf.Folders.Pick(shelf.Folders.Lines[0]);
        TestWait.Pump(50);

        // In the picture's top left corner; a click there only stars it.
        Point corner = Tile("prop_palm_01").Star.TranslatePoint(default, Tile("prop_palm_01"))!.Value;
        Assert.True(corner.X < 10 && corner.Y < 10);
        Ui.Motion.ReducedOverride = true;
        Star("prop_palm_01");
        Assert.False(Tile("prop_palm_01").Star.Popping);
        // With animations on, it pops as it fills, and is at rest after; emptied, it only empties.
        Ui.Motion.ReducedOverride = false;
        try
        {
            Star("prop_bench_02");
            Assert.True(Tile("prop_bench_02").Star.Popping);
            TestWait.Until(() => !Tile("prop_bench_02").Star.Popping, "the star at rest");
            Star("prop_bench_02");
            Assert.Equal((false, false), (Tile("prop_bench_02").Star.On, Tile("prop_bench_02").Star.Popping));
            Star("prop_bench_02");
        }
        finally
        {
            TestMotion.Restore();
        }
        Assert.Equal((false, null, 2, true, false), (placed, shelf.Picked, Line().Count, Tile("prop_palm_01").Star.On, Tile("prop_bench_01").Star.On));
        Assert.Equal(["prop_bench_02", "prop_palm_01"], ObjectFavourites.Of("gta5").Order());

        // Taken away while they're shown, it goes at once.
        shelf.Folders.Pick(Line());
        TestWait.Pump(50);
        Assert.Equal(["prop_bench_02", "prop_palm_01"], shelf.Found.Select(item => item.Name));
        Assert.Equal("2 objects", shelf.Counted);
        Star("prop_bench_02");
        Assert.Equal((1, "Favourites", "1 object"), (Line().Count, shelf.Folders.Picked!.Name, shelf.Counted));
        Assert.Equal("prop_palm_01", Assert.Single(shelf.Tiles).Item!.Name);
        Star("prop_palm_01");
        Assert.Empty(shelf.Tiles);
        Assert.StartsWith("No favourites yet", shelf.Nothing);
        window.Close();
    }

    [AvaloniaFact]
    public void One_taken_from_the_favourites_far_down_them_leaves_the_rest_where_they_are()
    {
        WorldToolSettings.Objects = true;
        AppSettings.SetStringList($"{ObjectFavourites.Key}/gta5", Many);
        var (window, _, world) = Open(Many, out _);
        ObjectShelf shelf = world.Shelf;
        ScrollViewer scroller = shelf.Tiles[0].GetVisualAncestors().OfType<ScrollViewer>().First();
        shelf.Folders.Pick(shelf.Folders.Lines.Single(line => line.Favourites));
        shelf.Pick(shelf.Found[120]);
        TestWait.Pump(100);
        double at = scroller.Offset.Y;
        Assert.True(at > 500);
        WorldObject gone = shelf.Picked!;
        int before = shelf.Found.Count;
        shelf.ToggleFavourite(gone);
        TestWait.Pump(100);
        Assert.Equal((before - 1, null), (shelf.Found.Count, shelf.Picked));
        Assert.DoesNotContain(gone, shelf.Found);
        Assert.Equal(at, scroller.Offset.Y, 1);
        Assert.Contains(shelf.Tiles, tile => ReferenceEquals(tile.Item, shelf.Found[120]));
        window.Close();
    }

    [AvaloniaFact]
    public void A_world_whose_objects_arent_listed_has_no_shelf()
    {
        WorldToolSettings.Objects = true;
        var (window, _, world) = Open([], out _);
        Assert.False(world.BrowserOverlay.IsWanted);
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
        IEnumerable<string> Names(string text) => WorldObjectSearch.Find(objects, WorldObjectSearch.Words(text)).Select(item => item.Name);
        Assert.Equal(["prop_palm_fan", "palm_big", "prop_pot_palm", "dt1_palm_row", "plant_palm_01", "ap1_repalmed"], Names("palm"));
        Assert.Equal(["prop_palm_fan"], Names(" PALM  fan "));
        Assert.Equal(["prop_bench", "prop_palm_fan", "prop_pot_palm", "ap1_repalmed", "dt1_palm_row", "palm_big", "plant_palm_01"], Names(""));
        Assert.Equal(["prop_palm_fan"], Names("prop_palm"));
    }

    [Fact]
    public void Objects_are_found_by_what_they_are_too_the_deepest_folder_called_by_it()
    {
        WorldObject[] objects = [.. new[] { "prop_couch_01", "v_sofa_02", "prop_gate_01", "prop_shutter_01", "prop_dumpster", "ap1_cabin", "prop_isofast" }.Select((name, i) => new WorldObject((uint)i, name, default, 1))];
        WorldObjectFolder Of(string name, int[] these, params WorldObjectFolder[] inside) => new(name, inside, [.. these.Select(at => objects[at])]);
        WorldObjectFolder[] folders =
        [
            Of("Furniture", [0, 1], new WorldObjectFolder("Sofas", [], [objects[0], objects[1]]) { Words = ["couches", "sillones"] }),
            Of("Doors and gates", [2, 3], Of("Garage doors", [3]), Of("Gates", [2])),
            Of("Bins", [4], Of("Street bins", []), Of("Dumpsters", [4])),
        ];
        IEnumerable<string> Names(string text)
        {
            string[] words = WorldObjectSearch.Words(text);
            return WorldObjectSearch.Find(objects, words, [.. words.Select(word => WorldObjectSearch.Look(folders, word))]).Select(item => item.Name);
        }
        // Those with it in their names, then those that are it, then those with it by chance.
        Assert.Equal(["v_sofa_02", "prop_couch_01", "prop_isofast"], Names("sofa"));
        // By the other words it goes by, in any number, with no need of the accent.
        Assert.Equal(["prop_couch_01", "v_sofa_02"], Names("couch"));
        Assert.Equal(["prop_couch_01", "v_sofa_02"], Names("Sillón"));
        // The garage doors, not the gates beside them; and all the bins, being called just that.
        Assert.Equal(["prop_shutter_01"], Names("door"));
        Assert.Equal(["prop_dumpster", "ap1_cabin"], Names("bin"));
        // Each word by its name or by what it is.
        Assert.Equal(["prop_couch_01"], Names("sofa 01"));
        Assert.Equal(["Furniture"], WorldObjectSearch.Look(folders, "sofa").Over);
        // The start of a word, all of a short one.
        Assert.Equal([0, -1, 7, 0, -1], new[] { WorldObjectSearch.At("Sofas", "sof"), WorldObjectSearch.At("Cabins", "bin"), WorldObjectSearch.At("Garage doors", "door"), WorldObjectSearch.At("TVs", "tv"), WorldObjectSearch.At("Tvshow", "tv") });
    }
}
