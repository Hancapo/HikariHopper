using System.Diagnostics;
using System.Numerics;
using System.Runtime.CompilerServices;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.VisualTree;
using CommonFury.Numerics;
using FiveFury;
using FiveFury.Ymap;
using HikariHopper.Core;
using HikariHopper.Games.Gta5;
using HikariHopper.Games.Gta5.Rendering;
using HikariHopper.Games.Gta5.World;
using HikariHopper.Rendering;
using HikariHopper.Rendering.World;
using HikariHopper.ViewModels;
using HikariHopper.Views;
using HikariHopper.Views.Controls;

namespace HikariHopper.Tests;

/// <summary>The maps the user makes: objects placed in the world, kept in maps, saved as YMAPs.</summary>
[Collection(ExplorerCollection.Name)]
public sealed class MapEditingTests : ExplorerTestBase
{
    private static readonly WorldObject Bench = new(0x1234, "prop_bench", new WorldAssetKey(2, 2), 2) { Center = new(0, 0, 1), Distance = 60 };
    private static readonly WorldObject Bin = new(0x5678, "prop_bin", new WorldAssetKey(3, 3), 1) { Distance = 40, FixedSize = true };

    private static MapEdits Edits() => new(GameCatalog.Edition(Gta5Game.Legacy)!);

    private static Matrix4x4 At(float x, float y, float z, float degrees = 0) =>
        Matrix4x4.CreateRotationZ(degrees * MathF.PI / 180) * Matrix4x4.CreateTranslation(x, y, z);

    private static PlacedObject Put(MapEdits edits, EditedMap map, WorldObject item, Matrix4x4 at)
    {
        PlacedObject placed = edits.Make(item, at);
        edits.Add(map, placed);
        return placed;
    }

    [Fact]
    public void A_map_is_changed_until_it_s_saved_and_empty_again_only_if_it_has_a_file()
    {
        MapEdits edits = Edits();
        EditedMap first = edits.New(), second = edits.New();
        Assert.Equal(["new_map", "new_map_2"], edits.Maps.Select(map => map.Name));
        Assert.Same(second, edits.Current);
        Assert.Equal(0, edits.Unsaved);
        PlacedObject bench = Put(edits, first, Bench, At(1, 2, 3));
        Assert.True(first.Changed);
        Assert.Same(bench, edits.Find(bench.Node));
        Assert.Same(first, edits.MapOf(bench));
        // Never saved and empty again, there's nothing to save.
        Assert.Equal(0, edits.Remove(bench));
        Assert.False(first.Changed);
        edits.Add(first, bench);
        edits.Saved(first, "first.ymap");
        Assert.Equal(0, edits.Unsaved);
        edits.Move(bench, At(1, 2, 4));
        Assert.True(first.Changed);
        edits.Saved(first, "first.ymap");
        edits.Remove(bench);
        Assert.True(first.Changed);

        Assert.Equal("Use a to z, 0 to 9 and _ only", edits.NameProblem(first, "My map"));
        Assert.Equal("Another map has this name", edits.NameProblem(first, "new_map_2"));
        Assert.False(edits.Rename(first, "new_map_2"));
        Assert.True(edits.Rename(first, "park"));
        Assert.Equal("park", first.Name);
        Assert.Null(first.File);
        edits.Close(second);
        Assert.Same(first, edits.Current);
    }

    [Theory]
    [InlineData(GameTarget.Legacy)]
    [InlineData(GameTarget.Enhanced)]
    public void A_map_reads_back_with_its_objects_where_they_stand(GameTarget target)
    {
        MapEdits edits = Edits();
        EditedMap map = edits.New("park");
        Matrix4x4[] stands =
        [
            At(195, -1030, 29), At(1, 2, 3, 90), At(1, 2, 3, 180), At(1, 2, 3, -135), At(1, 2, 3, 5),
            // Leaning by a degree, and by a lot; and larger than it is.
            Matrix4x4.CreateRotationX(MathF.PI / 180) * At(4, 5, 6, 40),
            Matrix4x4.CreateRotationY(1.2f) * At(4, 5, 6, 250),
            Matrix4x4.CreateScale(2, 2, 3) * At(7, 8, 9, 30),
        ];
        foreach (Matrix4x4 at in stands)
            Put(edits, map, Bench, at);
        Put(edits, map, Bin, At(20, 0, 0, 60));

        Ymap read = Ymap.Read(GtaMapWriter.Write(map, target));
        Assert.Equal(new CommonFury.Hashing.Hash32("park").Value, read.Name.Value);
        Assert.Equal(stands.Length + 1, read.Entities.Count);
        Assert.Equal("EntitiesHd", read.ContentFlags.ToString());
        for (int i = 0; i < stands.Length; i++)
        {
            var entity = Assert.IsType<EntityDef>(read.Entities[i]);
            Assert.Equal(0x1234u, entity.ArchetypeName.Value);
            Assert.Equal(YmapLodLevel.OrphanHd, entity.LodLevel);
            Assert.Equal(60, entity.LodDistance);
            Assert.Equal((255, 255), (entity.AmbientOcclusionMultiplier, entity.ArtificialAmbientOcclusion));
            Assert.Equal(EntityParentKind.None, entity.Parent.Kind);
            // As the game reads it, it stands as it did.
            Quaternion rotation = FiveFury.Numerics.GtaMath.DecodeEntityRotation(entity.Rotation, entity.Flags.HasFlag(YmapEntityFlags.FullMatrix), animated: false);
            Matrix4x4 now = TransformMath.CreateTrs(entity.Position, rotation, new Vector3(entity.ScaleXY, entity.ScaleXY, entity.ScaleZ));
            foreach (Vector3 corner in new[] { Vector3.Zero, Vector3.UnitX, Vector3.UnitY, Vector3.UnitZ })
                Assert.True(Vector3.Distance(Vector3.Transform(corner, stands[i]), Vector3.Transform(corner, now)) < .002f, $"{i}: {stands[i]} became {now}");
        }
        Assert.Equal(read.Entities.Count, read.Entities.Cast<EntityDef>().Select(entity => entity.Guid).Distinct().Count());
        // The bin's sphere at one end, the bench by the square at the other; seen from as far as its objects are.
        Assert.True(read.EntityExtents.Maximum.X >= 197 && read.EntityExtents.Minimum.Y <= -1032);
        Assert.True(read.StreamingExtents.Maximum.X >= 197 + 60);
    }

    [Fact]
    public void An_object_the_game_keeps_at_its_own_size_isnt_scaled()
    {
        PlacedObject bin = Edits().Make(Bin, At(0, 0, 0)), bench = Edits().Make(Bench, At(0, 0, 0));
        Matrix4x4 large = Matrix4x4.CreateScale(2) * At(1, 2, 3, 90);
        Assert.Equal(large, bench.Allowed(large));
        Matrix4x4 kept = bin.Allowed(large);
        Assert.True(Vector3.Distance(Vector3.Transform(Vector3.UnitX, kept), new Vector3(1, 3, 3)) < .001f);
    }

    [Fact]
    public void Undo_forgets_what_was_done_to_a_map_closed()
    {
        MapEdits edits = Edits();
        EditedMap kept = edits.New(), closed = edits.New();
        var history = new WorldEditHistory();
        foreach (EditedMap map in new[] { kept, closed })
        {
            PlacedObject placed = Put(edits, map, Bench, At(0, 0, 0));
            history.Add(new WorldEdit(placed.Node, -1, null, placed.Transform) { Kind = WorldEditKind.Placed, Own = (map, placed, 0) });
        }
        edits.Close(closed);
        history.Keep(edits.Maps);
        Assert.Same(kept, history.Undo()!.Own!.Value.Map);
        Assert.False(history.CanUndo);
    }

    // ---------------- In the renderer ----------------

    // A world of one large triangle facing the camera, whose index reads the same for every model.
    private sealed class Wall(string root, WorldLodGraph lod, params WorldObject[] objects) : WorldIndex(root, 1, lod)
    {
        public override GameModule Module => GameCatalog.Modules[0];

        public override IReadOnlyList<WorldObject> Objects => objects;

        public override WorldAsset LoadAsset(WorldAssetKey key)
        {
            FiveFury.Drawables.Drawable drawable = FiveFury.Ydr.Ydr.Read(TestDrawables.Triangle()).Drawable;
            return GtaWorldAssets.From(key, GtaScene.Build(drawable, []), [drawable]);
        }

        public override Func<WorldLodNode, CancellationToken, WorldLodNode>? CreateGrass() => null;

        public override WorldFile? Locate(uint hash, byte extension) => null;

        public override WorldEnvironment CreateEnvironment() => WorldEnvironment.None;

        public override string NameOf(uint hash) => hash.ToString("X8");
    }

    private static HikariHopper.Gpu.Texture Target(GpuDevice gpu, ViewportRenderer renderer)
    {
        renderer.Resize(64, 48);
        renderer.WorldShown = true;
        renderer.SetTime(13);
        renderer.Camera.Frame(new Vector3(0, -5, 1), 20);
        renderer.Camera.Free = true;
        renderer.Camera.Place(new Vector3(0, -5, 1), -MathF.PI / 2, 0);
        return gpu.Device.CreateTexture(new HikariHopper.Gpu.TextureDescriptor
        {
            Usage = HikariHopper.Gpu.TextureUsage.RenderAttachment,
            Dimension = HikariHopper.Gpu.TextureDimension.D2,
            Size = new HikariHopper.Gpu.Extent3D(64, 48, 1),
            Format = renderer.PresentFormat,
            MipLevelCount = 1,
            SampleCount = 1,
        });
    }

    [Fact]
    public void A_placed_object_streams_in_with_the_world_and_the_surface_under_a_pixel_is_found_without_the_one_carried()
    {
        GpuDevice gpu = TestGpu.Device();
        lock (gpu.Gate)
        {
            using var renderer = new ViewportRenderer(gpu);
            HikariHopper.Gpu.Texture target = Target(gpu, renderer);
            HikariHopper.Gpu.TextureView view = target.CreateView();
            // The world's own, ten times its size, ten metres on.
            static Matrix4x4 Standing(float size, float y) =>
                Matrix4x4.CreateScale(size) * Matrix4x4.CreateRotationX(MathF.PI / 2) * Matrix4x4.CreateTranslation(-size / 4, y, 1 - size / 4);
            Matrix4x4 wall = Standing(20, 10);
            var node = new WorldLodNode(new WorldEntityId(1, 0), null, new WorldAssetKey(1, 2), wall, new Vector3(0, 10, 0), 60, 1000, 0, 0);
            using var streamer = new WorldStreamer(new Wall(Path.GetTempPath(), new WorldLodGraph([node])));
            void Frames(Func<bool> done, string what)
            {
                var clock = Stopwatch.StartNew();
                while (!done())
                {
                    Assert.True(clock.Elapsed < TimeSpan.FromSeconds(30), $"Timed out waiting for {what}.");
                    streamer.Update(renderer, .1f, 13);
                    renderer.RenderTo(view);
                    Thread.Sleep(1);
                }
            }
            // Just off the middle, where they're all whole.
            const int x = 34, y = 20;
            Frames(() => renderer.IsWorldReady(node.Asset) && renderer.PickWorldAt(x, y) is not null, "the wall");
            Vector3? Surface(WorldLodNode? except)
            {
                Assert.True(renderer.AskWorldSurface(x, y, except));
                Assert.False(renderer.AskWorldSurface(x, y, except));
                Vector3? found = null;
                Frames(() => renderer.TakeWorldSurface(out found), "the surface");
                return found;
            }
            // The wall is flat at ten metres, fifteen from the eye.
            Vector3 onWall = Assert.NotNull(Surface(null));
            Assert.InRange(onWall.Y, 9.98f, 10.02f);
            (Vector3 eye, Vector3 direction) = renderer.Camera.Ray(x, y, 64, 48);
            Assert.True(Vector3.Cross(Vector3.Normalize(onWall - eye), direction).Length() < .001f);

            // One carried in front of it: drawn, but what's behind it is what's found.
            MapEdits edits = Edits();
            Matrix4x4 near = Standing(4, 2);
            PlacedObject carried = edits.Make(Bench, Matrix4x4.CreateTranslation(0, 0, -5000));
            streamer.SetPlaced([], carried.Node);
            renderer.MoveWorldPlacement(carried.Node, -1, near);
            Frames(() => renderer.PickWorldAt(x, y)?.Node == carried.Node, "the one carried");
            Assert.InRange(Surface(null)!.Value.Y, 1.98f, 2.02f);
            Assert.InRange(Surface(carried.Node)!.Value.Y, 9.98f, 10.02f);

            // Placed, it stays; a second of the same model beside it is left where it is as the first is moved.
            PlacedObject other = edits.Make(Bench, Matrix4x4.CreateTranslation(0, 0, -5000));
            renderer.MoveWorldPlacement(other.Node, -1, near);
            streamer.SetPlaced([(carried.Node, near), (other.Node, near)], null);
            Frames(() => renderer.PickWorldAt(x, y) is not null && renderer.WorldDrawnCount == 3, "both");
            Matrix4x4 aside = Standing(4, 1);
            renderer.MoveWorldPlacement(carried.Node, -1, aside);
            Assert.Equal(near, renderer.WorldTransformOf(other.Node, -1));
            Frames(() => renderer.PickWorldAt(x, y)?.Node == carried.Node, "the one moved nearer");

            // Farther than it's seen from, it isn't drawn; taken away, nor is it.
            Vector3 far = new(0, 500, 0);
            renderer.MoveWorldPlacement(other.Node, -1, Matrix4x4.CreateTranslation(far));
            streamer.SetPlaced([(other.Node, Matrix4x4.CreateTranslation(far))], null);
            Frames(() => renderer.WorldDrawnCount == 1 && renderer.PickWorldAt(x, y)?.Node.Placed == false, "the wall alone");
            target.Destroy();
        }
    }

    // ---------------- In the world view ----------------

    [UnsafeAccessor(UnsafeAccessorKind.Field, Name = "renderer")]
    private static extern ref ViewportRenderer? Renderer(ViewportHost host);

    private ExplorerSession? session;

    private (MainWindow Window, ExplorerViewModel Tab, WorldView World) Open()
    {
        GameWorld.Builder = (root, _, _, _, _) => new Wall(root, new WorldLodGraph([]), Bench, Bin);
        session = new ExplorerSession();
        var window = new MainWindow { Width = 1360, Height = 840 };
        session.Attach(window);
        window.Show();
        ExplorerViewModel tab = session.Tabs.ActiveBridge;
        tab.OpenGame(MakeGame("Grand Theft Auto V"));
        Settle(session.Tabs);
        tab.ShowWorld();
        TestWait.Until(() => tab.WorldReady, "the world's index");
        TestWait.Pump((int)WorldView.SettleTime.TotalMilliseconds + 100);
        return (window, tab, window.GetVisualDescendants().OfType<WorldView>().First());
    }

    private static T Find<T>(Window window) where T : Avalonia.Visual => window.GetVisualDescendants().OfType<T>().First();

    [AvaloniaFact]
    public void An_object_picked_on_the_shelf_is_placed_undone_deleted_and_saved()
    {
        var (window, tab, world) = Open();
        GpuDevice gpu = TestGpu.Device();
        lock (gpu.Gate)
        {
            using var renderer = new ViewportRenderer(gpu);
            Renderer(world.Viewport) = renderer;
            NavigationBar address = Find<NavigationBar>(window);
            Assert.False(world.MapsPanel.IsVisible);
            // The shelf brings the maps' panel.
            world.Shortcut('O');
            TestWait.Pump(50);
            Assert.True(world.MapsPanel.IsVisible);
            Assert.Null(world.Shelf.PlaceIn);
            Assert.False(address.MapsBox.IsVisible);

            // Nothing's placed until the pointer finds a surface; then in a map made for it.
            world.Shelf.Place(Bench);
            Assert.Same(Bench, world.Placing);
            Assert.True(world.HintOverlay.IsWanted);
            world.PlaceHere();
            Assert.Empty(tab.Maps!.Maps);
            world.CarryTo(new Vector3(1, 2, 3));
            world.PlaceHere();
            EditedMap map = Assert.Single(tab.Maps.Maps);
            PlacedObject bench = Assert.Single(map.Objects);
            Assert.Equal(new Vector3(1, 2, 3), bench.Transform.Translation);
            // Turned by the wheel, the next.
            Assert.True(world.Viewport.WheelTurned!(2));
            world.CarryTo(new Vector3(4, 5, 6));
            world.PlaceHere();
            Assert.Equal(10, 2 * MathF.Acos(map.Objects[1].Rotation.W) * 180 / MathF.PI, 1);
            world.StopPlacing();
            Assert.Null(world.Placing);
            Assert.False(world.HintOverlay.IsWanted);
            Assert.False(world.Viewport.WheelTurned!(1));
            TestWait.Pump(50);
            Assert.Equal(["new_map", "prop_bench", "prop_bench"], world.MapsPanel.Lines.Select(line => line.Object?.Item.Name ?? line.Map.Name));
            Assert.Equal("new_map", world.Shelf.PlaceIn);
            Assert.True(world.MapsPanel.Rows.First().Dotted);

            // Picked in the panel, it's picked in the world, and Delete takes it away; undo and redo go through all of it.
            world.MapsPanel.Click(world.MapsPanel.Lines[1], chevron: false, twice: false);
            Assert.Same(bench.Node, renderer.WorldPicked!.Node);
            Assert.True(world.Toolbar.Frame.IsEnabled);
            window.KeyPressQwerty(PhysicalKey.Delete, RawInputModifiers.None);
            Assert.Null(renderer.WorldPicked);
            Assert.DoesNotContain(bench, map.Objects);
            void Press(ChromeToolButton button) => button.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
            Press(world.Toolbar.Undo);
            Assert.Same(bench, map.Objects[0]);
            Press(world.Toolbar.Undo);
            Press(world.Toolbar.Undo);
            Assert.Empty(map.Objects);
            Assert.False(world.Toolbar.Undo.IsEnabled);
            Assert.False(address.MapsBox.IsVisible);
            Press(world.Toolbar.Redo);
            Press(world.Toolbar.Redo);
            Assert.Equal(2, map.Objects.Count);

            // Renamed in its row.
            world.MapsPanel.Rename(map);
            TestWait.Pump(50);
            FlatTextField field = world.MapsPanel.Rows.First().Field!;
            Assert.True(field.IsKeyboardFocusWithin);
            field.Text = "a-b";
            Assert.True(field.Invalid);
            window.KeyPressQwerty(PhysicalKey.Enter, RawInputModifiers.None);
            Assert.Equal("new_map", map.Name);
            field.Text = "Legion bench";
            window.KeyPressQwerty(PhysicalKey.Enter, RawInputModifiers.None);
            Assert.Equal("legion_bench", map.Name);
            Assert.Null(world.MapsPanel.Rows.First().Field);

            // Saved from the address row: to the folder asked for once.
            Assert.True(address.MapsBox.IsVisible);
            Assert.Equal("1 map changed", address.MapsText.Text);
            string folder = Directory.CreateDirectory(Path.Combine(tab.Provider.GamePath, "..", "my maps")).FullName;
            Press(address.SaveMapsButton);
            TestWait.Pump(20);
            Assert.True(map.Changed);
            Dialogs.Folders.Enqueue(folder);
            Press(address.SaveMapsButton);
            TestWait.Until(() => !map.Changed, "the map saved");
            string file = Path.Combine(folder, "legion_bench.ymap");
            Assert.Equal(file, map.File);
            Assert.Equal("Saved legion_bench to my maps", address.MapsText.Text);
            Assert.False(address.SaveMapsButton.IsVisible);
            Assert.Equal(2, Ymap.Read(File.ReadAllBytes(file)).Entities.Count);
            Assert.Equal([file], Directory.GetFiles(folder));

            // Saved again it's written over; another map of a name that's there isn't.
            tab.Maps.Move(bench, At(0, 0, 0));
            Assert.True(tab.SaveMaps().Wait(0) || !map.Changed || Wait(() => !map.Changed));
            File.WriteAllText(Path.Combine(folder, "other.ymap"), "mine");
            EditedMap other = tab.Maps.New("other");
            Put(tab.Maps, other, Bin, At(0, 0, 0));
            Task<bool> refused = tab.SaveMaps();
            TestWait.Until(() => refused.IsCompleted, "the save refused");
            Assert.False(refused.Result);
            Assert.StartsWith("other.ymap is already in my maps", address.MapsText.Text);
            Assert.Equal("mine", File.ReadAllText(Path.Combine(folder, "other.ymap")));
            Renderer(world.Viewport) = null;
            // Nothing unsaved is left for another test's window to ask about.
            foreach (EditedMap open in tab.Maps.Maps.ToArray())
                tab.Maps.Close(open);
        }
        window.Close();

        static bool Wait(Func<bool> done)
        {
            TestWait.Until(done, "the map saved again");
            return true;
        }
    }

    [AvaloniaFact]
    public void A_tab_with_a_map_not_saved_asks_before_it_closes_unless_another_has_the_same_game()
    {
        var (window, tab, _) = Open();
        EditedMap map = tab.Maps!.New("park");
        Put(tab.Maps, map, Bench, At(0, 0, 0));
        session!.Tabs.NewTab();
        ExplorerViewModel second = session.Tabs.ActiveBridge;
        second.OpenGame(tab.Provider.GamePath);
        Settle(session.Tabs);
        second.ShowWorld();
        TestWait.Pump(50);
        Assert.Same(tab.Maps, second.Maps);
        Assert.Equal(1, second.MapsUnsaved);
        // The other tab has the maps still.
        session.Tabs.CloseTab(session.Tabs.Tabs.IndexOf(second));
        TestWait.Until(() => session.Tabs.Tabs.Count == 1, "the tab closed");
        session.Tabs.NewTab();
        session.Tabs.CloseTab(session.Tabs.Tabs.IndexOf(tab));
        TestWait.Until(() => session.UnsavedPrompt is { IsOpen: true }, "the prompt about the map");
        UnsavedFile file = Assert.Single(session.UnsavedPrompt!.Files);
        Assert.Equal("park.ymap", file.Name);
        MapEdits maps = tab.Maps;
        session.UnsavedPrompt.FindControl<ChromeToolButton>("DiscardButton")!.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
        TestWait.Until(() => session.Tabs.Tabs.Count == 1 && !session.Tabs.Tabs.Contains(tab), "the tab closed");
        // Let go of, it isn't asked about again.
        Assert.Empty(maps.Maps);
        window.Close();
        Assert.False(window.IsVisible);
    }
}
