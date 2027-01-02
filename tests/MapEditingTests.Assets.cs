using System.Diagnostics;
using System.Numerics;
using Avalonia.Headless.XUnit;
using Avalonia.VisualTree;
using CommonFury.Hashing;
using CommonFury.Numerics;
using FiveFury;
using FiveFury.Assets;
using FiveFury.Ytyp;
using HikariHopper.Core;
using HikariHopper.Games.Gta5.World;
using HikariHopper.Rendering;
using HikariHopper.Rendering.World;
using HikariHopper.ViewModels;
using HikariHopper.Views;
using Xunit;

namespace HikariHopper.Tests;

// A mod's own objects, models and textures in the world.
public sealed partial class MapEditingTests
{
    private static BaseArchetypeDef Archetype(string name, float distance = 0, ArchetypeAssetType type = ArchetypeAssetType.Drawable) => new()
    {
        Name = new Hash32(name),
        AssetName = new Hash32(name),
        TextureDictionary = new Hash32($"{name}_txd"),
        AssetType = type,
        LodDistance = distance,
        BoundingSphere = new Sphere3(new(0, 0, 1), 2),
        Bounds = new Aabb3(new(-1), new(1)),
    };

    private static byte[] Types(params BaseArchetypeDef[] archetypes)
    {
        var types = new Ytyp { Name = new Hash32("types") };
        types.Archetypes.AddRange(archetypes);
        return types.Write(GameTarget.Legacy);
    }

    // A map with an object for each X, twice its size.
    private static byte[] MapWith(string name, params float[] across)
    {
        MapEdits edits = Edits();
        EditedMap map = edits.New("made");
        foreach (float x in across)
            Put(edits, map, Bench with { Hash = new Hash32(name).Value }, Matrix4x4.CreateScale(2) * At(x, 0, 0));
        return new GtaMapFormat(GameTarget.Legacy).Write(map);
    }

    private static readonly WorldAssetKey Kiosk = new(new Hash32("kiosk").Value, 2, 0, new Hash32("kiosk_txd").Value);

    [AvaloniaFact]
    public void A_projects_own_objects_are_known_to_its_maps_and_the_shelf_as_its_files_come_and_go()
    {
        var (window, tab, world) = Open(root => GameWorldOf(root, GameTarget.Legacy));
        MapEdits maps = tab.Maps!;
        WorldIndex index = tab.WorldIndex!;
        string mod = Directory.CreateDirectory(Path.Combine(tab.Provider.GamePath, "..", "beach")).FullName;
        string model = FileOf(mod, "kiosk.ydr", TestDrawables.Triangle());
        // One with a model of its own, one drawn with the game's, and one nobody has a model of.
        BaseArchetypeDef bench = Archetype("bench_too", 70);
        bench.AssetName = new Hash32(Bench.Asset.Hash);
        string types = FileOf(mod, "beach.ytyp", Types(Archetype("kiosk"), bench, Archetype("ghost")));
        string broken = FileOf(mod, "broken.ytyp");
        FileOf(mod, "area_two.ymap", MapWith("kiosk", 1, 2));
        Assert.True(Finished(world.OpenProject(mod)));
        TestWait.Until(() => maps.Maps.Count == 1, "its map");
        ProjectAssets assets = Assert.IsType<GtaProjectAssets>(index.Project);
        Assert.Equal(["kiosk", (index.NameOf(bench.Name.Value))], assets.Objects.Select(item => item.Name).OrderByDescending(name => name));
        WorldObject kiosk = index.FindObject(Kiosk.Hash)!;
        // Its archetype doesn't say how far it's seen from.
        Assert.Equal((Kiosk, 2f, 100f, "beach.ytyp"), (kiosk.Asset, kiosk.Radius, kiosk.Distance, kiosk.File));
        Assert.Equal([broken], maps.Project!.Problems.Keys);
        TestWait.Until(() => maps.Note.StartsWith("Couldn't read broken.ytyp: ", StringComparison.Ordinal), "what's wrong with the other types");
        PlacedObject[] placed = [.. maps.Maps[0].Objects];
        Assert.All(placed, each => Assert.Equal((kiosk, true, Kiosk), (each.Item, each.Known, each.Node.Asset)));
        Assert.Equal(2, maps.Drawn().Shown.Count);
        Assert.Equal((true, false), (assets.Has(Kiosk), assets.Has(Bench.Asset)));

        // On the shelf they're in a folder of the project's, before the game's.
        WorldToolSettings.Objects = true;
        TestWait.Until(() => world.Shelf.Found.Count == 4, "the shelf");
        Assert.Contains(world.Shelf.Folders.Lines, line => line.Name == "beach" && line.Folder!.Objects.Count == 2);
        Assert.Contains(kiosk, world.Shelf.Found);

        // Its types gone, nothing's known of them but where they stand; back as an object of a fixed size, they stand as such.
        WorldEntityId[] ids = [.. placed.Select(each => each.Node.Id)];
        maps.Move(placed[1], At(9, 0, 0));
        maps.Maps[0].Changed = false;
        File.Delete(types);
        TestWait.Until(() => placed.All(each => !each.Known), "the types that went");
        Assert.Empty(maps.Drawn().Shown);
        Assert.Equal(2, placed[0].Scale.XY, 3);
        File.Move(model, Path.ChangeExtension(model, ".yft"));
        File.WriteAllBytes(types, Types(Archetype("kiosk", 50, ArchetypeAssetType.Fragment)));
        TestWait.Until(() => placed.All(each => each is { Known: true, Item.FixedSize: true }), "the types that came back");
        Assert.Equal(ids, placed.Select(each => each.Node.Id));
        Assert.All(placed, each => Assert.Same(each, maps.Find(each.Node)));
        Assert.Equal((1f, 1f), (MathF.Round(placed[0].Scale.XY, 3), placed[0].Transform.Translation.X));
        Assert.Equal((9f, true, 2f), (placed[1].Transform.Translation.X, placed[1].Moved, placed[1].Original.Translation.X));
        Assert.False(maps.Maps[0].Changed);

        // Written again, it's another; closed, only the game's are left.
        ProjectAssets before = index.Project!;
        FileOf(mod, "signs.ytd");
        TestWait.Until(() => index.Project != before, "the textures that came");
        Assert.True(Finished(world.CloseProject().ContinueWith(_ => true)));
        TestWait.Until(() => index.Project is null, "the project gone from the world");
        Assert.Null(index.FindObject(Kiosk.Hash));
        TestWait.Until(() => world.Shelf.Found.Count == 2, "the shelf without it");
        Assert.DoesNotContain(world.Shelf.Folders.Lines, line => line.Name == "beach");
        window.Close();
    }

    [AvaloniaFact]
    public void What_is_changed_in_a_projects_files_is_in_the_world_before_its_saved()
    {
        var (window, tab, world) = Open(root => GameWorldOf(root, GameTarget.Legacy));
        WorldIndex index = tab.WorldIndex!;
        ExplorerTabsViewModel tabs = session!.Tabs;
        string mod = Directory.CreateDirectory(Path.Combine(tab.Provider.GamePath, "..", "beach")).FullName;
        string model = FileOf(mod, "kiosk.ydr", ShaderValuesTests.Triangle());
        string signs = FileOf(mod, "kiosk_txd.ytd", Textures.TextureTestKit.Bytes(Textures.TextureTestKit.Dictionary("sign")));
        FileOf(mod, "beach.ytyp", Types(Archetype("kiosk")));
        Assert.True(Finished(world.OpenProject(mod)));
        TestWait.Until(() => index.Project is GtaProjectAssets { Objects.Count: 1 }, "its files");
        GtaProjectAssets.OwnFile Own(string name, GameFileType type) => ((GtaProjectAssets)index.Project!).File(new Hash32(name).Value, type)!;
        GtaProjectAssets.OwnFile Model() => Own("kiosk", GameFileType.Ydr);
        GtaProjectAssets.OwnFile Signs() => Own("kiosk_txd", GameFileType.Ytd);
        int worldTab = tabs.Tabs.ToList().IndexOf(tab);
        ExplorerViewModel Show(string file)
        {
            if (tabs.Tabs.FirstOrDefault(each => each.FilePath == file) is { } open)
                tabs.ActivateTab(tabs.Tabs.ToList().IndexOf(open));
            else
                Assert.Null(tab.OpenProjectFile(file, mod));
            TestWait.Pump(50);
            return tabs.ActiveBridge;
        }
        void Back()
        {
            tabs.ActivateTab(worldTab);
            TestWait.Pump(50);
        }
        int modelWas = Model().Version, signsWere = Signs().Version;

        // Textures: in the world once it's shown again, with the file as it was; each change is another.
        ExplorerViewModel textures = Show(signs);
        Textures.TextureTestKit.Settle(textures.TextureViewer);
        Assert.True(textures.TextureViewer.RenameSelected("tuned"));
        Textures.TextureTestKit.Settle(textures.TextureViewer);
        byte[] saved = File.ReadAllBytes(signs);
        Back();
        TestWait.Until(() => Signs().Version != signsWere, "the textures as they're changed");
        Assert.Equal("tuned", Assert.Single(FiveFury.Ytd.Ytd.Read(GtaProjectAssets.Read(Signs())).Textures).Name);
        Assert.Equal(saved, File.ReadAllBytes(signs));
        Assert.Equal(modelWas, Model().Version);
        Assert.True(textures.FileModified);
        // Nothing changed since: nothing is read again.
        ProjectAssets same = index.Project!;
        Show(signs);
        Back();
        TestWait.Pump(100);
        Assert.Same(same, index.Project);

        // A model's values.
        Show(model);
        ModelViewer viewer = Assert.Single(session.ModelViewers).Viewer;
        TestWait.Until(() => viewer.Reading.IsCompleted, "the model");
        viewer.PickAt(new Vector3(.2f, .2f, 3), -Vector3.UnitZ);
        Assert.True(viewer.OpenShaderValues());
        ShaderSaveTests.Bump(viewer, "2.5");
        Back();
        TestWait.Until(() => Model().Version != modelWas, "the model as it's changed");
        Assert.Equal(2.5f, ShaderSaveTests.BumpinessOf(GtaProjectAssets.Read(Model())));
        Assert.True(viewer.Dirty);
        Assert.NotEqual(signsWere, Signs().Version);

        // Undone, the file's own are back; saved, it's the file that has them.
        Show(signs);
        textures.TextureViewer.Undo();
        Textures.TextureTestKit.Settle(textures.TextureViewer);
        Back();
        TestWait.Until(() => Signs().Version == signsWere, "the textures undone");

        // Closed from the world without saving, too.
        Show(signs);
        Assert.True(textures.TextureViewer.RenameSelected("tuned"));
        Textures.TextureTestKit.Settle(textures.TextureViewer);
        Back();
        TestWait.Until(() => Signs().Version != signsWere, "the textures changed again");
        tabs.CloseTab(tabs.Tabs.ToList().IndexOf(textures));
        TestWait.Until(() => session.UnsavedPrompt is not null, "the question about them");
        session.UnsavedPrompt!.DiscardButton.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Avalonia.Controls.Button.ClickEvent));
        TestWait.Until(() => Signs().Version == signsWere, "the textures of the file whose tab closed");
        Show(model);
        Assert.True(viewer.Command('S'));
        Assert.True(Finished(viewer.Saving));
        Back();
        TestWait.Until(() => Model() is { Edited: null } now && now.Version != modelWas, "the model saved");
        Assert.Equal(2.5f, ShaderSaveTests.BumpinessOf(GtaProjectAssets.Read(Model())));
        window.Close();
    }

    [AvaloniaFact]
    public void What_is_changed_in_the_games_files_is_in_the_world_and_saved_as_a_copy_in_the_project()
    {
        var (window, tab, world) = Open(root => GameWorldOf(root, GameTarget.Legacy));
        WorldIndex index = tab.WorldIndex!;
        MapEdits maps = tab.Maps!;
        ExplorerTabsViewModel tabs = session!.Tabs;
        string game = tab.Provider.GamePath, rpf = Path.Combine(game, "props.rpf");
        SaveArchive(rpf, ("kiosk.ydr", ShaderValuesTests.Triangle()), ("kiosk_txd.ytd", Textures.TextureTestKit.Bytes(Textures.TextureTestKit.Dictionary("sign"))),
            ("other.ytd", Textures.TextureTestKit.Bytes(Textures.TextureTestKit.Dictionary("other"))));
        byte[] archive = File.ReadAllBytes(rpf);
        string mod = Directory.CreateDirectory(Path.Combine(game, "..", "beach")).FullName, stream = Directory.CreateDirectory(Path.Combine(mod, "stream")).FullName;
        string taken = FileOf(stream, "other.ytd", Textures.TextureTestKit.Bytes(Textures.TextureTestKit.Dictionary("mine")));
        int worldTab = tabs.Tabs.ToList().IndexOf(tab);
        void Back()
        {
            tabs.ActivateTab(worldTab);
            TestWait.Pump(50);
        }
        ExplorerViewModel Edit(string name)
        {
            tab.OpenProjectFile(Path.Combine(rpf, name), "");
            TestWait.Pump(50);
            ExplorerViewModel opened = tabs.ActiveBridge;
            Assert.Equal(name, opened.FileName);
            Textures.TextureTestKit.Settle(opened.TextureViewer);
            Assert.True(opened.TextureViewer.RenameSelected("tuned"));
            Textures.TextureTestKit.Settle(opened.TextureViewer);
            return opened;
        }
        GtaProjectAssets.OwnFile? Own(string name, GameFileType type) => (index.Project as GtaProjectAssets)?.File(new Hash32(name).Value, type);

        // With no project they're the game's alone.
        ExplorerViewModel signs = Edit("kiosk_txd.ytd");
        Back();
        Assert.Null(index.Project);
        Assert.Empty(maps.Files);
        Assert.True(Finished(world.OpenProject(mod)));
        TestWait.Until(() => Own("kiosk_txd", GameFileType.Ytd) is not null, "the textures in the world");
        UnsavedProjectFile listed = Assert.Single(maps.Files);
        Assert.Equal(("kiosk_txd", true, 1), (listed.File.Name, listed.FromGame, tab.WorldUnsaved));
        FileRow? Row() => world.MapsPanel.GetVisualDescendants().OfType<FileRow>().FirstOrDefault(each => each.Line?.File.Name == "kiosk_txd");
        TestWait.Until(() => Row() is { Dotted: true } && world.MapsPanel.Dotted, "its row");

        // Saved with the project: a copy of it there, which its tab then has; the archive is as it was.
        Assert.True(Finished(SaveMapsDialog.Save(world, maps, direct: true)));
        string copy = Path.Combine(stream, "kiosk_txd.ytd");
        Assert.Equal("tuned", Assert.Single(FiveFury.Ytd.Ytd.Read(File.ReadAllBytes(copy)).Textures).Name);
        Assert.Equal((copy, false), (signs.FilePath, signs.FileModified));
        Assert.Equal("Saved kiosk_txd.ytd to beach", maps.Note);
        TestWait.Until(() => Own("kiosk_txd", GameFileType.Ytd) is { Edited: null }, "the copy in the world");
        Assert.Equal(copy, Own("kiosk_txd", GameFileType.Ytd)!.Path);
        Assert.Empty(maps.Files);

        // A model, saved from its own tab.
        Assert.Null(tab.OpenProjectFile(Path.Combine(rpf, "kiosk.ydr"), ""));
        TestWait.Until(() => session.ModelViewers.Any(), "the model's tab");
        ModelViewer viewer = session.ModelViewers.Single().Viewer;
        TestWait.Until(() => viewer.Reading.IsCompleted, "the model");
        viewer.PickAt(new Vector3(.2f, .2f, 3), -Vector3.UnitZ);
        Assert.True(viewer.OpenShaderValues());
        ShaderSaveTests.Bump(viewer, "2.5");
        Assert.True(viewer.Command('S'));
        Assert.True(Finished(viewer.Saving));
        Assert.Equal(2.5f, ShaderSaveTests.BumpinessOf(File.ReadAllBytes(Path.Combine(stream, "kiosk.ydr"))));
        Assert.Equal(("kiosk.ydr", false), (viewer.DocumentName, viewer.Dirty));

        // One the project has its own of isn't shown, and doesn't take its place.
        byte[] mine = File.ReadAllBytes(taken);
        ExplorerViewModel other = Edit("other.ytd");
        Assert.False(other.TextureViewer.SaveYtd());
        Assert.Equal("Could not save other.ytd: beach already has one of that name", other.TextureViewer.Status);
        Back();
        TestWait.Until(() => Own("kiosk", GameFileType.Ydr) is not null, "the model's copy");
        Assert.Equal(taken, Own("other", GameFileType.Ytd)!.Path);
        Assert.Empty(maps.Files);
        Assert.Equal(mine, File.ReadAllBytes(taken));
        Assert.Equal(archive, File.ReadAllBytes(rpf));
        window.Close();
    }

    [Fact]
    public void The_interiors_a_file_places_are_in_the_world_while_its_map_is_shown()
    {
        // A map with an interior of so many things in it.
        static byte[] Placing(params int[] things)
        {
            var ymap = new FiveFury.Ymap.Ymap { Name = new Hash32("inside") };
            foreach (int count in things)
            {
                var instance = new FiveFury.Ymap.MloInstanceDef { ArchetypeName = new Hash32("club"), Position = new(count, 0, 0), LodDistance = 80 };
                instance.DefaultEntitySets.AddRange(Enumerable.Range(1, count).Select(set => new Hash32((uint)set)));
                ymap.Entities.Add(instance);
            }
            return ymap.Write(GameTarget.Legacy);
        }
        var format = new GtaMapFormat(GameTarget.Legacy);
        WorldLodNode Game(int index) => new(new WorldEntityId(Number("area"), index), null, Bench.Asset, At(0, 0, 0), default, 2, 60, 0, 0);
        var world = new Wall(Path.GetTempPath(), new WorldLodGraph([Game(0), Game(100), Game(101)]), Bench);
        MapEdits edits = Edits();
        EditedMap Open(string name, uint? game, params int[] things) => Placing(things) is var data ? edits.Open(name, data, format.Read(data, world.FindObject), world, game, "a.ymap") : null!;
        EditedMap club = Open("club", null, 2);
        MapInterior interior = Assert.Single(club.Interiors);
        Assert.Equal((new Hash32("club").Value, new Vector3(2, 0, 0), 80f, 2), (interior.Hash, interior.Position, interior.Distance, interior.Sets.Count));
        Assert.Empty(edits.Drawn().Shown);
        edits.Furnish(world);
        WorldLodNode[] inside = [.. edits.Drawn().Shown.Select(shown => shown.Node)];
        Assert.Equal(2, inside.Length);
        Assert.All(inside, node => Assert.Same(club, edits.FurnishedBy(node)));
        // The same while nothing changes; out of the world with its map, or with other files.
        edits.Furnish(world);
        Assert.Equal(inside, edits.Drawn().Shown.Select(shown => shown.Node));
        edits.Hide(club, true);
        edits.Furnish(world);
        Assert.Empty(edits.Drawn().Shown);
        Assert.Empty(world.Interiors);
        edits.Hide(club, false);
        edits.Furnish(world);
        world.UseProject(world.ReadProject([]));
        edits.Furnish(world);
        Assert.Equal(2, edits.Drawn().Shown.Count);
        Assert.Single(world.Interiors);
        edits.Close(club);
        edits.Furnish(world);
        Assert.Empty(world.Interiors);

        // In the place of the game's own of its map; which stay with one that can't be opened, as it may be theirs.
        EditedMap area = Open("area", Number("area"), 1);
        edits.Furnish(world);
        Assert.Single(edits.Drawn().Shown);
        Assert.Equal([100, 101], edits.Drawn().Hidden.Select(id => id.Index).Order());
        edits.Close(area);
        Open("area", Number("area"), 1, 0);
        edits.Furnish(world);
        Assert.Empty(edits.Drawn().Shown);
        Assert.Empty(edits.Drawn().Hidden);
        edits.Furnish(world);
        Assert.Empty(edits.Drawn().Hidden);
    }

    [Fact]
    public void A_maps_grass_is_drawn_as_it_is_now_in_the_place_of_the_games()
    {
        var made = new FiveFury.Ymap.Ymap { Name = new Hash32("field") };
        foreach (uint of in new[] { Bench.Hash, 7u, Bench.Hash })
        {
            var batch = new FiveFury.Ymap.GrassInstanceBatch { ArchetypeName = new Hash32(of), LodDistance = 100 };
            batch.Instances.Add(new());
            made.InstancedData.Grass.Add(batch);
        }
        byte[] data = made.Write(GameTarget.Legacy);
        var format = new GtaMapFormat(GameTarget.Legacy);
        WorldLodNode Game(int index, bool grass) => new(new WorldEntityId(Number("field"), index), null, Bench.Asset, At(0, 0, 0), default, 2, 60, 0, 0) { Grass = grass ? new WorldGrassBatch(index, 1, default, 1) : null };
        var world = new Wall(Path.GetTempPath(), new WorldLodGraph([Game(0, true), Game(1, true), Game(2, false)]), Bench);
        MapEdits edits = Edits();
        EditedMap Open(string name, uint? game, string? file) => edits.Open(name, data, format.Read(data, world.FindObject), world, game, file);

        // A file's: each batch there's something to draw with, and none of the game's own of that map.
        EditedMap field = Open("field", Number("field"), "field.ymap");
        edits.Furnish(world);
        WorldLodNode[] shown = [.. edits.Drawn().Shown.Select(entry => entry.Node)];
        Assert.Equal([0, 2], shown.Select(node => node.Grass!.BatchIndex));
        Assert.Equal([0, 1], edits.Drawn().Hidden.Select(id => id.Index).Where(index => index < 2).Order());
        // The same while nothing changes; changed, only that one is put there again; taken out, or hidden, it's gone.
        edits.Furnish(world);
        Assert.Equal(shown, edits.Drawn().Shown.Select(entry => entry.Node));
        MapPart last = field.Parts[2];
        object[] near = [.. last.Values];
        near[1] = 50f;
        edits.Set(field, last, near);
        edits.Furnish(world);
        WorldLodNode[] now = [.. edits.Drawn().Shown.Select(entry => entry.Node)];
        Assert.Same(shown[0], now[0]);
        Assert.NotEqual(shown[1].Id, now[1].Id);
        Assert.Equal([100f, 50f], world.Grass.Values.Select(values => (float)values[1]));
        edits.Remove(field, last);
        edits.Furnish(world);
        Assert.Single(edits.Drawn().Shown);
        edits.Close(field);
        edits.Furnish(world);
        Assert.Empty(world.Grass);
        Assert.Empty(edits.Drawn().Hidden);

        // One of the game's is drawn by the game until it's changed.
        field = Open("field", Number("field"), null);
        edits.Furnish(world);
        Assert.Empty(world.Grass);
        edits.Set(field, field.Parts[0], [field.Parts[0].Values[0], 30f, .. field.Parts[0].Values.Skip(2)]);
        edits.Furnish(world);
        Assert.Equal((2, 2), (world.Grass.Count, edits.Drawn().Hidden.Count));
    }

    [Fact]
    public void A_file_of_a_map_an_update_replaces_is_shown_in_the_place_of_the_updates()
    {
        var made = new FiveFury.Ymap.Ymap { Name = new Hash32("field") };
        made.Entities.Add(new FiveFury.Ymap.EntityDef { ArchetypeName = new Hash32(Bench.Hash), LodDistance = 60, LodLevel = FiveFury.Ymap.YmapLodLevel.OrphanHd });
        var batch = new FiveFury.Ymap.GrassInstanceBatch { ArchetypeName = new Hash32(Bench.Hash), LodDistance = 100 };
        batch.Instances.Add(new());
        made.InstancedData.Grass.Add(batch);
        byte[] data = made.Write(GameTarget.Legacy);
        var format = new GtaMapFormat(GameTarget.Legacy);
        WorldLodNode Game(string map, int index, bool grass = false) => new(new WorldEntityId(Number(map), index), null, Bench.Asset, At(0, 0, 0), default, 2, 60, 0, 0) { Grass = grass ? new WorldGrassBatch(0, 1, default, 1) : null };
        // The update's has one more object, and what's in an interior.
        var world = new Wall(Path.GetTempPath(), new WorldLodGraph([Game("new_field", 0), Game("new_field", 1), Game("new_field", 2, grass: true), Game("new_field", 100), Game("other", 0)]), Bench)
        {
            Successors = { [Number("field")] = Number("new_field") },
        };
        MapEdits edits = Edits();
        EditedMap field = edits.Open("field", data, format.Read(data, world.FindObject), world, Number("field"), "field.ymap");
        edits.Furnish(world);
        Assert.Equal(2, edits.Drawn().Shown.Count);
        Assert.Equal([0, 1, 2, 100], edits.Drawn().Hidden.Where(id => id.Map == Number("new_field")).Select(id => id.Index).Order());
        Assert.DoesNotContain(edits.Drawn().Hidden, id => id.Map == Number("other"));
        edits.Hide(field, true);
        edits.Furnish(world);
        Assert.Empty(edits.Drawn().Hidden);
    }

    [Fact]
    public void A_mods_files_change_the_assets_made_of_them_alone()
    {
        string folder = Directory.CreateTempSubdirectory("hikari-assets-").FullName;
        try
        {
            GtaProjectAssets Of(params string[] names) => GtaProjectAssets.Read([.. names.Select(name =>
            {
                string file = Path.Combine(folder, name);
                return (Path.GetFileNameWithoutExtension(name), new ProjectFile(file, ProjectFileKind.Other) { Stamp = (new FileInfo(file).Length, File.GetLastWriteTimeUtc(file)) });
            })], (_, _) => false, hash => $"{hash}", dictionary => dictionary == 5 ? null : [dictionary, new Hash32("shared").Value]);
            FileOf(folder, "kiosk.ydr");
            FileOf(folder, "shared.ytd");
            WorldAssetKey other = new(7, 2, 0, 1), unread = new(7, 2, 0, 5);
            GtaProjectAssets model = Of("kiosk.ydr"), both = Of("kiosk.ydr", "shared.ytd");
            Assert.True(GtaProjectAssets.Differs(Kiosk, null, model));
            Assert.False(GtaProjectAssets.Differs(Kiosk, model, Of("kiosk.ydr")));
            Assert.False(GtaProjectAssets.Differs(Kiosk with { Extension = 3 }, null, model));
            Assert.False(GtaProjectAssets.Differs(other, null, model));
            // A dictionary changes all that look in it, and what's never been read, whose dictionaries aren't known.
            Assert.All(new[] { Kiosk, other, unread }, key => Assert.True(GtaProjectAssets.Differs(key, model, both)));
            Assert.All(new[] { Kiosk, other, unread }, key => Assert.False(GtaProjectAssets.Differs(key, both, Of("kiosk.ydr", "shared.ytd"))));
            FileOf(folder, "kiosk.ydr", [1, 2, 3]);
            GtaProjectAssets again = Of("kiosk.ydr", "shared.ytd");
            Assert.Equal((true, false), (GtaProjectAssets.Differs(Kiosk, both, again), GtaProjectAssets.Differs(other, both, again)));
            Assert.True(GtaProjectAssets.Differs(other, again, null));
        }
        finally
        {
            Directory.Delete(folder, recursive: true);
        }
    }

    [Fact]
    public void An_asset_whose_file_changed_is_read_again_and_the_others_stay()
    {
        GpuDevice gpu = TestGpu.Device();
        lock (gpu.Gate)
        {
            using var renderer = new ViewportRenderer(gpu);
            HikariHopper.Gpu.TextureView view = Target(gpu, renderer).CreateView();
            WorldAssetKey first = new(1, 2), second = new(2, 2), missing = new(3, 2);
            WorldLodNode Node(int index, WorldAssetKey asset) => new(new WorldEntityId(1, index), null, asset, At(index, 10, 0), new Vector3(index, 10, 0), 5, 1000, 0, 0);
            var world = new Wall(Path.GetTempPath(), new WorldLodGraph([Node(0, first), Node(1, second)]));
            using var streamer = new WorldStreamer(world);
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
            Frames(() => renderer.IsWorldReady(first) && renderer.IsWorldReady(second) && renderer.WorldDrawnCount == 2, "both");
            streamer.Forget(renderer, key => key == first);
            // Both are drawn all along, the first as it was until it's read.
            long shown = renderer.WorldReadyRevision;
            Frames(() =>
            {
                Assert.True(renderer.IsWorldReady(first) && renderer.IsWorldReady(second));
                Assert.Equal(2, renderer.WorldDrawnCount);
                return renderer.WorldReadyRevision != shown;
            }, "the first again");
            Assert.Equal((2, 1), (world.Loads[first], world.Loads[second]));
            // One that can't be read any more isn't left as it was.
            world.Broken = first;
            streamer.Forget(renderer, key => key == first);
            Frames(() => !renderer.IsWorldReady(first) && renderer.WorldDrawnCount == 1, "the first gone");
        }
    }

    [Fact]
    public void The_world_comes_in_between_frames_however_far_apart_they_are()
    {
        GpuDevice gpu = TestGpu.Device();
        lock (gpu.Gate)
        {
            using var renderer = new ViewportRenderer(gpu);
            HikariHopper.Gpu.TextureView view = Target(gpu, renderer).CreateView();
            WorldLodNode[] nodes = [.. Enumerable.Range(0, 40).Select(i => new WorldLodNode(new WorldEntityId(1, i), null, new WorldAssetKey((uint)i + 1, 2),
                At(i % 8, 10, 0), new Vector3(i % 8, 10, 0), 5, 1000, 0, 0))];
            int told = 0;
            using var streamer = new WorldStreamer(new Wall(Path.GetTempPath(), new WorldLodGraph(nodes))) { Progressed = () => Interlocked.Increment(ref told) };
            // One frame, then none: the rest is done in the time before the next.
            streamer.Update(renderer, .1f, 13);
            renderer.RenderTo(view);
            var clock = Stopwatch.StartNew();
            while (!nodes.All(node => renderer.IsWorldReady(node.Asset)) || streamer.Busy || streamer.CanGoOn)
            {
                Assert.True(clock.Elapsed < TimeSpan.FromSeconds(30), "Timed out waiting for the world between two frames.");
                streamer.Update(renderer, .1f, 13, spare: .0015);
                Thread.Sleep(1);
            }
            // Each asset read, and each cut and plan made, was told.
            Assert.True(Volatile.Read(ref told) >= nodes.Length, $"Told {told} times.");
            renderer.RenderTo(view);
            Assert.Equal(nodes.Length, renderer.WorldDrawnCount);
        }
    }
}
