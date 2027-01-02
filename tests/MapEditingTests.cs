using System.Diagnostics;
using System.Numerics;
using System.Runtime.CompilerServices;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.VisualTree;
using Hikari;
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

namespace HikariHopper.Tests;

/// <summary>The maps the user makes: objects placed in the world, kept in maps, saved as YMAPs.</summary>
[Collection(ExplorerCollection.Name)]
public sealed partial class MapEditingTests : ExplorerTestBase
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
        Assert.Same(first, bench.Map);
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

        Ymap read = Ymap.Read(new GtaMapFormat(target).Write(map));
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
        // Of what was done to objects of both together, what was to the one kept is left.
        history.Add([.. edits.Maps.Select(map => new WorldEdit(map.Objects[0].Node, -1, null, At(1, 0, 0)) { Own = (map, map.Objects[0], -1) })]);
        edits.Close(closed);
        history.Keep(edits.Maps);
        Assert.Same(kept, Assert.Single(history.Undo()!).Own!.Value.Map);
        Assert.Same(kept, Assert.Single(history.Undo()!).Own!.Value.Map);
        Assert.False(history.CanUndo);
    }

    // ---------------- The game's maps ----------------

    private static uint Number(string name) => new CommonFury.Hashing.Hash32(name).Value;

    // Two of a game's maps: one of three objects, and the one of the low-detail model that stands in for the first two.
    private static (byte[] Area, byte[] Lod) GameMaps(GameTarget target)
    {
        EntityDef Entity(WorldObject item, float x) => new()
        {
            ArchetypeName = new CommonFury.Hashing.Hash32(item.Hash), Position = new Vector3(x, 0, 0), LodDistance = item.Distance, LodLevel = YmapLodLevel.OrphanHd, Guid = (uint)x + 1, TintValue = 3,
        };
        var lod = new Ymap { Name = new CommonFury.Hashing.Hash32("area_lod") };
        EntityDef far = Entity(Bench, 0);
        (far.LodLevel, far.NumberOfChildren, far.LodDistance, far.ChildLodDistance) = (YmapLodLevel.Lod, 2, 500, 60);
        lod.Entities.Add(far);
        var area = new Ymap { Name = new CommonFury.Hashing.Hash32("area"), Parent = lod.Name };
        foreach (float x in new[] { 0f, 10 })
        {
            EntityDef near = Entity(Bench, x);
            (near.LodLevel, near.Parent, near.Flags) = (YmapLodLevel.Hd, EntityParent.InParentMap(0), YmapEntityFlags.LodIsInParentMapData);
            area.Entities.Add(near);
        }
        area.Entities.Add(Entity(Bin, 20));
        area.CarGenerators.Add(new CarGenerator { Position = new Vector3(5, 5, 0), PerpendicularLength = 2 });
        foreach (Ymap map in new[] { area, lod })
        {
            map.RecalculateContentFlags();
            map.RecalculateExtents(entity => new Aabb3(entity.Position - Vector3.One, entity.Position + Vector3.One));
        }
        return (area.Write(target), lod.Write(target));
    }

    // A world of those two maps.
    private static Wall GameWorldOf(string root, GameTarget target)
    {
        var (area, lod) = GameMaps(target);
        WorldLodNode Node(string map, int index, WorldObject item, float x) => new(new WorldEntityId(Number(map), index), null, item.Asset,
            Matrix4x4.CreateTranslation(x, 0, 0), new Vector3(x, 0, 0) + item.Center, item.Radius, item.Distance, 0, 0);
        WorldLodNode far = Node("area_lod", 0, Bench, 0) with { Distance = 500, ChildDistance = 60, ExpectedChildren = 2 };
        return new Wall(root, new WorldLodGraph([far, Node("area", 0, Bench, 0) with { Parent = far.Id }, Node("area", 1, Bench, 10) with { Parent = far.Id }, Node("area", 2, Bin, 20)]), Bench, Bin)
        {
            Maps = { [Number("area")] = area, [Number("area_lod")] = lod },
        };
    }

    [Theory]
    [InlineData(GameTarget.Legacy)]
    [InlineData(GameTarget.Enhanced)]
    public void A_game_map_opened_keeps_all_but_what_was_changed(GameTarget target)
    {
        Wall world = GameWorldOf(Path.GetTempPath(), target);
        var format = new GtaMapFormat(target);
        MapEdits edits = Edits();
        EditedMap Open(string name)
        {
            byte[] data = world.ReadMap(Number(name))!;
            return edits.Open(name, data, format.Read(data, world.FindObject), world, Number(name), null);
        }
        EditedMap area = Open("area"), lod = Open("area_lod");
        Assert.Equal((false, false, false, true), (area.Changed, lod.Changed, area.KeepsOrder, lod.KeepsOrder));
        // Nothing changed, nothing's drawn differently.
        var (shown, hidden, _) = edits.Drawn();
        Assert.Empty(shown);
        Assert.Empty(hidden);
        PlacedObject first = area.Objects[0], second = area.Objects[1], bin = area.Objects[2];
        Assert.Same(world.Lod.Nodes[1], first.Node);
        Assert.Same(second, edits.Find(world.Lod.Nodes[2]));

        // One moved is drawn where it stands, in its own place's stead; put back, it's the world's again.
        edits.Move(second, At(10, 7, 0));
        (shown, hidden, _) = edits.Drawn();
        Assert.Same(second.Node, Assert.Single(shown).Node);
        Assert.Equal([second.Node.Id], hidden);
        edits.Move(second, second.Original);
        Assert.Empty(edits.Drawn().Hidden);
        edits.Move(second, At(10, 7, 0));

        // One taken away is counted no more by what stands in for it from afar, whose map is changed with it.
        Assert.Null(edits.KeptBecause(first));
        Assert.Equal(Number("area_lod"), MapEdits.ParentMap(first));
        int at = edits.Remove(first);
        Assert.True(lod.Changed);
        edits.Add(area, first, at);
        Assert.Empty(lod.ChildrenGone);
        edits.Remove(first);
        // It's gone from sight with the last of them.
        Assert.DoesNotContain(world.Lod.Nodes[0].Id, edits.Drawn().Hidden);
        at = edits.Remove(second);
        Assert.Contains(world.Lod.Nodes[0].Id, edits.Drawn().Hidden);
        var under = (EntityDef)Assert.Single(Ymap.Read(format.Write(lod)).Entities);
        Assert.Equal((0u, -1000f), (under.NumberOfChildren, under.Position.Z));
        edits.Add(area, second, at);
        Assert.StartsWith("prop_bench can't be deleted: it's what 2 other objects look like", edits.KeptBecause(lod.Objects[0]));
        Put(edits, area, Bin, At(100, 0, 0, 90));
        Assert.False(edits.Rename(area, "other"));

        Ymap now = Ymap.Read(format.Write(area)), nowLod = Ymap.Read(format.Write(lod));
        Assert.Equal([11u, 21u], now.Entities.Take(2).Cast<EntityDef>().Select(entity => entity.Guid));
        var moved = (EntityDef)now.Entities[0];
        Assert.Equal((new Vector3(10, 7, 0), 3u, EntityParentKind.ParentMap, 0), (moved.Position, moved.TintValue, moved.Parent.Kind, moved.Parent.Index));
        Assert.Equal(3, now.Entities.Count);
        Assert.Equal(new Vector3(100, 0, 0), ((EntityDef)now.Entities[2]).Position);
        Assert.Equal((Number("area"), Number("area_lod"), 1), (now.Name.Value, now.Parent.Value, now.CarGenerators.Count));
        // It holds what's been put in it, and what it did.
        Assert.True(now.EntityExtents.Maximum.X >= 101 && now.EntityExtents.Minimum.X <= -1 && now.StreamingExtents.Maximum.X >= 140);
        Assert.Equal(1u, ((EntityDef)Assert.Single(nowLod.Entities)).NumberOfChildren);

        // Saved, and opened from its file: in the place of the game's own.
        byte[] saved = format.Write(area);
        MapEdits again = Edits();
        EditedMap file = again.Open("area", saved, format.Read(saved, world.FindObject), world, Number("area"), "area.ymap");
        (shown, hidden, _) = again.Drawn();
        Assert.Equal(3, shown.Count);
        Assert.All(shown, one => Assert.True(one.Node.Placed));
        Assert.Contains(world.Lod.Nodes[1].Id, hidden);
        Assert.False(file.Changed);

        // Its low-detail models, which no list has, are known by the game's own of it.
        Wall unlisting = new(Path.GetTempPath(), world.Lod, Bin);
        byte[] far = world.ReadMap(Number("area_lod"))!;
        MapContents contents = format.Read(far, unlisting.FindObject);
        PlacedObject Far(MapContents? before) => Assert.Single(Edits().Open("area_lod", far, contents, unlisting, Number("area_lod"), "area_lod.ymap", before).Objects);
        Assert.False(Far(null).Known);
        Assert.True(Far(contents).Known);
        Assert.Equal((world.Lod.Nodes[0].Asset, 500f, 60f, 2), (Far(contents).Node.Asset, Far(contents).Node.Distance, Far(contents).Node.ChildDistance, Far(contents).Node.ExpectedChildren));

        // The world at another level, without that map: its objects are drawn on their own.
        edits.Show(new Wall(Path.GetTempPath(), new WorldLodGraph([world.Lod.Nodes[0]]), Bench, Bin));
        Assert.True(bin.Node.Placed);
        Assert.Same(bin, edits.Find(bin.Node));
        Assert.Same(world.Lod.Nodes[0], lod.Objects[0].Node);
    }

    [Theory]
    [InlineData(GameTarget.Legacy)]
    [InlineData(GameTarget.Enhanced)]
    public void What_a_map_says_of_an_object_is_changed_drawn_and_saved(GameTarget target)
    {
        Wall world = GameWorldOf(Path.GetTempPath(), target);
        var format = new GtaMapFormat(target);
        MapEdits edits = Edits();
        byte[] data = world.ReadMap(Number("area"))!;
        EditedMap area = edits.Open("area", data, format.Read(data, world.FindObject), world, Number("area"), null);
        PlacedObject first = area.Objects[0], second = area.Objects[1], bin = area.Objects[2];
        Assert.Equal((60f, 255, 255, 3u, "HD"), (first.Values.Distance, first.Values.Natural, first.Values.Artificial, first.Values.Tint, first.Entity!.Level));
        Assert.Equal("Orphan HD", bin.Entity!.Level);

        // Seen from farther it's drawn on its own; with other light it stays the world's, lit anew.
        edits.Set(first, first.Values with { Distance = 90 });
        edits.Set(second, second.Values with { Natural = 100, Artificial = 20 });
        Assert.True(area.Changed);
        var (shown, hidden, looks) = edits.Drawn();
        Assert.Equal((first.Node, 90f), (Assert.Single(shown).Node, shown[0].Distance));
        Assert.Equal([first.Node.Id], hidden);
        Assert.Equal((second.Node, new ObjectLook(100, 20, second.Values.Flags, 3)), (Assert.Single(looks).Key, looks.Values.Single()));

        // Another like one of the game's is on its own: nothing stands in for it from afar.
        PlacedObject copy = edits.Copy(second);
        edits.Add(area, copy);
        Assert.Equal((second.Transform, second.Values with { Guid = copy.Values.Guid }, null), (copy.Transform, copy.Values, copy.Entity));
        Assert.True(copy.Node.Placed);

        Ymap now = Ymap.Read(format.Write(area));
        EntityDef[] entities = [.. now.Entities.Cast<EntityDef>()];
        Assert.Equal([90f, 60, 40, 60], entities.Select(entity => entity.LodDistance));
        Assert.Equal([(255, 255), (100, 20), (255, 255), (100, 20)], entities.Select(entity => (entity.AmbientOcclusionMultiplier, entity.ArtificialAmbientOcclusion)));
        Assert.Equal([EntityParentKind.ParentMap, EntityParentKind.ParentMap, EntityParentKind.None, EntityParentKind.None], entities.Select(entity => entity.Parent.Kind));
        Assert.Equal((YmapLodLevel.OrphanHd, 3u, false), (entities[3].LodLevel, entities[3].TintValue, entities[3].Flags.HasFlag(YmapEntityFlags.LodIsInParentMapData)));
        Assert.Equal(new Vector3(10, 0, 0), entities[3].Position);
        Assert.NotEqual(entities[1].Guid, entities[3].Guid);
        // What wasn't changed is as it was.
        Assert.Equal(new Vector3(0, 0, 0), entities[0].Position);
        Assert.True(now.StreamingExtents.Minimum.X <= -90);
    }

    [Theory]
    [InlineData(GameTarget.Legacy)]
    [InlineData(GameTarget.Enhanced)]
    public void An_objects_flags_and_the_rest_are_changed_drawn_and_saved(GameTarget target)
    {
        Wall world = GameWorldOf(Path.GetTempPath(), target);
        var format = new GtaMapFormat(target);
        MapEdits edits = Edits();
        EditedMap Open(string name)
        {
            byte[] data = world.ReadMap(Number(name))!;
            return edits.Open(name, data, format.Read(data, world.FindObject), world, Number(name), null);
        }
        EditedMap area = Open("area"), lod = Open("area_lod");
        PlacedObject near = area.Objects[1], bin = area.Objects[2], far = lod.Objects[0];
        Assert.Equal((8u, 0, 11u, 60f), (near.Values.Flags, near.Values.Priority, near.Values.Guid, far.Values.ChildDistance));
        // No flag has two names, and none that says how a map's put together has one.
        uint[] named = [.. format.Flags.Places.SelectMany(place => new[] { place.Hidden, place.Only }), .. format.Flags.Groups.SelectMany(group => group.Flags).Select(flag => flag.Bit)];
        Assert.Equal(named.Length, System.Numerics.BitOperations.PopCount(format.Flags.Named));
        Assert.Equal(0u, format.Flags.Named & format.Flags.Kept);

        // Its flags and tint are drawn where it stands, as the world has it; the rest is only its map's.
        const uint NoShadow = (uint)YmapEntityFlags.DontRenderInShadows;
        edits.Set(near, near.Values with { Flags = NoShadow, Tint = 5 });
        edits.Set(bin, bin.Values with { Priority = 2, Guid = 77 });
        edits.Set(far, far.Values with { ChildDistance = 80 });
        var (shown, _, looks) = edits.Drawn();
        Assert.Empty(shown);
        Assert.Equal((near.Node, new ObjectLook(255, 255, NoShadow, 5)), (Assert.Single(looks).Key, looks.Values.Single()));
        var set = new WorldCullSet([near.Node, bin.Node]);
        Assert.True((set.Passes[0] & WorldRenderPass.Shadows) != 0);
        set.Look = node => looks.TryGetValue(node, out ObjectLook look) ? look : null;
        Assert.Equal(5, set.Move(near.Node)!.Normal[0].M41);
        Assert.Equal((false, true), ((set.Passes[0] & WorldRenderPass.Shadows) != 0, (set.Passes[1] & WorldRenderPass.Shadows) != 0));

        // Another like one stands in for nothing, under a number of its own.
        PlacedObject copy = edits.Copy(far);
        Assert.Equal((0f, true), (copy.Values.ChildDistance, copy.Values.Guid != far.Values.Guid));

        EntityDef[] saved = [.. Ymap.Read(format.Write(area)).Entities.Cast<EntityDef>()];
        // What says its low-detail parent is in another map stays, whatever the flags are.
        Assert.Equal((YmapEntityFlags.LodIsInParentMapData | YmapEntityFlags.DontRenderInShadows, 5u), (saved[1].Flags, saved[1].TintValue));
        Assert.Equal(EntityParentKind.ParentMap, saved[1].Parent.Kind);
        Assert.Equal((YmapPriorityLevel.OptionalMedium, 77u), (saved[2].PriorityLevel, saved[2].Guid));
        Assert.Equal((YmapEntityFlags.LodIsInParentMapData, 1u, YmapPriorityLevel.Required), (saved[0].Flags, saved[0].Guid, saved[0].PriorityLevel));
        Assert.Equal(80, ((EntityDef)Assert.Single(Ymap.Read(format.Write(lod)).Entities)).ChildLodDistance);
    }

    [Fact]
    public void Angles_typed_make_the_rotation_that_reads_as_them()
    {
        foreach (Vector3 degrees in new Vector3[] { new(0, 0, 112), new(30, 0, 0), new(0, -45, 0), new(20, 35, -160), new(-170, 80, 5) })
            Assert.True(Vector3.Distance(degrees, EulerAngles.Of(EulerAngles.Rotation(degrees))) < .05f, $"{degrees} reads as {EulerAngles.Of(EulerAngles.Rotation(degrees))}");
        // As the gizmo turns: a quarter about Z takes X to Y.
        Assert.True(Vector3.Distance(Vector3.UnitY, Vector3.Transform(Vector3.UnitX, EulerAngles.Rotation(new(0, 0, 90)))) < 1e-5f);
    }

    [AvaloniaFact]
    public void The_properties_panel_shows_what_is_picked_and_changes_it()
    {
        var (window, tab, world) = Open(root => GameWorldOf(root, GameTarget.Legacy));
        GpuDevice gpu = TestGpu.Device();
        lock (gpu.Gate)
        {
            using var renderer = new ViewportRenderer(gpu);
            Renderer(world.Viewport) = renderer;
            MapEdits maps = tab.Maps!;
            WorldIndex index = tab.WorldIndex!;
            WorldPick Pick(int node) => new(index.Lod.Nodes[node].Asset, index.Lod.Nodes[node], -1, index.Lod.Nodes[node].Transform);
            ObjectProperties panel = world.Properties;
            float? Number(ObjectField field) => panel.Sheet!.Numbers.TryGetValue(field, out float value) ? value : null;
            void Type(ObjectField field, string text)
            {
                panel.Field(field).StartTyping();
                panel.Field(field).Editor!.Text = text;
                window.KeyPressQwerty(PhysicalKey.Enter, RawInputModifiers.None);
            }
            void Undo() => world.Undo();
            // It comes with the maps' panel, until it's chosen otherwise.
            WorldToolSettings.Maps = true;
            Assert.True(panel.IsVisible);
            Assert.Null(panel.Sheet);
            world.Shortcut('P');
            Assert.False(panel.IsVisible);
            world.Shortcut('P');

            // One of the game's: what its map says of it is read, without opening it.
            renderer.PickWorld(Pick(2));
            WorldToolSettings.Snap = !WorldToolSettings.Snap;
            WorldToolSettings.Snap = !WorldToolSettings.Snap;
            TestWait.Until(() => Number(ObjectField.Natural) is not null, "what its map has of it");
            TestWait.Pump(50);
            Assert.Empty(maps.Maps);
            Assert.Equal((10f, 60f, 255f, "HD", "in area"), (Number(ObjectField.PositionX), Number(ObjectField.Distance), Number(ObjectField.Natural), panel.Sheet!.Level, panel.Sheet.Where));
            Assert.NotNull(panel.Sheet.Parent);

            // Typed, it moves, in its map, opened for it; and an undo has it back.
            Type(ObjectField.PositionX, "12,5");
            PlacedObject bench = maps.Maps.Single().Objects[1];
            Assert.Equal(new Vector3(12.5f, 0, 0), bench.Transform.Translation);
            Assert.Equal(bench.Transform, renderer.WorldTransformOf(bench.Node, -1));
            Type(ObjectField.RotationY, "100");
            Assert.Equal((0f, 100f, 0f), (Number(ObjectField.RotationX), Number(ObjectField.RotationY), Number(ObjectField.RotationZ)));
            Type(ObjectField.ScaleXY, "2");
            Assert.Equal(2, bench.Scale.XY, 3);
            Assert.Equal(1, bench.Scale.Z, 3);
            Type(ObjectField.Distance, "120");
            Type(ObjectField.Natural, "300");
            Assert.Equal((120f, 255), (bench.Values.Distance, bench.Values.Natural));
            for (int i = 0; i < 4; i++)
                Undo();
            Assert.Equal((new Vector3(10, 0, 0), 60f, false), (bench.Transform.Translation, bench.Values.Distance, bench.Changed));
            Assert.False(world.CanUndo);
            Assert.Equal(10f, Number(ObjectField.PositionX));

            // Dragged, it goes along, and is one step to undo.
            ScrubField y = panel.Field(ObjectField.PositionY);
            y.BeginDrag();
            y.Drag(20, fine: false, continuing: false);
            y.Drag(60, fine: false, continuing: true);
            Assert.Equal(3, renderer.WorldTransformOf(bench.Node, -1).Translation.Y, 3);
            Assert.Equal(0, bench.Transform.Translation.Y);
            window.KeyPressQwerty(PhysicalKey.Escape, RawInputModifiers.None);
            y.StartTyping();
            window.KeyPressQwerty(PhysicalKey.Escape, RawInputModifiers.None);
            Assert.Equal(3, bench.Transform.Translation.Y, 3);
            Undo();
            Assert.Equal(0, bench.Transform.Translation.Y);

            // The light is a slider: as far across as it's dragged, no farther than its ends, and one step to undo.
            ScrubField natural = panel.Field(ObjectField.Natural);
            double across = natural.Bounds.Width;
            Assert.True(across > 100);
            natural.BeginDrag();
            natural.Drag((float)-across / 5, fine: false, continuing: false);
            Assert.Equal(204, natural.Value);
            natural.Drag((float)-across * 2, fine: false, continuing: true);
            Assert.Equal((0f, 255), (natural.Value, bench.Values.Natural));
            natural.StartTyping();
            window.KeyPressQwerty(PhysicalKey.Escape, RawInputModifiers.None);
            Assert.Equal(0, bench.Values.Natural);
            Undo();
            Assert.Equal((255, 255f), (bench.Values.Natural, natural.Value));

            // What stands in for it from afar.
            var link = panel.GetVisualDescendants().OfType<LucideIcon>().Single(icon => icon.IconName == "hh-low-detail");
            Assert.True(link.IsVisible);

            // Of several, what they share is shown, and typed it's all of theirs; Tab goes on to the next.
            PlacedObject bin = maps.Maps[0].Objects[2];
            world.MapsPanel.Click(world.MapsPanel.Lines.Single(line => line.Object == bench), chevron: false, twice: false);
            world.MapsPanel.Click(world.MapsPanel.Lines.Single(line => line.Object == bin), chevron: false, twice: false, KeyModifiers.Control);
            Assert.Equal(("2 objects", null, 0f, null), (panel.Sheet.Name, Number(ObjectField.PositionX), Number(ObjectField.PositionY), Number(ObjectField.Distance)));
            Assert.True(panel.Field(ObjectField.PositionX).Mixed);
            panel.Field(ObjectField.PositionY).StartTyping();
            panel.Field(ObjectField.PositionY).Editor!.Text = "5";
            window.KeyPressQwerty(PhysicalKey.Tab, RawInputModifiers.None);
            Assert.True(panel.Field(ObjectField.PositionZ).Typing);
            Assert.Equal([new Vector3(10, 5, 0), new Vector3(20, 5, 0)], new[] { bench, bin }.Select(each => each.Transform.Translation));
            // What's being typed as something else is picked is what was picked's.
            panel.Field(ObjectField.PositionZ).Editor!.Text = "1";
            world.MapsPanel.Click(world.MapsPanel.Lines.Single(line => line.Object == bin), chevron: false, twice: false);
            Assert.Equal([1f, 1f], new[] { bench, bin }.Select(each => each.Transform.Translation.Z));
            Assert.Equal((1f, false), (Number(ObjectField.PositionZ), panel.Field(ObjectField.ScaleXY).IsEnabled));

            // Its flags, by what they do: a place it's seen in, another flag, or all as a number, each one step to undo.
            void Click(SquareCheckBox box) => box.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
            // By the game's names each is on its own.
            Click(panel.FlagBox("ONLY_RENDER_IN_SHADOWS"));
            Assert.Equal(((uint)YmapEntityFlags.OnlyRenderInShadows, "8388608"), (bin.Values.Flags, panel.FlagsValue.Text));
            WorldToolSettings.ExactFlags = false;
            Assert.Equal((2, "Fixed in place"), (panel.PlaceSwitch("Shadows").SelectedIndex, panel.FlagBox("IS_FIXED").Text));
            Undo();
            Assert.Equal((0u, 0), (panel.FlagsValue.Value, panel.Priority.SelectedIndex));
            Assert.True(panel.Priority.IsEnabled);
            panel.PlaceSwitch("Shadows").Pick(2);
            Assert.Equal((uint)YmapEntityFlags.OnlyRenderInShadows, bin.Values.Flags);
            panel.PlaceSwitch("Shadows").Pick(1);
            Assert.Equal(((uint)YmapEntityFlags.DontRenderInShadows, 1), (bin.Values.Flags, panel.PlaceSwitch("Shadows").SelectedIndex));
            Click(panel.FlagBox("Fixed in place"));
            Assert.Equal((uint)(YmapEntityFlags.DontRenderInShadows | YmapEntityFlags.IsFixed), bin.Values.Flags);
            panel.SetOpen("Flags", true);
            TestWait.Pump(50);
            void Put(WholeNumberField field, string text)
            {
                field.Focus();
                field.Text = text;
                window.KeyPressQwerty(PhysicalKey.Enter, RawInputModifiers.None);
            }
            // The number is in the heading, which a click on it doesn't fold.
            window.MouseDown(panel.FlagsValue.TranslatePoint(new Point(20, 13), window)!.Value, MouseButton.Left);
            window.MouseUp(panel.FlagsValue.TranslatePoint(new Point(20, 13), window)!.Value, MouseButton.Left);
            Assert.Equal((true, true), (panel.FlagsValue.IsKeyboardFocusWithin, panel.FlagBox("Fixed in place").IsEffectivelyVisible));
            Put(panel.FlagsValue, "nothing");
            Assert.Equal("4194336", panel.FlagsValue.Text);
            // One of how the map's put together isn't taken.
            Put(panel.FlagsValue, "0x28");
            Assert.Equal((32u, "32"), (bin.Values.Flags, panel.FlagsValue.Text));
            // Of several, a flag only some have is neither on nor off, and clicked it's on for all.
            uint before = bench.Values.Flags;
            world.MapsPanel.Click(world.MapsPanel.Lines.Single(line => line.Object == bench), chevron: false, twice: false, KeyModifiers.Control);
            Assert.Equal((null, null, false), (panel.FlagBox("Fixed in place").IsChecked, panel.FlagsValue.Value, panel.Guid.IsEnabled));
            Click(panel.FlagBox("Fixed in place"));
            Assert.Equal((32u, before | 32), (bin.Values.Flags, bench.Values.Flags));
            Undo();
            Assert.Equal((32u, before), (bin.Values.Flags, bench.Values.Flags));
            world.MapsPanel.Click(world.MapsPanel.Lines.Single(line => line.Object == bin), chevron: false, twice: false);
            for (int i = 0; i < 4; i++)
                Undo();
            Assert.Equal(0u, bin.Values.Flags);

            // What's seldom changed.
            panel.SetOpen("Flags", false);
            TestWait.Pump(50);
            // Its tints, but for those that look like another: a click is one step to undo.
            TestWait.Until(() => panel.Tint.IsEffectivelyVisible, "the bin's tints");
            TestWait.Pump(50);
            Assert.Equal((3, 2), (panel.Tint.Children.Count, panel.Tint.Selected));
            window.MouseDown(panel.Tint.Children[1].TranslatePoint(new Point(10, 10), window)!.Value, MouseButton.Left);
            window.MouseUp(panel.Tint.Children[1].TranslatePoint(new Point(10, 10), window)!.Value, MouseButton.Left);
            Assert.Equal((2u, 1), (bin.Values.Tint, panel.Tint.Selected));
            Put(panel.Guid, "123456789");
            Assert.Equal((2u, 123456789u, false), (bin.Values.Tint, bin.Values.Guid, panel.Field(ObjectField.ChildDistance).IsEnabled));
            Undo();
            Undo();
            Assert.Equal((3u, 21u, 2), (bin.Values.Tint, bin.Values.Guid, panel.Tint.Selected));
            // A bench has none to choose, nor have several of other models.
            world.MapsPanel.Click(world.MapsPanel.Lines.Single(line => line.Object == bench), chevron: false, twice: false, KeyModifiers.Control);
            Assert.False(panel.Tint.IsVisible);
            world.MapsPanel.Click(world.MapsPanel.Lines.Single(line => line.Object == bench), chevron: false, twice: false);
            TestWait.Pump(50);
            Assert.False(panel.Tint.IsVisible);
            world.MapsPanel.Click(world.MapsPanel.Lines.Single(line => line.Object == bin), chevron: false, twice: false);

            // Another like it, picked, in its map.
            panel.Copy.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
            Assert.Equal(4, maps.Maps[0].Objects.Count);
            PlacedObject copy = maps.Maps[0].Objects[3];
            Assert.Equal((copy.Node, bin.Transform), (renderer.WorldPicked!.Node, copy.Transform));
            Assert.Equal("Orphan HD", panel.Sheet.Level);
            Undo();
            Assert.Equal(3, maps.Maps[0].Objects.Count);
            Assert.Null(panel.Sheet);
            maps.Close(maps.Maps[0]);
            Renderer(world.Viewport) = null;
        }
        window.Close();
    }

    [AvaloniaFact]
    public void One_of_the_games_objects_moved_or_deleted_opens_its_map()
    {
        var (window, tab, world) = Open(root => GameWorldOf(root, GameTarget.Legacy));
        GpuDevice gpu = TestGpu.Device();
        lock (gpu.Gate)
        {
            using var renderer = new ViewportRenderer(gpu);
            Renderer(world.Viewport) = renderer;
            WorldIndex index = tab.WorldIndex!;
            WorldPick Pick(int node) => new(index.Lod.Nodes[node].Asset, index.Lod.Nodes[node], -1, index.Lod.Nodes[node].Transform);
            MapEdits maps = tab.Maps!;

            // Its menu opens the map, folded.
            renderer.PickWorld(Pick(3));
            world.OpenMenu(new WorldPlacement("prop_bin", "area", null, null, default), new Avalonia.Point(10, 10), Pick(3));
            MenuRowItem[] items = [];
            TestWait.Until(() => (items = [.. world.Menu!.GetVisualDescendants().OfType<MenuRowItem>()]).Length > 0, "the menu's rows");
            Assert.Equal("Open model, Edit YMAP, Duplicate, Delete, Copy, Show in Files", string.Join(", ", items.Select(item => item.Text)));
            items.Single(item => item.Text == "Edit YMAP").Trigger();
            TestWait.Pump(50);
            EditedMap area = Assert.Single(maps.Maps);
            Assert.True(world.MapsPanel.IsVisible);
            Assert.False(area.Changed);
            Assert.Equal(3, area.Objects.Count);

            // Deleted, the low-detail model's map is opened too, to count one fewer; objects are still placed in the first.
            PlacedObject bench = area.Objects[0];
            world.Delete(bench);
            Assert.Equal(["area", "area_lod"], maps.Maps.Select(map => map.Name));
            Assert.Equal([true, true], maps.Maps.Select(map => map.Changed));
            Assert.Same(area, maps.Current);
            Assert.DoesNotContain(bench, area.Objects);
            // What stands in for others stays, and it's said why.
            world.Delete(maps.Maps[1].Objects[0]);
            Assert.Single(maps.Maps[1].Objects);
            Assert.True(tab.MapsFailed);
            world.Undo();
            Assert.Same(bench, area.Objects[0]);

            // Closed, one moved stands where the game has it.
            renderer.MoveWorldPlacement(bench.Node, -1, At(0, 3, 0));
            maps.Move(bench, At(0, 3, 0));
            maps.Close(area);
            Assert.Equal(index.Lod.Nodes[1].Transform, renderer.WorldTransformOf(bench.Node, -1));
            maps.Close(maps.Maps[0]);

            // Saved, closed and opened again from its file with the project's menu, and saved back to it.
            string folder = Directory.CreateDirectory(Path.Combine(tab.Provider.GamePath, "..", "saved maps")).FullName, file = Path.Combine(folder, "area.ymap");
            world.Delete(world.OpenGameMap(Number("area"))!.Objects[0]);
            // One alone says which other goes with it.
            Dialogs.SaveFiles.Enqueue(file);
            Task<bool> saved = MapSaving.Save(maps, maps.Maps.Single(map => map.Name == "area"));
            TestWait.Until(() => saved.IsCompleted, "the map saved");
            Assert.True(saved.Result);
            Assert.EndsWith("Save area_lod too: they go together", maps.Note);
            saved = MapSaving.Save(maps, [(maps.Maps.Single(map => map.Changed), Path.Combine(folder, "area_lod.ymap"))]);
            TestWait.Until(() => saved.IsCompleted, "the other saved");
            Assert.True(saved.Result);
            Assert.DoesNotContain("together", maps.Note);
            Assert.True(File.Exists(file) && File.Exists(Path.Combine(folder, "area_lod.ymap")));
            foreach (EditedMap open in maps.Maps.ToArray())
                maps.Close(open);
            Dialogs.OpenFiles.Enqueue([file]);
            world.MapsPanel.ProjectButton.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
            MenuRowItem[] adds = [];
            TestWait.Until(() => (adds = [.. world.MapsPanel.ProjectMenu!.GetVisualDescendants().OfType<MenuRowItem>()]).Length > 0, "the menu's rows");
            Assert.Equal([("New project…", true), ("Open project…", true), ("Open folder…", true), ("Open recent", false), ("New file", true), ("Open files…", true), ("Save all", false), ("Save to folder…", false), ("Close all", false)], adds.Select(item => (item.Text, item.IsEnabled)));
            adds.Single(item => item.Text == "Open files…").Trigger();
            TestWait.Until(() => maps.Maps.Count == 1, "the map opened");
            area = maps.Maps[0];
            Assert.Equal((file, 2, false), (area.File, area.Objects.Count, area.Changed));
            Assert.Null(world.OpenMapFile(file));
            Assert.StartsWith("area is open already", tab.MapsNote);
            // Another deleted: counted by the low-detail map saved beside it, which goes on from there.
            world.Delete(area.Objects[0]);
            Assert.Equal(Path.Combine(folder, "area_lod.ymap"), maps.Maps[1].File);
            saved = SaveMapsDialog.Save(world, maps, direct: true);
            TestWait.Until(() => saved.IsCompleted, "the maps saved back");
            Assert.True(saved.Result);
            Assert.Single(Ymap.Read(File.ReadAllBytes(file)).Entities);
            Assert.Equal(0u, ((EntityDef)Assert.Single(Ymap.Read(File.ReadAllBytes(maps.Maps[1].File!)).Entities)).NumberOfChildren);
            // What isn't a map says so.
            string broken = Write(Path.Combine(folder, "broken.ymap"), "not a map");
            Assert.Null(world.OpenMapFile(broken));
            Assert.StartsWith("Couldn't open broken", tab.MapsNote);
            foreach (EditedMap open in maps.Maps.ToArray())
                maps.Close(open);
            Renderer(world.Viewport) = null;
        }
        window.Close();
    }

    // ---------------- In the renderer ----------------

    // A world of one large triangle facing the camera, whose index reads the same for every model.
    private sealed class Wall(string root, WorldLodGraph lod, params WorldObject[] objects) : WorldIndex(root, 1, lod)
    {
        public WorldConnector[] Ends { get; init; } = [];

        public override IReadOnlyList<WorldWeather> Weathers => Skies;

        public override WorldWeather? Weather => Skies.FirstOrDefault();

        public IReadOnlyList<WorldWeather> Skies { get; init; } = [];

        public override IReadOnlyList<WorldMapGroup> MapGroups => Groups;

        public IReadOnlyList<WorldMapGroup> Groups { get; init; } = [];

        public Dictionary<uint, byte[]> Maps { get; } = [];

        public override GameModule Module => GameCatalog.Modules[0];

        public override IReadOnlyList<WorldObject> Objects => objects;

        public override byte[]? ReadMap(uint map) => Maps.GetValueOrDefault(map);

        // The bin's second is as its first.
        public override ObjectTints Tints(WorldAssetKey key) => key == Bin.Asset
            ? new ObjectTints([new(0, [(0xFF0000, 1)]), new(2, [(0x00FF00, .7f), (0xFFFFFF, .3f)]), new(3, [(0x0000FF, 1)])], [0, 0, 1, 2]) : ObjectTints.None;

        // The maps an update put others in the place of, each with its own.
        public Dictionary<uint, uint> Successors { get; } = [];

        public override uint InPlaceOf(uint map) => Successors.GetValueOrDefault(map, map);

        public override uint? FindMap(string name) => Maps.ContainsKey(Number(name)) ? Number(name) : null;

        // What's in each interior a map places, the open ones; as many as it has sets.
        public HashSet<MapInterior> Interiors { get; } = new(ReferenceEqualityComparer.Instance);

        public override IReadOnlyList<WorldLodNode> OpenInterior(MapInterior interior, uint map, ref int next)
        {
            Assert.True(Interiors.Add(interior));
            int first = next;
            next += interior.Sets.Count;
            return [.. interior.Sets.Select((_, i) => new WorldLodNode(new WorldEntityId(map, first + i), null, Bench.Asset, Matrix4x4.CreateTranslation(interior.Position), interior.Position, 2, 60, 0, 0) { Placed = true })];
        }

        public override void CloseInterior(MapInterior interior) => Interiors.Remove(interior);

        // The grass in the world, by its placements, with its fields as they were then.
        public Dictionary<WorldEntityId, IReadOnlyList<object>> Grass { get; } = [];

        public override WorldLodNode? OpenGrass(byte[] map, MapPart batch, WorldEntityId id)
        {
            if (FindObject(batch.Named(batch.Values)) is not { } item)
                return null;
            Grass.Add(id, batch.Values);
            return new WorldLodNode(id, null, item.Asset, Matrix4x4.Identity, batch.Box!.Value.Min, 2, 60, 0, 0) { Placed = true, Grass = new WorldGrassBatch(batch.Index, batch.Count!.Value, default, 1) };
        }

        public override void CloseGrass(WorldEntityId id) => Assert.True(Grass.Remove(id));

        public override bool IsInInterior(WorldLodNode node) => node.Id.Index >= 100;

        // How many times each was read.
        public System.Collections.Concurrent.ConcurrentDictionary<WorldAssetKey, int> Loads { get; } = new();

        // A mod's files as GTA V's world takes them, its own models being those of its objects.
        public override ProjectAssets ReadProject(IReadOnlyList<(string Name, ProjectFile File)> files) =>
            GtaProjectAssets.Read(files, (hash, _) => objects.Any(item => item.Asset.Hash == hash), NameOf, dictionary => [dictionary]);

        protected override bool Differs(WorldAssetKey key, ProjectAssets? before, ProjectAssets? after) =>
            GtaProjectAssets.Differs(key, before as GtaProjectAssets, after as GtaProjectAssets);

        // One that can't be read.
        public WorldAssetKey? Broken { get; set; }

        public override WorldAsset LoadAsset(WorldAssetKey key)
        {
            if (key == Broken)
                throw new InvalidDataException("Broken.");
            Loads.AddOrUpdate(key, 1, (_, count) => count + 1);
            FiveFury.Drawables.Drawable drawable = FiveFury.Ydr.Ydr.Read(TestDrawables.Triangle()).Drawable;
            if (Ends.Length > 0)
                return new WorldAsset(key, GtaScene.Build(drawable, []), [0, 0, 0, 0], WorldLightBones.Empty) { Connectors = Ends };
            return GtaWorldAssets.From(key, GtaScene.Build(drawable, []), [drawable]);
        }

        public override Func<WorldLodNode, CancellationToken, WorldLodNode>? CreateGrass() => null;

        // Where its models are, by their names' hashes.
        public Dictionary<uint, WorldFile> Files { get; } = [];

        public override WorldFile? Locate(uint hash, byte extension) => Files.GetValueOrDefault(hash);

        public override WorldEnvironment CreateEnvironment() => WorldEnvironment.None;

        public override string NameOf(uint hash) => new[] { "area", "area_lod" }.FirstOrDefault(name => Number(name) == hash) ?? hash.ToString("X8");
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
            WorldSurface? Surface(params WorldLodNode[] except)
            {
                (WorldLodNode, int)[] left = [.. except.Select(node => (node, -1))];
                Assert.True(renderer.AskWorldSurface(x, y, left));
                Assert.False(renderer.AskWorldSurface(x, y, left));
                WorldSurface? found = null;
                Frames(() => renderer.TakeWorldSurface(out found), "the surface");
                return found;
            }
            // The wall is flat at ten metres, fifteen from the eye.
            WorldSurface hit = Assert.NotNull(Surface());
            Assert.True(Vector3.Distance(-Vector3.UnitY, hit.Normal) < .001f);
            Vector3 onWall = hit.Position;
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
            Assert.InRange(Surface()!.Value.Position.Y, 1.98f, 2.02f);
            Assert.InRange(Surface(carried.Node)!.Value.Position.Y, 9.98f, 10.02f);

            // Placed, it stays; a second of the same model beside it is left where it is as the first is moved.
            PlacedObject other = edits.Make(Bench, Matrix4x4.CreateTranslation(0, 0, -5000));
            renderer.MoveWorldPlacement(other.Node, -1, near);
            streamer.SetPlaced([new(carried.Node, near), new(other.Node, near)], null);
            Frames(() => renderer.PickWorldAt(x, y) is not null && renderer.WorldDrawnCount == 3, "both");
            // Either left out, the other is found; both, the wall behind them.
            Assert.InRange(Surface(carried.Node)!.Value.Position.Y, 1.98f, 2.02f);
            Assert.InRange(Surface(other.Node)!.Value.Position.Y, 1.98f, 2.02f);
            Assert.InRange(Surface(carried.Node, other.Node)!.Value.Position.Y, 9.98f, 10.02f);
            Matrix4x4 aside = Standing(4, 1);
            renderer.MoveWorldPlacement(carried.Node, -1, aside);
            Assert.Equal(near, renderer.WorldTransformOf(other.Node, -1));
            Frames(() => renderer.PickWorldAt(x, y)?.Node == carried.Node, "the one moved nearer");

            // Farther than it's seen from, it isn't drawn; taken away, nor is it.
            Vector3 far = new(0, 500, 0);
            renderer.MoveWorldPlacement(other.Node, -1, Matrix4x4.CreateTranslation(far));
            streamer.SetPlaced([new(other.Node, Matrix4x4.CreateTranslation(far))], null);
            Frames(() => renderer.WorldDrawnCount == 1 && renderer.PickWorldAt(x, y)?.Node.Placed == false, "the wall alone");

            // One of the world's own left out isn't drawn, nor when it's moved but where it's been moved to.
            streamer.SetPlaced([], null, new HashSet<WorldEntityId> { node.Id });
            Frames(() => renderer.PickWorldAt(x, y) is null, "nothing");
            renderer.MoveWorldPlacement(node, -1, Standing(20, 8));
            streamer.SetPlaced([new(node, Standing(20, 8))], null, new HashSet<WorldEntityId> { node.Id });
            Frames(() => renderer.PickWorldAt(x, y)?.Node == node, "the wall moved");
            Assert.InRange(Surface()!.Value.Position.Y, 7.98f, 8.02f);

            // Tilt that triangle into a roof. The wheel turns the object around its base on the slope.
            var centre = new Vector3(0, 8, 1);
            Matrix4x4 roof = Standing(20, 8) * Matrix4x4.CreateRotationX(-MathF.PI / 4, centre);
            renderer.MoveWorldPlacement(node, -1, roof);
            streamer.SetPlaced([new(node, roof)], null, new HashSet<WorldEntityId> { node.Id });
            streamer.Update(renderer, .1f, 13);
            renderer.RenderTo(view);
            WorldSurface slope = Assert.NotNull(Surface());
            Vector3 normal = Vector3.Normalize(new Vector3(0, -1, 1));
            Assert.True(Vector3.Distance(normal, slope.Normal) < .001f);
            Assert.True(Math.Abs(Vector3.Dot(slope.Position - centre, normal)) < .002f);
            Vector3 bottom = new(1, -.5f, -2);
            Matrix4x4 standing = slope.Place(MathF.PI / 3, bottom, .125f);
            Assert.True(Vector3.Distance(normal, Vector3.TransformNormal(Vector3.UnitZ, standing)) < .001f);
            Assert.True(Vector3.Distance(slope.Position + .125f * normal, Vector3.Transform(bottom, standing)) < .001f);
            target.Destroy();
        }
    }

    [Fact]
    public void What_is_moved_or_carried_has_its_light_with_it_on_every_frame()
    {
        GpuDevice gpu = TestGpu.Device();
        lock (gpu.Gate)
        {
            using var renderer = new ViewportRenderer(gpu);
            HikariHopper.Gpu.Texture target = Target(gpu, renderer);
            HikariHopper.Gpu.TextureView view = target.CreateView();
            var light = new WorldLightDefinition(Vector3.UnitZ, -Vector3.UnitZ, Vector3.UnitX, Vector3.One, 5, 10, 2, 1, -1, uint.MaxValue, 0, 0, 0, default, default);
            WorldLodNode Lamp(int index, float x) => new(new WorldEntityId(1, index), null, new WorldAssetKey(1, 2), Matrix4x4.CreateTranslation(x, 5, 0), new Vector3(x, 5, 0), 2, 1000, 0, 0)
            {
                ArchetypeLights = new WorldLightSet([light], []),
            };
            WorldLodNode lamp = Lamp(0, 0), other = Lamp(1, 3);
            using var streamer = new WorldStreamer(new Wall(Path.GetTempPath(), new WorldLodGraph([lamp, other])));
            void Frame()
            {
                streamer.Update(renderer, .1f, 13);
                renderer.RenderTo(view);
            }
            void Until(params float[] lit)
            {
                var clock = Stopwatch.StartNew();
                while (!Lit().SequenceEqual(lit))
                {
                    Assert.True(clock.Elapsed < TimeSpan.FromSeconds(30), $"Lit at {string.Join(", ", Lit())}, not {string.Join(", ", lit)}.");
                    Frame();
                    Thread.Sleep(1);
                }
            }
            float[] Lit() => [.. renderer.LocalLights.Select(each => each.Position.X).Order()];
            Until(0, 3);

            // The first move waits for the rest of the lights to be bound without it; each after it is on the next frame.
            renderer.MoveWorldPlacement(lamp, -1, Matrix4x4.CreateTranslation(-1, 5, 0));
            Until(-1, 3);
            for (int x = -2; x > -6; x--)
            {
                renderer.MoveWorldPlacement(lamp, -1, Matrix4x4.CreateTranslation(x, 5, 0));
                Frame();
                Assert.Equal([x, 3], Lit());
            }
            renderer.MoveWorldPlacement(lamp, -1, null);
            Frame();
            Assert.Equal([0, 3], Lit());

            // One being placed lights too.
            WorldLodNode carried = Lamp(2, 0) with { Placed = true };
            renderer.MoveWorldPlacement(carried, -1, Matrix4x4.CreateTranslation(6, 5, 0));
            streamer.SetPlaced([], carried);
            Until(0, 3, 6);
            renderer.MoveWorldPlacement(carried, -1, Matrix4x4.CreateTranslation(7, 5, 0));
            Frame();
            Assert.Equal([0, 3, 7], Lit());
            target.Destroy();
        }
    }

    [Fact]
    public void Several_placements_picked_are_all_outlined_and_moved_together()
    {
        GpuDevice gpu = TestGpu.Device();
        lock (gpu.Gate)
        {
            using var renderer = new ViewportRenderer(gpu);
            Target(gpu, renderer).Destroy();
            HikariHopper.Gpu.Texture target = gpu.Device.CreateTexture(new HikariHopper.Gpu.TextureDescriptor
            {
                Usage = HikariHopper.Gpu.TextureUsage.RenderAttachment | HikariHopper.Gpu.TextureUsage.CopySrc,
                Dimension = HikariHopper.Gpu.TextureDimension.D2,
                Size = new HikariHopper.Gpu.Extent3D(64, 48, 1),
                Format = renderer.PresentFormat,
                MipLevelCount = 1,
                SampleCount = 1,
            });
            HikariHopper.Gpu.TextureView view = target.CreateView();
            // Two of one model and one of another, side by side.
            static Matrix4x4 Standing(float x) => Matrix4x4.CreateRotationX(MathF.PI / 2) * Matrix4x4.CreateTranslation(x, 1, .5f);
            MapEdits edits = Edits();
            PlacedObject[] placed = [edits.Make(Bench, Standing(-2.5f)), edits.Make(Bin, Standing(-.5f)), edits.Make(Bench, Standing(1.5f))];
            using var streamer = new WorldStreamer(new Wall(Path.GetTempPath(), new WorldLodGraph([])));
            streamer.SetPlaced([.. placed.Select(each => new ShownObject(each.Node, each.Transform))], null);
            var clock = Stopwatch.StartNew();
            while (renderer.WorldDrawnCount < 3 || streamer.Busy)
            {
                Assert.True(clock.Elapsed < TimeSpan.FromSeconds(30), "Timed out waiting for the three.");
                streamer.Update(renderer, .1f, 13);
                renderer.RenderTo(view);
                Thread.Sleep(1);
            }
            static WorldPick Pick(PlacedObject of) => new(of.Node.Asset, of.Node, -1, of.Transform);
            // Which of the three have the outline's blue near them.
            string Outlined(params PlacedObject[] picks)
            {
                renderer.PickWorldPlacements(picks.Select(Pick));
                renderer.RenderTo(view);
                byte[] pixels = Read(gpu, target);
                bool blueFirst = renderer.PresentFormat.ToString().StartsWith("BGRA", StringComparison.Ordinal);
                var found = new bool[3];
                for (int i = 0; i < pixels.Length; i += 4)
                {
                    (int red, int green, int blue) = blueFirst ? (pixels[i + 2], pixels[i + 1], pixels[i]) : (pixels[i], pixels[i + 1], pixels[i + 2]);
                    if (Math.Abs(red - 94) + Math.Abs(green - 139) + Math.Abs(blue - 208) < 12)
                        found[Nearest(i / 4 % 64)] = true;
                }
                return string.Concat(found.Select(at => at ? '1' : '0'));
            }
            int Nearest(int x)
            {
                Vector3 direction = renderer.Camera.Ray(x, 24, 64, 48).Direction;
                float at = direction.X / direction.Y * 6;
                return at < -1 ? 0 : at < 1 ? 1 : 2;
            }
            Assert.Equal("000", Outlined());
            Assert.Equal("100", Outlined(placed[0]));
            Assert.Equal("101", Outlined(placed[0], placed[2]));
            Assert.Equal("111", Outlined(placed[2], placed[1], placed[0]));
            Assert.Same(placed[0].Node, renderer.WorldPicked!.Node);

            // Moved together, each is picked where it stands now.
            renderer.MoveWorldPlacements([.. placed.Take(2).Select(each => (each.Node, -1, (Matrix4x4?)(each.Transform * Matrix4x4.CreateTranslation(0, 0, 40))))]);
            Assert.Equal([1.5f, 40.5f, 40.5f], renderer.WorldPicks.Select(pick => pick.Position.Z - (pick.Node == placed[2].Node ? -1 : 0)).Order());
            renderer.PickWorld(null);
            Assert.Empty(renderer.WorldPicks);
            target.Destroy();
        }
    }

    // The target's pixels, a row of its 64 just what a copy's rows must be apart.
    private static byte[] Read(GpuDevice gpu, HikariHopper.Gpu.Texture target)
    {
        HikariHopper.Gpu.Buffer readback = gpu.Device.CreateBuffer(new HikariHopper.Gpu.BufferDescriptor
        {
            Size = 256 * 48, Usage = HikariHopper.Gpu.BufferUsage.CopyDst | HikariHopper.Gpu.BufferUsage.MapRead,
        });
        HikariHopper.Gpu.CommandEncoder encoder = gpu.Device.CreateCommandEncoder();
        encoder.CopyTextureToBuffer(new HikariHopper.Gpu.TexelCopyTextureInfo { Texture = target },
            new HikariHopper.Gpu.TexelCopyBufferInfo { Buffer = readback, Layout = new HikariHopper.Gpu.TexelCopyBufferLayout { BytesPerRow = 256, RowsPerImage = 48 } },
            new HikariHopper.Gpu.Extent3D(64, 48, 1));
        gpu.Device.GetQueue().Submit(encoder.Finish());
        readback.MapSync(HikariHopper.Gpu.MapMode.Read);
        byte[] pixels = readback.GetConstMappedRange<byte[], byte>(0, 256 * 48, span => span.ToArray());
        readback.Unmap();
        readback.Destroy();
        return pixels;
    }

    // ---------------- In the world view ----------------

    [UnsafeAccessor(UnsafeAccessorKind.Field, Name = "renderer")]
    private static extern ref ViewportRenderer? Renderer(ViewportHost host);

    private ExplorerSession? session;

    private (MainWindow Window, ExplorerViewModel Tab, WorldView World) Open(Func<string, WorldIndex>? world = null)
    {
        GameWorld.Builder = (root, _, _, _, _) => world?.Invoke(root) ?? new Wall(root, new WorldLodGraph([]), Bench, Bin);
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
        WorldView view = window.GetVisualDescendants().OfType<WorldView>().First();
        TestWait.Until(() => view.Streamer is not null, "the world shown");
        return (window, tab, view);
    }

    private static T Find<T>(Window window) where T : Avalonia.Visual => window.GetVisualDescendants().OfType<T>().First();

    [AvaloniaFact]
    public void The_world_panel_tabs_follow_the_viewport_and_toggle_with_clicks_and_shortcuts()
    {
        var (window, tab, world) = Open();
        (window.Width, window.Height) = (1362, 841);
        Window left = world.MapsOverlay.Window!, right = world.PropertiesOverlay.Window!;
        var maps = Assert.IsType<ViewportPanelTab>(left.Content);
        var properties = Assert.IsType<ViewportPanelTab>(right.Content);
        void Check()
        {
            TestWait.Pump(50);
            Assert.Equal(world.Viewport.PointToScreen(default), left.Position);
            Assert.Equal(26, maps.Bounds.Width);
            Assert.Equal(26, properties.Bounds.Width);
            Assert.Equal(world.Viewport.PointToScreen(new Point(world.Viewport.Bounds.Width, 0)),
                properties.PointToScreen(new Point(properties.Bounds.Width, 0)));
            Assert.Equal(world.MapsPanel.IsVisible, maps.IsChecked);
            Assert.Equal(world.Properties.IsVisible, properties.IsChecked);
            if (world.MapsPanel.IsVisible)
                Assert.Equal(world.MapsPanel.PointToScreen(new Point(world.MapsPanel.Bounds.Width, 0)), left.Position);
            if (world.Properties.IsVisible)
                Assert.Equal(world.Properties.PointToScreen(default), properties.PointToScreen(new Point(properties.Bounds.Width, 0)));
            Assert.Equal(world.MapsPanel.IsVisible ? "chevron-left" : "chevron-right", maps.Chevron);
            Assert.Equal(world.Properties.IsVisible ? "chevron-right" : "chevron-left", properties.Chevron);
        }
        static void Click(Window overlay)
        {
            var at = new Point(13, 14);
            overlay.MouseDown(at, MouseButton.Left);
            overlay.MouseUp(at, MouseButton.Left);
        }
        Check();
        Click(left);
        Check();
        Assert.True(world.MapsPanel.IsVisible);
        Assert.True(world.Properties.IsVisible);
        world.Shortcut('O');
        Check();
        // The outside corner is rounded, while both panels meet the tabs right up to the top edge.
        using (var frame = window.CaptureRenderedFrame()!)
        {
            Point outer = world.MapsPanel.TranslatePoint(default, window)!.Value;
            Point view = world.Viewport.TranslatePoint(default, window)!.Value;
            Assert.Equal(Hikari.Theme.WindowBg.Color, TestPixels.At(frame, (int)outer.X, (int)outer.Y));
            Assert.Equal(Hikari.Theme.SidebarBg.Color, TestPixels.At(frame, (int)view.X - 1, (int)view.Y));
            Assert.Equal(Hikari.Theme.SidebarBg.Color, TestPixels.At(frame, (int)(view.X + world.Viewport.Bounds.Width), (int)view.Y));
        }
        Assert.Equal(world.MapsPanel.PointToScreen(new Point(world.MapsPanel.Bounds.Width, world.MapsPanel.Bounds.Height)),
            world.Shelf.PointToScreen(new Point(0, world.Shelf.Bounds.Height)));
        Assert.Equal(world.Properties.PointToScreen(new Point(0, world.Properties.Bounds.Height)),
            world.Shelf.PointToScreen(new Point(world.Shelf.Bounds.Width, world.Shelf.Bounds.Height)));
        Assert.Equal(new Thickness(1, 0, 1, 0), world.Shelf.BorderThickness);
        Click(right);
        Check();
        Assert.False(world.Properties.IsVisible);
        Assert.Equal(new Thickness(1, 0, 0, 0), world.Shelf.BorderThickness);
        world.Shortcut('O');
        world.Shortcut('P');
        world.Shortcut('M');
        Check();
        Assert.False(world.MapsPanel.IsVisible);
        Assert.True(world.Properties.IsVisible);
        window.Height = window.MinHeight;
        world.Shortcut('O');
        Check();
        Assert.True(maps.Bounds.Height + Hikari.Theme.ViewportTabThickness <= world.Viewport.Bounds.Height);
        Assert.True(properties.Bounds.Height <= world.Viewport.Bounds.Height);
        tab.ShowFiles();
        TestWait.Pump(50);
        Assert.False(world.MapsOverlay.IsShown);
        Assert.False(world.PropertiesOverlay.IsShown);
        window.Close();
    }

    [AvaloniaFact]
    public void The_native_world_view_rounds_only_edges_exposed_by_the_panels()
    {
        var (window, _, world) = Open();
        GpuDevice gpu = TestGpu.Device();
        lock (gpu.Gate)
        {
            using var renderer = new ViewportRenderer(gpu);
            Renderer(world.Viewport) = renderer;
            void Check(bool left, bool right)
            {
                TestWait.Pump(50);
                Assert.Equal((float)Hikari.Theme.PanelRadius, renderer.Corners.Radius);
                Assert.Equal((left, right), (renderer.Corners.Left, renderer.Corners.Right));
            }
            world.Shortcut('M');
            Check(false, false);
            world.Shortcut('P');
            Check(false, true);
            world.Shortcut('O');
            Check(false, false);
            world.Shortcut('O');
            Check(false, true);
            world.Shortcut('M');
            Check(true, true);
            Renderer(world.Viewport) = null;
        }
        window.Close();
    }

    [AvaloniaFact]
    public void Hovering_a_perpendicular_road_end_rotates_the_preview_before_the_click()
    {
        var west = new WorldConnector(ConnectorKind.Track, -Vector3.UnitX, -Vector3.UnitX, Vector3.UnitZ, 2);
        var north = new WorldConnector(ConnectorKind.Track, Vector3.UnitY, Vector3.UnitY, Vector3.UnitZ, 2);
        var (window, tab, world) = Open(root => new Wall(root, new WorldLodGraph([]), Bench) { Ends = [west, north] });
        GpuDevice gpu = TestGpu.Device();
        lock (gpu.Gate)
        {
            using var renderer = new ViewportRenderer(gpu);
            ViewportHost host = world.Viewport;
            Renderer(host) = renderer;
            (SurfaceWidth(host), SurfaceHeight(host)) = (64, 48);
            var target = Target(gpu, renderer);
            var view = target.CreateView();
            WorldToolSettings.Placement = WorldPlacementMode.Connector;
            WorldToolSettings.Snap = false;
            WorldToolSettings.KeepPlacing = false;
            world.Shelf.Place(Bench);
            void Frame()
            {
                Drawing(host)!(renderer, .01f);
                renderer.RenderTo(view);
            }
            TestWait.Until(() => { Frame(); return renderer.IsWorldReady(Bench.Asset); }, "the bend");
            world.CarryTo(new(-1, -1, 1));
            world.PlaceHere();
            EditedMap map = Assert.Single(tab.Maps!.Maps);
            WorldConnector exit = north.Transformed(Assert.Single(map.Objects).Transform);
            Assert.Equal(Vector3.UnitZ, exit.Center);
            TestWait.Until(() => { Frame(); return renderer.WorldDrawnCount == 1; }, "the first bend");
            world.Shelf.Place(Bench);
            host.PointerMoved!(32, 24);
            Frame();
            Matrix4x4 preview = renderer.WorldTransformOf(world.Streamer!.Carried!, -1);
            Assert.True(west.Transformed(preview).Meets(exit));
            Assert.True(Vector3.Distance(north.Transformed(preview).Out, -Vector3.UnitX) < .001f);
            world.PlaceHere();
            Assert.Equal(preview, map.Objects[1].Transform);
            target.Destroy();
            Renderer(host) = null;
            tab.Maps.Close(map);
        }
        window.Close();
    }

    [AvaloniaFact]
    public void Connector_placement_switches_ends_twists_at_the_seam_and_continues_from_the_exit()
    {
        WorldConnector left = new(ConnectorKind.Tube, -Vector3.UnitX, -Vector3.UnitX, Vector3.UnitZ, 2);
        WorldConnector right = new(ConnectorKind.Tube, Vector3.UnitX, Vector3.UnitX, Vector3.UnitZ, 2);
        var (window, tab, world) = Open(root => new Wall(root, new WorldLodGraph([]), Bench) { Ends = [left, right] });
        GpuDevice gpu = TestGpu.Device();
        lock (gpu.Gate)
        {
            using var renderer = new ViewportRenderer(gpu);
            ViewportHost host = world.Viewport;
            Renderer(host) = renderer;
            (SurfaceWidth(host), SurfaceHeight(host)) = (64, 48);
            var target = Target(gpu, renderer);
            var view = target.CreateView();
            WorldToolSettings.Placement = WorldPlacementMode.Connector;
            WorldToolSettings.KeepPlacing = true;
            WorldToolSettings.Snap = true;
            WorldToolSettings.RotateStep.Value = 30;
            world.Shelf.Place(Bench);
            void Frame()
            {
                Drawing(host)!(renderer, .01f);
                renderer.RenderTo(view);
            }
            TestWait.Until(() => { Frame(); return renderer.IsWorldReady(Bench.Asset); }, "the first tube");
            host.PointerMoved!(32, 24);
            world.CarryTo(Vector3.Zero);
            world.PlaceHere();
            EditedMap map = Assert.Single(tab.Maps!.Maps);
            PlacedObject first = Assert.Single(map.Objects);
            Vector3 seam = right.Transformed(first.Transform).Center;
            Assert.Equal(new Vector3(2, 0, 1), seam);
            Frame();
            world.Shortcut('R');
            Assert.True(host.WheelTurned!(1));
            Frame();
            // The dial goes round the joint, from the way up to how far it's rolled.
            TurnDial rolled = Assert.NotNull(renderer.Dial).Dial;
            Assert.Equal((seam, 30f), (rolled.Centre, MathF.Round(float.RadiansToDegrees(rolled.Turned), 2)));
            Assert.True(Vector3.Distance(rolled.From, Vector3.UnitZ) < .001f);
            Assert.True(Vector3.Distance(rolled.Facing, right.Transformed(renderer.WorldTransformOf(world.Streamer!.Carried!, -1)).Up) < .001f);
            world.PlaceHere();
            Assert.Equal(2, map.Objects.Count);
            WorldConnector joined = right.Transformed(map.Objects[1].Transform);
            Assert.True(Vector3.Distance(joined.Center, seam) < .001f);
            Assert.True(Vector3.Distance(joined.Out, -Vector3.UnitX) < .001f);
            Assert.Equal(30, float.RadiansToDegrees(MathF.Acos(joined.Up.Z)), 2);
            Frame();
            world.PlaceHere();
            Assert.Equal(3, map.Objects.Count);
            Assert.True(Vector3.Distance(right.Transformed(map.Objects[2].Transform).Center, new(4, 0, 1)) < .001f);
            world.StopPlacing();
            world.Undo();
            Assert.Equal(2, map.Objects.Count);
            // Start a fresh placement on the open end under the pointer, with no triangle at its centre.
            TestWait.Until(() => { Frame(); return renderer.WorldDrawnCount == 2; }, "the joined pair");
            WorldToolSettings.KeepPlacing = false;
            world.Shelf.Place(Bench);
            host.PointerMoved!(32, 24);
            Frame();
            world.PlaceHere();
            Assert.Equal(3, map.Objects.Count);
            Assert.True(Vector3.Distance(left.Transformed(map.Objects[2].Transform).Center, Vector3.UnitZ) < .001f);
            Assert.Null(world.Placing);
            target.Destroy();
            Renderer(host) = null;
            tab.Maps.Close(map);
        }
        window.Close();
    }

    [AvaloniaFact]
    public void Surface_placement_uses_the_streamed_base_and_the_wheel_uses_the_toolbar_angle()
    {
        var (window, tab, world) = Open();
        GpuDevice gpu = TestGpu.Device();
        lock (gpu.Gate)
        {
            using var renderer = new ViewportRenderer(gpu);
            Renderer(world.Viewport) = renderer;
            var target = Target(gpu, renderer);
            var view = target.CreateView();
            world.Shelf.Place(Bench);
            WorldToolSettings.Placement = WorldPlacementMode.Surface;
            WorldToolSettings.SurfaceOffset.Value = .12f;
            WorldToolSettings.Snap = true;
            WorldToolSettings.RotateStep.Value = 22.5f;
            Assert.True(world.Viewport.WheelTurned!(2));
            TestWait.Until(() =>
            {
                world.Streamer!.Update(renderer, .1f, 13);
                renderer.RenderTo(view);
                return renderer.IsWorldReady(Bench.Asset);
            }, "the carried model");
            Vector3 point = new(4, 5, 6);
            world.CarryTo(point);
            // R puts each other side of it down in turn, then its bottom again.
            for (int i = 0; i < 6; i++)
            {
                world.Shortcut('R');
                world.CarryTo(point);
            }
            world.PlaceHere();
            EditedMap map = Assert.Single(tab.Maps!.Maps);
            PlacedObject placed = Assert.Single(map.Objects);
            Vector3 bottom = new(.5f, .5f, 0);
            Vector3 contact = Vector3.Transform(bottom, placed.Transform);
            Assert.True(Vector3.Distance(point + .12f * Vector3.UnitZ, contact) < .001f);
            Assert.Equal(45, float.RadiansToDegrees(MathF.Atan2(placed.Transform.M12, placed.Transform.M11)), 3);

            // The next is on the side chosen, and so is the one after it.
            WorldToolSettings.KeepPlacing = true;
            world.Shelf.Place(Bench);
            world.CarryTo(point);
            world.Shortcut('R');
            for (int i = 0; i < 2; i++)
            {
                world.CarryTo(point);
                world.PlaceHere();
                Assert.True(Vector3.Distance(-Vector3.UnitZ, Vector3.TransformNormal(Vector3.UnitY, map.Objects[^1].Transform)) < .001f);
            }
            world.StopPlacing();
            WorldToolSettings.KeepPlacing = false;
            target.Destroy();
            Renderer(world.Viewport) = null;
            tab.Maps.Close(map);
        }
        window.Close();
    }

    [AvaloniaFact]
    public void Placing_an_object_selects_it_for_an_immediate_drag_by_default()
    {
        var (window, tab, world) = Open();
        GpuDevice gpu = TestGpu.Device();
        lock (gpu.Gate)
        {
            using var renderer = new ViewportRenderer(gpu);
            Renderer(world.Viewport) = renderer;
            WorldToolSettings.Tool = WorldTool.Rotate;
            world.Shelf.Place(Bench);
            world.StopPlacing();
            Assert.Equal(WorldTool.Rotate, WorldToolSettings.Tool);
            world.Shelf.Place(Bench);
            world.PlaceHere();
            Assert.Empty(tab.Maps!.Maps);
            Assert.False(WorldToolSettings.Toolbar);
            Assert.Equal(WorldTool.Rotate, WorldToolSettings.Tool);

            world.CarryTo(Vector3.Zero);
            world.PlaceHere();
            EditedMap map = Assert.Single(tab.Maps.Maps);
            PlacedObject bench = Assert.Single(map.Objects);
            Assert.Null(world.Placing);
            Assert.Same(bench.Node, renderer.WorldPicked!.Node);
            Assert.True(world.ToolbarOverlay.IsWanted);
            Assert.True(world.Toolbar.ToolButton(WorldTool.Move).Sunken);
            DragFromOrigin(world, renderer);
            Assert.True(MathF.Abs(bench.Transform.Translation.X) > .2f);

            world.Undo();
            Assert.Equal(Vector3.Zero, bench.Transform.Translation);
            world.Undo();
            Assert.Empty(map.Objects);
            Assert.Null(renderer.WorldPicked);
            Renderer(world.Viewport) = null;
            tab.Maps.Close(map);
        }
        window.Close();
    }

    [AvaloniaFact]
    public void What_is_selected_follows_the_pointer_and_is_put_down_or_goes_back()
    {
        (bool toolbar, WorldTool tool, WorldPlacementMode placement) = (WorldToolSettings.Toolbar, WorldToolSettings.Tool, WorldToolSettings.Placement);
        var (window, tab, world) = Open();
        GpuDevice gpu = TestGpu.Device();
        lock (gpu.Gate)
        {
            using var renderer = new ViewportRenderer(gpu);
            Renderer(world.Viewport) = renderer;
            WorldToolSettings.KeepPlacing = false;
            WorldToolSettings.Placement = WorldPlacementMode.Pivot;
            void Put(Vector3 at)
            {
                world.Shelf.Place(Bench);
                world.CarryTo(at);
                world.PlaceHere();
            }
            Put(new Vector3(1, 2, 3));
            Put(new Vector3(5, 2, 3));
            PlacedObject[] benches = [.. Assert.Single(tab.Maps!.Maps).Objects];
            Vector3[] Stand() => [.. benches.Select(bench => bench.Transform.Translation)];

            // G takes the Move tool, and again what's selected: turned by the wheel, it goes where the pointer is.
            WorldToolSettings.Tool = WorldTool.Select;
            world.Shortcut('G');
            Assert.Equal(WorldTool.Move, WorldToolSettings.Tool);
            Assert.False(world.Moving);
            world.Shortcut('G');
            Assert.True(world.Moving);
            // The letters fly the camera meanwhile, and take no tool.
            Assert.False(world.Viewport.ToolKeys);
            world.Shortcut('S');
            Assert.Equal(WorldTool.Move, WorldToolSettings.Tool);
            Assert.True(world.Viewport.WheelTurned!(2));
            world.CarryTo(new Vector3(9, 9, 1));
            // A dial round it says how far, and goes after a moment, but for the arrow.
            world.DrawDial(renderer, .1f);
            Assert.Equal((new Vector3(9, 9, 1), 10f, 1f, 1f), (renderer.Dial!.Value.Dial.Centre,
                MathF.Round(float.RadiansToDegrees(renderer.Dial.Value.Dial.Turned), 2), renderer.Dial.Value.Shown, renderer.Dial.Value.ArrowShown));
            for (int i = 0; i < 15; i++)
                world.DrawDial(renderer, .1f);
            Assert.Equal((0f, 1f), (renderer.Dial!.Value.Shown, renderer.Dial.Value.ArrowShown));
            Assert.Equal(new Vector3(9, 9, 1), renderer.WorldTransformOf(benches[1].Node, -1).Translation);
            Assert.Equal([new(1, 2, 3), new(5, 2, 3)], Stand());

            // Escape puts it back, as it stood.
            world.StopPlacing();
            Assert.False(world.Moving);
            for (int i = 0; i < 4; i++)
                world.DrawDial(renderer, .1f);
            Assert.Null(renderer.Dial);
            Assert.True(world.Viewport.ToolKeys);
            Assert.Equal(benches[1].Transform, renderer.WorldTransformOf(benches[1].Node, -1));

            // So does its button, which is lit meanwhile, a second time.
            void Press() => world.Toolbar.Place.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
            Press();
            Assert.True(world.Moving && world.Toolbar.Place.Sunken);
            world.CarryTo(new Vector3(9, 9, 1));
            Press();
            Assert.False(world.Moving || world.Toolbar.Place.Sunken);
            Assert.Equal(benches[1].Transform, renderer.WorldTransformOf(benches[1].Node, -1));

            // Put down, it's one move to undo.
            Press();
            world.Viewport.WheelTurned!(2);
            world.CarryTo(new Vector3(9, 9, 1));
            world.PlaceHere();
            Assert.False(world.Moving || world.Toolbar.Place.Sunken);
            Assert.True(world.Toolbar.Place.IsEnabled);
            Assert.Equal([new(1, 2, 3), new(9, 9, 1)], Stand());
            Assert.Equal(10, 2 * MathF.Acos(benches[1].Rotation.W) * 180 / MathF.PI, 1);
            void Undo() => world.Undo();
            Undo();
            Assert.Equal([new(1, 2, 3), new(5, 2, 3)], Stand());

            // Several go by their middle, as far apart as they were.
            world.MapsPanel.Click(world.MapsPanel.Lines[1], chevron: false, twice: false);
            renderer.PickWorldPlacements(benches.Select(bench => new WorldPick(bench.Node.Asset, bench.Node, -1, bench.Transform)));
            world.StartMoving();
            world.CarryTo(new Vector3(20, 2, 0));
            world.PlaceHere();
            Assert.Equal([new(18, 2, 0), new(22, 2, 0)], Stand());

            // Undo while they follow the pointer only puts them back.
            world.StartMoving();
            world.CarryTo(new Vector3(50, 50, 0));
            Undo();
            Assert.False(world.Moving);
            Assert.Equal([new(18, 2, 0), new(22, 2, 0)], Stand());
            Undo();
            Assert.Equal([new(1, 2, 3), new(5, 2, 3)], Stand());
            Renderer(world.Viewport) = null;
            tab.Maps.Close(tab.Maps.Maps[0]);
        }
        (WorldToolSettings.Toolbar, WorldToolSettings.Tool, WorldToolSettings.Placement) = (toolbar, tool, placement);
        window.Close();
    }

    [AvaloniaFact]
    public void An_object_picked_on_the_shelf_is_placed_undone_deleted_and_saved()
    {
        var (window, tab, world) = Open();
        GpuDevice gpu = TestGpu.Device();
        lock (gpu.Gate)
        {
            using var renderer = new ViewportRenderer(gpu);
            Renderer(world.Viewport) = renderer;
            StatusBar status = Find<StatusBar>(window);
            Assert.False(world.MapsPanel.IsVisible);
            // The shelf brings the maps' panel.
            world.Shortcut('O');
            TestWait.Pump(50);
            Assert.True(world.MapsPanel.IsVisible);
            Assert.Null(world.Shelf.PlaceIn);
            Assert.False(world.MapsPanel.Dotted);

            // Nothing's placed until the pointer finds a surface; then in a map made for it.
            WorldToolSettings.KeepPlacing = true;
            WorldToolSettings.Tool = WorldTool.Rotate;
            world.Shelf.Place(Bench);
            Assert.Same(Bench, world.Placing);
            Assert.Equal(WorldTool.Rotate, WorldToolSettings.Tool);
            Assert.True(Find<StatusBar>(window).WorldText.IsVisible);
            world.PlaceHere();
            Assert.Empty(tab.Maps!.Maps);
            Assert.Equal(WorldTool.Rotate, WorldToolSettings.Tool);
            world.CarryTo(new Vector3(1, 2, 3));
            world.PlaceHere();
            Assert.Equal(WorldTool.Move, WorldToolSettings.Tool);
            Assert.Same(Bench, world.Placing);
            Assert.Null(renderer.WorldPicked);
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
            Assert.False(world.Viewport.WheelTurned!(1));
            TestWait.Pump(50);
            Assert.Equal(["new_map", "prop_bench", "prop_bench"], world.MapsPanel.Lines.Select(line => line.Object?.Item.Name ?? line.Map.Name));
            Assert.Equal("new_map", world.Shelf.PlaceIn);
            Assert.True(world.MapsPanel.Rows.First().Dotted);

            // Picked in the panel, it's picked in the world, and Delete takes it away; undo and redo go through all of it.
            world.MapsPanel.Click(world.MapsPanel.Lines[1], chevron: false, twice: false);
            Assert.Same(bench.Node, renderer.WorldPicked!.Node);
            Assert.True(world.Toolbar.Place.IsEnabled);
            window.KeyPressQwerty(PhysicalKey.Delete, RawInputModifiers.None);
            Assert.Null(renderer.WorldPicked);
            Assert.DoesNotContain(bench, map.Objects);
            void Press(ChromeToolButton button) => button.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
            world.Undo();
            Assert.Same(bench, map.Objects[0]);
            // From the Edit menu, or by its keys with the keyboard in a panel.
            MenuRow menus = Find<MenuRow>(window);
            string Edit(string? choose = null)
            {
                menus.Toggle(menus.EditButton);
                TestWait.Pump(50);
                RetroMenuItem[] items = [.. menus.MenuFor(menus.EditButton).Items.OfType<RetroMenuItem>().Where(item => item.IsVisible && item.Text is "Undo" or "Redo")];
                string can = string.Join(", ", items.Where(item => item.IsVisible).Select(item => $"{item.Text} {item.IsEnabled}"));
                if (choose is not null)
                    items.First(item => item.IsVisible && item.Text == choose).RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(MenuItem.ClickEvent));
                else
                    menus.Toggle(menus.EditButton);
                TestWait.Pump(50);
                return can;
            }
            Assert.Equal("Undo True, Redo True", Edit("Undo"));
            Assert.Single(map.Objects);
            window.KeyPressQwerty(PhysicalKey.Z, RawInputModifiers.Control);
            Assert.Empty(map.Objects);
            Assert.False(world.CanUndo);
            Assert.Equal("Undo False, Redo True", Edit());
            Assert.False(world.MapsPanel.Dotted);
            world.Redo();
            world.Redo();
            Assert.Equal(2, map.Objects.Count);

            // Renamed in its row.
            MapRow row = world.MapsPanel.Rows.First();
            Point Written(Visual text) => text.TranslatePoint(new Point(0, text.Bounds.Height / 2), row)!.Value;
            Point stood = Written(row.GetVisualDescendants().OfType<TextBlock>().First(text => text.Text == "new_map"));
            world.MapsPanel.Rename(map);
            TestWait.Pump(50);
            FlatTextField field = row.Field!;
            Assert.True(field.IsKeyboardFocusWithin);
            // The row is the field, with the name where it stood, and nothing after it.
            Assert.Equal(stood, Written(field.GetVisualDescendants().OfType<Avalonia.Controls.Presenters.TextPresenter>().Single()));
            Assert.Equal((Hikari.Theme.InsetBg, Hikari.Theme.Accent, false), (row.Background, row.BorderBrush, row.Dotted));
            Assert.Null(world.MapsPanel.ProblemSaid);
            field.Text = "a-b";
            Assert.True(field.Invalid);
            Assert.Equal((Hikari.Theme.Error, "Use a to z, 0 to 9 and _ only"), (row.BorderBrush, world.MapsPanel.ProblemSaid));
            window.KeyPressQwerty(PhysicalKey.Enter, RawInputModifiers.None);
            Assert.Equal("new_map", map.Name);
            field.Text = "Legion bench";
            Assert.Equal((Hikari.Theme.Accent, null), (row.BorderBrush, world.MapsPanel.ProblemSaid));
            window.KeyPressQwerty(PhysicalKey.Enter, RawInputModifiers.None);
            Assert.Equal("legion_bench", map.Name);
            Assert.Null(row.Field);
            Assert.True(row.Dotted);
            // Left with a name it can't have, it keeps its own, and what's wrong isn't said any more.
            world.MapsPanel.Rename(map);
            TestWait.Pump(50);
            row.Field!.Text = "";
            Assert.NotNull(world.MapsPanel.ProblemSaid);
            window.KeyPressQwerty(PhysicalKey.Escape, RawInputModifiers.None);
            Assert.Equal(("legion_bench", null), (map.Name, world.MapsPanel.ProblemSaid));
            // One made past the foot of the list is brought up and named there too, what's wrong said over it.
            EditedMap[] more = [.. Enumerable.Range(0, 60).Select(_ => tab.Maps!.New())];
            TestWait.Pump(50);
            world.MapsPanel.NewMap();
            TestWait.Pump(300);
            EditedMap last = tab.Maps!.Maps[^1];
            MapRow foot = world.MapsPanel.Rows.Single(each => each.Line!.Map == last);
            Assert.Equal((last, true), (world.MapsPanel.Renaming, foot.Field?.IsKeyboardFocusWithin));
            window.KeyTextInput("-");
            Assert.Equal(("-", "Use a to z, 0 to 9 and _ only"), (foot.Field!.Text, world.MapsPanel.ProblemSaid));
            window.KeyPressQwerty(PhysicalKey.Escape, RawInputModifiers.None);
            foreach (EditedMap each in more.Append(last))
                tab.Maps!.Close(each);
            TestWait.Pump(50);

            // Saved from the project's menu, to a folder picked there: closed, nothing is.
            Assert.True(world.MapsPanel.Dotted);
            Assert.False(status.MapsText.IsVisible);
            MenuRowItem Row(string text)
            {
                if (world.MapsPanel.ProjectMenu is null)
                    Press(world.MapsPanel.ProjectButton);
                MenuRowItem? row = null;
                TestWait.Until(() => (row = world.MapsPanel.ProjectMenu!.GetVisualDescendants().OfType<MenuRowItem>().FirstOrDefault(item => item.Text == text)) is not null, text);
                return row!;
            }
            Assert.Equal((true, "1 changed"), (Row("Save all").IsEnabled, Row("Save all").Shortcut));
            string folder = Directory.CreateDirectory(Path.Combine(tab.Provider.GamePath, "..", "my maps")).FullName;
            SaveMapsDialog Sheet()
            {
                Row("Save to folder…").Trigger();
                return Current();
            }
            SaveMapsDialog sheet = Sheet();
            Assert.False(sheet.SaveButton.IsEnabled);
            Press(sheet.CancelButton);
            TestWait.Until(() => !sheet.IsOpen, "the sheet closed");
            Assert.True(map.Changed);
            sheet = Sheet();
            Dialogs.Folders.Enqueue(folder);
            Pick(sheet, "Choose a folder…");
            Assert.Equal(folder, sheet.FolderCombo.CurrentValue);
            Assert.False(sheet.Replaces("legion_bench"));
            sheet.BoxOf("legion_bench").IsChecked = false;
            Assert.False(sheet.SaveButton.IsEnabled);
            sheet.BoxOf("legion_bench").IsChecked = true;
            Press(sheet.SaveButton);
            TestWait.Until(() => !map.Changed, "the map saved");
            string file = Path.Combine(folder, "legion_bench.ymap");
            Assert.Equal(file, map.File);
            Assert.True(status.MapsText.IsVisible);
            Assert.StartsWith("Saved legion_bench to ", status.MapsText.Text);
            Assert.EndsWith("my maps", status.MapsText.Text);
            Assert.False(world.MapsPanel.Dotted);
            Assert.Equal(2, Ymap.Read(File.ReadAllBytes(file)).Entities.Count);
            Assert.Equal([file], Directory.GetFiles(folder));

            // Ctrl+S writes it over without asking, as it has its file.
            tab.Maps.Move(bench, At(0, 0, 0));
            window.KeyPressQwerty(PhysicalKey.S, RawInputModifiers.Control);
            TestWait.Until(() => !map.Changed, "the map saved again");

            // Another whose name is there already says it replaces it; left out, it stays as it is.
            string theirs = Path.Combine(folder, "other.ymap");
            File.WriteAllText(theirs, "mine");
            EditedMap other = tab.Maps.New("other");
            Put(tab.Maps, other, Bin, At(0, 0, 0));
            tab.Maps.Move(bench, At(1, 0, 0));
            window.KeyPressQwerty(PhysicalKey.S, RawInputModifiers.Control);
            sheet = Current();
            Assert.True(sheet.Replaces("other"));
            Assert.False(sheet.Replaces("legion_bench"));
            sheet.BoxOf("other").IsChecked = false;
            Assert.False(sheet.Replaces("other"));
            Press(sheet.SaveButton);
            TestWait.Until(() => !map.Changed, "the one ticked saved");
            Assert.True(other.Changed);
            Assert.Equal("mine", File.ReadAllText(theirs));

            // By itself: where it's asked for, under the name given there; not over another map's file.
            Dialogs.SaveFiles.Enqueue(null);
            Assert.False(Done(MapSaving.Save(tab.Maps, other)));
            Assert.Equal(("other.ymap", folder), (Dialogs.Requests[^1].Title, Dialogs.Requests[^1].StartPath));
            Dialogs.SaveFiles.Enqueue(file);
            Assert.False(Done(MapSaving.SaveAs(tab.Maps, other)));
            Assert.Equal("other", other.Name);
            string away = Directory.CreateDirectory(Path.Combine(folder, "away")).FullName;
            Dialogs.SaveFiles.Enqueue(Path.Combine(away, "Bins.ymap"));
            Assert.True(Done(MapSaving.Save(tab.Maps, other)));
            Assert.Equal(("bins", false, true), (other.Name, other.Changed, File.Exists(Path.Combine(away, "bins.ymap"))));
            Assert.Equal([away, folder], WorldToolSettings.MapsFolders(tab.Maps.Edition.Id));

            // Each goes back to its own folder until one is picked for both.
            tab.Maps.Move(bench, At(2, 0, 0));
            tab.Maps.Move(other.Objects[0], At(2, 0, 0));
            sheet = Sheet();
            Assert.Equal("Each in its own folder", sheet.FolderCombo.DisplayText);
            Pick(sheet, MapSaving.Shorten(away, 50));
            Assert.Equal(away, sheet.FolderCombo.CurrentValue);
            Press(sheet.SaveButton);
            TestWait.Until(() => !map.Changed && !other.Changed, "both saved");
            Assert.Equal(Path.Combine(away, "legion_bench.ymap"), map.File);
            Renderer(world.Viewport) = null;
            // Nothing unsaved is left for another test's window to ask about.
            foreach (EditedMap open in tab.Maps.Maps.ToArray())
                tab.Maps.Close(open);
        }
        window.Close();

        SaveMapsDialog Current()
        {
            SaveMapsDialog? found = null;
            TestWait.Until(() => (found = window.OwnedWindows.Prepend(window).SelectMany(each => each.GetVisualDescendants()).OfType<SaveMapsDialog>().FirstOrDefault(each => each.IsOpen)) is not null, "the sheet");
            return found!;
        }

        // Clicked, as one that's chosen already has to answer too.
        static void Pick(SaveMapsDialog sheet, string folder)
        {
            FlatComboBoxItem? option = null;
            sheet.FolderCombo.IsDropDownOpen = true;
            TestWait.Until(() => (option = sheet.FolderCombo.GetRealizedContainers().OfType<FlatComboBoxItem>().FirstOrDefault(row => row.Label == folder)) is { Bounds.Width: > 0 },
                "the folders");
            var top = TopLevel.GetTopLevel(option)!;
            Point at = option!.TranslatePoint(option.Bounds.Center - option.Bounds.Position, top)!.Value;
            top.MouseDown(at, MouseButton.Left);
            top.MouseUp(at, MouseButton.Left);
            TestWait.Pump(20);
        }

        static bool Done(Task<bool> save)
        {
            TestWait.Until(() => save.IsCompleted, "the save");
            return save.Result;
        }
    }

    [UnsafeAccessor(UnsafeAccessorKind.Field, Name = "Drawing")]
    private static extern ref Action<ViewportRenderer, float>? Drawing(ViewportHost host);

    [UnsafeAccessor(UnsafeAccessorKind.Field, Name = "surfaceWidth")]
    private static extern ref int SurfaceWidth(ViewportHost host);

    [UnsafeAccessor(UnsafeAccessorKind.Field, Name = "surfaceHeight")]
    private static extern ref int SurfaceHeight(ViewportHost host);

    private static void DragFromOrigin(WorldView world, ViewportRenderer renderer)
    {
        (SurfaceWidth(world.Viewport), SurfaceHeight(world.Viewport)) = (640, 480);
        renderer.Resize(640, 480);
        renderer.Camera.Frame(new Vector3(0, -8, 3), 20);
        renderer.Camera.Free = true;
        renderer.Camera.Place(new Vector3(0, -8, 3), -MathF.PI / 2, .3f);
        ITransformGizmo gizmo = TransformGizmos.For(WorldTool.Move, Matrix4x4.Identity, false, renderer.Camera, 480)!;
        (int x, int y) = Enumerable.Range(0, 640 * 480).Select(at => (at % 640, at / 640)).First(at => gizmo.HandleAt(renderer.Camera, 640, 480, new Vector2(at.Item1, at.Item2)) == GizmoHandle.X);
        Assert.True(world.Viewport.HandlePressed!(x, y));
        world.Viewport.HandleDragged!(x + 60, y);
        Drawing(world.Viewport)!(renderer, .01f);
        world.Viewport.HandleReleased!();
    }

    [AvaloniaFact]
    public void Several_objects_are_picked_in_the_panel_and_dragged_deleted_and_undone_as_one()
    {
        var (window, tab, world) = Open();
        (bool toolbar, WorldTool tool, bool snap, bool local) = (WorldToolSettings.Toolbar, WorldToolSettings.Tool, WorldToolSettings.Snap, WorldToolSettings.Local);
        GpuDevice gpu = TestGpu.Device();
        lock (gpu.Gate)
        {
            using var renderer = new ViewportRenderer(gpu);
            Renderer(world.Viewport) = renderer;
            MapEdits maps = tab.Maps!;
            EditedMap park = maps.New("park"), street = maps.New("street");
            PlacedObject[] placed = [Put(maps, park, Bench, At(-2, 0, 0)), Put(maps, park, Bin, At(0, 0, 0)), Put(maps, park, Bench, At(2, 0, 0)), Put(maps, street, Bin, At(9, 0, 0))];
            WorldToolSettings.Maps = true;
            TestWait.Pump(50);
            MapsPanel panel = world.MapsPanel;
            void Click(PlacedObject on, KeyModifiers keys = KeyModifiers.None) => panel.Click(panel.Lines.Single(line => line.Object == on), chevron: false, twice: false, keys);
            string Picked() => string.Join(",", renderer.WorldPicks.Select(pick => Array.FindIndex(placed, each => each.Node == pick.Node)));
            string Lit() => string.Join(",", panel.Rows.Where(row => panel.IsPicked(row.Line!)).Select(row => Array.IndexOf(placed, row.Line!.Object)));

            // Ctrl adds and leaves out, Shift takes those to it, Ctrl+A a map's.
            Click(placed[2]);
            Click(placed[0], KeyModifiers.Control);
            Assert.Equal(("2,0", "0,2"), (Picked(), Lit()));
            Click(placed[2], KeyModifiers.Control);
            Assert.Equal(("0", "0"), (Picked(), Lit()));
            Click(placed[2]);
            Click(placed[0], KeyModifiers.Shift);
            Assert.Equal(("2,1,0", "0,1,2"), (Picked(), Lit()));
            Click(placed[3], KeyModifiers.Shift);
            Assert.Equal(("2,3", "2,3"), (Picked(), Lit()));
            // Past its map's heading and its map.
            for (int i = 0; i < 3; i++)
                window.KeyPressQwerty(PhysicalKey.ArrowUp, RawInputModifiers.None);
            window.KeyPressQwerty(PhysicalKey.ArrowUp, RawInputModifiers.Shift);
            Assert.Equal(("2,1", "1,2"), (Picked(), Lit()));
            window.KeyPressQwerty(PhysicalKey.A, RawInputModifiers.Control);
            Assert.Equal(("0,1,2", "0,1,2"), (Picked(), Lit()));

            // A drag on the gizmo, in the middle of them, moves them all, and one undo takes it back.
            WorldToolSettings.Toolbar = true;
            (WorldToolSettings.Tool, WorldToolSettings.Snap, WorldToolSettings.Local) = (WorldTool.Move, false, false);
            Assert.StartsWith("3 objects   |   Middle   X 0.00", world.Strip.Text);
            DragFromOrigin(world, renderer);
            float[] Where() => [.. placed.Select(each => each.Transform.Translation.X)];
            float moved = placed[1].Transform.Translation.X;
            Assert.True(MathF.Abs(moved) > .2f);
            foreach (var (now, before) in Where().Zip([-2 + moved, moved, 2 + moved, 9]))
                Assert.Equal(before, now, .001f);
            Assert.Equal(placed[2].Transform, renderer.WorldTransformOf(placed[2].Node, -1));
            void Press(ChromeToolButton button) => button.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
            world.Undo();
            Assert.Equal([-2, 0, 2, 9], Where());
            Assert.False(world.CanUndo);
            Assert.Equal("0,1,2", Picked());

            // Deleted, all of them go, and one undo has them back in their places.
            Click(placed[3], KeyModifiers.Control);
            window.KeyPressQwerty(PhysicalKey.Delete, RawInputModifiers.None);
            Assert.Equal((0, 0, ""), (park.Objects.Count, street.Objects.Count, Picked()));
            world.Undo();
            Assert.Equal(placed, park.Objects.Concat(street.Objects));
            Assert.False(world.CanUndo);

            // Escape lets go of all of them; the menu of several is about them all.
            Click(placed[0]);
            Click(placed[3], KeyModifiers.Control);
            world.OpenMenu(new Avalonia.Point(10, 10));
            MenuRowItem[] items = [];
            TestWait.Until(() => (items = [.. world.Menu!.GetVisualDescendants().OfType<MenuRowItem>()]).Length > 0, "the menu's rows");
            Assert.Equal("Duplicate, Delete, Copy names", string.Join(", ", items.Select(item => item.Text)));
            Assert.Contains("in 2 maps", world.Menu!.GetVisualDescendants().OfType<TextBlock>().Select(text => text.Text));
            items[1].Trigger();
            Assert.Equal((2, 0), (park.Objects.Count, street.Objects.Count));
            maps.Close(street);
            maps.Close(park);
            Renderer(world.Viewport) = null;
        }
        (WorldToolSettings.Toolbar, WorldToolSettings.Tool, WorldToolSettings.Snap, WorldToolSettings.Local) = (toolbar, tool, snap, local);
        window.Close();
    }

    // No key down and the time standing still, whatever the keyboard and the machine do meanwhile.
    private sealed class NoKeys : IDisposable
    {
        private readonly Func<int, bool> before = ViewportHost.KeyHeld;

        public NoKeys()
        {
            ViewportHost.KeyHeld = _ => false;
            Hikari.MotionClock.Hold();
        }

        public void Dispose()
        {
            ViewportHost.KeyHeld = before;
            Hikari.MotionClock.Release();
        }
    }

    [AvaloniaFact]
    public void W_and_S_are_shortcuts_tapped_and_fly_held_or_pressed_on_the_move()
    {
        [UnsafeAccessor(UnsafeAccessorKind.Method, Name = "Handle")]
        static extern nint? Handle(ViewportHost host, nint window, uint message, nuint key, nint data);

        const uint down = 0x100, up = 0x101, rightDown = 0x204, rightUp = 0x205;
        GpuDevice gpu = TestGpu.Device();
        lock (gpu.Gate)
        {
            using var keys = new NoKeys();
            using var renderer = new ViewportRenderer(gpu);
            renderer.Camera.Free = true;
            var host = new ViewportHost { World = true, ToolKeys = true };
            Renderer(host) = renderer;
            string told = "";
            host.ShortcutPressed += key => told += key;
            string Told(params (uint Message, char Key)[] messages)
            {
                told = "";
                foreach (var (message, key) in messages)
                    Handle(host, 0, message, key, 1);
                TestWait.Pump(20);
                return told;
            }
            // Tests' keys come faster than a tap, and the clock is moved on by hand.
            [UnsafeAccessor(UnsafeAccessorKind.Field, Name = "flewAt")]
            static extern ref long FlewAt(ViewportHost host);
            // The others as they go down, once however long they're held; these once let go of.
            Assert.Equal("G", Told((down, 'G'), (up, 'G')));
            Handle(host, 0, down, 'G', 1 << 30);
            Assert.Equal("", Told((down, 'S')));
            Assert.Equal("S", Told((up, 'S')));
            // Flying with a button held, whichever went down first, picks no tool.
            Assert.Equal("", Told((down, 'S'), (rightDown, '\0'), (up, 'S'), (down, 'W'), (up, 'W'), (rightUp, '\0')));
            Assert.Equal("W", Told((down, 'W'), (up, 'W')));
            // A tap waits to fly; held past one, it flies and picks no tool.
            Handle(host, 0, down, 'S', 1);
            Assert.True(host.Waits('S'));
            Hikari.MotionClock.Skip(ViewportHost.TapWait);
            Assert.False(host.Waits('S'));
            Assert.Equal("", Told((up, 'S')));
            // Let go of as soon as it began to fly, the camera stays where it took it and no tool is picked.
            Vector3 eye = renderer.Camera.Eye;
            Handle(host, 0, down, 'S', 1);
            Hikari.MotionClock.Skip(ViewportHost.TapWait);
            Assert.False(host.Waits('S'));
            renderer.Camera.Fly(-1, 0, 0, .05f);
            Vector3 flown = renderer.Camera.Eye;
            Assert.NotEqual(eye, flown);
            Assert.Equal("", Told((up, 'S')));
            Assert.Equal(flown, renderer.Camera.Eye);
            // Another that flies pressed after it: it was to fly.
            Assert.Equal("", Told((down, 'W'), (down, 'D'), (up, 'D'), (up, 'W')));
            // Just after flying it flies at once, however soon it's let go of.
            FlewAt(host) = Hikari.MotionClock.Timestamp;
            Handle(host, 0, down, 'S', 1);
            Assert.False(host.Waits('S'));
            renderer.Camera.Fly(-1, 0, 0, .05f);
            flown = renderer.Camera.Eye;
            Assert.Equal("", Told((up, 'S')));
            Assert.Equal(flown, renderer.Camera.Eye);
            Hikari.MotionClock.Skip(TimeSpan.FromSeconds(1));
            Assert.Equal("W", Told((down, 'W'), (up, 'W')));
            // The rest only fly.
            Assert.Equal("", Told((down, 'A'), (up, 'A'), (down, 'E'), (up, 'E')));
            // Where they aren't tools' keys they're told as the others are.
            host.ToolKeys = false;
            Assert.Equal("S", Told((down, 'S')));
            Renderer(host) = null;
        }
    }

    [AvaloniaFact]
    public void With_the_look_held_clicks_and_drags_are_on_what_is_in_the_middle_of_the_view()
    {
        [UnsafeAccessor(UnsafeAccessorKind.Method, Name = "Handle")]
        static extern nint? Handle(ViewportHost host, nint window, uint message, nuint key, nint data);
        [UnsafeAccessor(UnsafeAccessorKind.Method, Name = "TellPointer")]
        static extern void TellPointer(ViewportHost host, OrbitCamera camera);

        const uint move = 0x200, leftDown = 0x201, leftUp = 0x202, rightDown = 0x204, rightUp = 0x205, focusLost = 0x8;
        GpuDevice gpu = TestGpu.Device();
        lock (gpu.Gate)
        {
            using var keys = new NoKeys();
            using var renderer = new ViewportRenderer(gpu);
            var host = new ViewportHost { World = true };
            Renderer(host) = renderer;
            (SurfaceWidth(host), SurfaceHeight(host)) = (640, 480);
            List<(int, int, bool, bool)> clicks = [];
            (int, int)? over = null, dragged = null;
            int changes = 0, released = 0;
            bool onHandle = false;
            host.PixelClicked += (x, y, right, adds) => clicks.Add((x, y, right, adds));
            host.LookHeldChanged += () => changes++;
            host.PointerMoved = (x, y) => over = (x, y);
            host.HandlePressed = (_, _) => onHandle;
            host.HandleDragged = (x, y) => dragged = (x, y);
            host.HandleReleased = () => released++;
            // Only a free camera's, asked to look always.
            host.HoldLook();
            host.LookAlways = true;
            host.HoldLook();
            Assert.False(host.LookHeld);
            renderer.Camera.Free = true;
            // The click that gives it the mouse picks nothing; the next ones are on the middle, wherever the pointer is.
            Handle(host, 0, leftDown, 1, 5 | 5 << 16);
            Assert.True(host.LookHeld);
            Handle(host, 0, leftUp, 0, 5 | 5 << 16);
            Handle(host, 0, leftDown, 1, 5 | 5 << 16);
            Handle(host, 0, leftUp, 0, 5 | 5 << 16);
            Handle(host, 0, leftDown, 9, 0);
            Handle(host, 0, leftUp, 8, 0);
            Handle(host, 0, rightDown, 2, 0);
            Handle(host, 0, rightUp, 0, 0);
            TestWait.Pump(30);
            Assert.Equal([(320, 240, false, false), (320, 240, false, true), (320, 240, true, false)], clicks);
            Assert.True(host.LookHeld);
            TellPointer(host, renderer.Camera);
            Assert.Equal((320, 240), over);
            // A handle in the middle is dragged by looking elsewhere.
            onHandle = true;
            Handle(host, 0, leftDown, 1, 0);
            Handle(host, 0, move, 1, 330 | 240 << 16);
            TellPointer(host, renderer.Camera);
            Assert.Null(dragged);
            renderer.Camera.Look(40, 0);
            TellPointer(host, renderer.Camera);
            Assert.Equal((320, 240), dragged);
            Handle(host, 0, leftUp, 0, 0);
            Assert.Equal((1, 1), (released, changes));
            // W and S still take their tools, tapped.
            string told = "";
            host.ToolKeys = true;
            host.ShortcutPressed += key => told += key;
            Handle(host, 0, 0x100, 'S', 1);
            Handle(host, 0, 0x101, 'S', 1);
            TestWait.Pump(20);
            Assert.Equal("S", told);
            // Given back when asked, or as the keyboard goes; a handle still held is let go of.
            Handle(host, 0, leftDown, 1, 0);
            Assert.True(host.ReleaseLook());
            Assert.False(host.ReleaseLook());
            Assert.Equal((2, 2), (released, changes));
            // With the pointer back, the handles are under it again.
            Handle(host, 0, leftDown, 1, 5 | 5 << 16);
            Assert.False(host.LookHeld);
            Handle(host, 0, leftUp, 0, 0);
            host.HoldLook();
            Handle(host, 0, focusLost, 0, 0);
            Assert.False(host.LookHeld);
            host.HoldLook();
            host.LookAlways = false;
            Assert.False(host.LookHeld);
            TestWait.Pump(30);
            Assert.Equal(3, clicks.Count);
            Renderer(host) = null;
        }
    }

    [AvaloniaFact]
    public void A_click_with_Ctrl_or_Shift_adds_to_what_is_picked_and_goes_past_the_gizmo()
    {
        [UnsafeAccessor(UnsafeAccessorKind.Method, Name = "Handle")]
        static extern nint? Handle(ViewportHost host, nint window, uint message, nuint key, nint data);

        GpuDevice gpu = TestGpu.Device();
        lock (gpu.Gate)
        {
            using var renderer = new ViewportRenderer(gpu);
            var host = new ViewportHost { World = true };
            Renderer(host) = renderer;
            (SurfaceWidth(host), SurfaceHeight(host)) = (64, 48);
            List<bool> clicks = [];
            int taken = 0;
            host.PixelClicked += (_, _, _, adds) => clicks.Add(adds);
            host.HandlePressed = (_, _) => ++taken > 0;
            foreach (nuint keys in new nuint[] { 0x8, 0x4, 0 })
            {
                Handle(host, 0, 0x0201, keys | 1, 0);
                Handle(host, 0, 0x0202, keys, 0);
            }
            TestWait.Pump(30);
            Assert.Equal([true, true], clicks);
            Assert.Equal(1, taken);
            Renderer(host) = null;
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
        session.UnsavedPrompt.DiscardButton.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
        TestWait.Until(() => session.Tabs.Tabs.Count == 1 && !session.Tabs.Tabs.Contains(tab), "the tab closed");
        // Let go of, it isn't asked about again.
        Assert.Empty(maps.Maps);
        window.Close();
        Assert.False(window.IsVisible);
    }
}
