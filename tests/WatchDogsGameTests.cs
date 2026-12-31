using HikariHopper.Games.WatchDogs;
using System.Numerics;
using DogsFury.Archives;
using DogsFury.Hashing;
using HikariHopper.Core;
using HikariHopper.ViewModels;

namespace HikariHopper.Tests;

/// <summary>Watch Dogs as a game HikariHopper knows: its catalog entry, its FAT archives, and opening it.</summary>
[Collection(ExplorerCollection.Name)]
public sealed class WatchDogsGameTests : ExplorerTestBase
{
    // A folder with Watch Dogs' executable where the game keeps it, not a real installation.
    private string FakeWatchDogs()
    {
        string path = Directory.CreateDirectory(Path.Combine(Work, "Watch_Dogs", "bin")).Parent!.FullName;
        File.WriteAllBytes(Path.Combine(path, "bin", "Watch_Dogs.exe"), []);
        return path;
    }

    // A FAT archive of three files, two of them on a name list beside it, and the names it's listed by.
    private (string Fat, WatchDogsKeys Keys) FakeArchive()
    {
        string folder = Directory.CreateDirectory(Path.Combine(Work, "archive")).FullName;
        var archive = new FatArchive();
        archive.Set(@"graphics\props\crate.xbg", "MOEG"u8);
        archive.Set(@"graphics\props\textures\crate_d.xbt", "TBX\0"u8);
        archive.Set(0x12345678, "nbCF"u8);
        string fat = Path.Combine(folder, "common.fat");
        archive.Save(fat);
        string lists = Directory.CreateDirectory(Path.Combine(Work, "lists")).FullName;
        File.WriteAllLines(Path.Combine(lists, "common.filelist"), ["; a comment", @"graphics\props\crate.xbg", @"graphics\props\textures\crate_d.xbt", @"not\in\the\archive.xbt"]);
        return (fat, new WatchDogsKeys(WatchDogsNames.Load(lists)));
    }

    [Fact]
    public void Watch_Dogs_is_a_game_of_one_edition_in_the_catalog()
    {
        GameEditionInfo watchDogs = GameCatalog.Edition(WatchDogsGame.Id)!;
        Assert.Equal(WatchDogsGame.Id, watchDogs.Game.Id);
        Assert.Single(watchDogs.Game.Editions);
        Assert.Equal("Watch Dogs", watchDogs.ShortName);
        Assert.Equal(@"bin\Watch_Dogs.exe", GameSettings.GameExecutable(WatchDogsGame.Id));
        // Its world starts downtown.
        Assert.True(watchDogs.Game.HasWorld);
        Assert.Equal("Downtown", watchDogs.Game.Landmark!.Name);
        Assert.Equal(WatchDogsGame.Id, GameSettings.GameEditionForPath(FakeWatchDogs()));
    }

    [Fact]
    public void A_fat_archive_lists_its_files_by_the_name_lists()
    {
        var (fat, keys) = FakeArchive();
        Assert.True(ArchiveFormat.IsArchive(fat));
        ArchiveNode archive = ArchiveNode.OpenRoot(fat, keys);
        try
        {
            Assert.IsType<FatArchiveNode>(archive);
            Assert.Equal("FAT3", archive.Format);
            Assert.Equal("common.fat", archive.Name);
            // Named files in their folders; the unnamed one at the root, as its hash.
            Assert.Equal(["graphics", "0x12345678.fcb"], archive.RootDirectory.Children.Select(entry => entry.Name));
            ArchiveEntry model = archive.EntryAt("graphics/props/crate.xbg")!;
            Assert.Same(model, archive.EntryAt($"0x{FileHash.Compute(model.Path):X8}"));
            Assert.False(model.IsDirectory);
            Assert.Equal("MOEG"u8.ToArray(), model.Read());
            Assert.Equal(["textures", "crate.xbg"], archive.EntryAt("graphics/props")!.Children.Select(entry => entry.Name));
            Assert.Equal("nbCF"u8.ToArray(), archive.EntryAt("0x12345678")!.Read());
            Assert.Same(archive.EntryAt("0x12345678"), archive.EntryAt("0x12345678.fcb"));
            Assert.Equal(6, archive.EnumerateEntries().Count());
        }
        finally
        {
            archive.Close();
        }
    }

    [Fact]
    public void The_build_includes_archive_paths_and_local_lists_can_add_or_override_them()
    {
        const string model = @"graphics\objects\_street_funiture\firehydrant_01.xbg";
        const string texture = @"ui\fire\sources\textures\nexus_drivingjobs\medals2_gold.xbt";
        const string custom = @"mods\my_model.xbg";
        string folder = Directory.CreateDirectory(Path.Combine(Work, "lists")).FullName;
        File.WriteAllLines(Path.Combine(folder, "extra.filelist"), [custom, model.ToUpperInvariant()]);
        var names = WatchDogsNames.WithBuiltInNames(folder);
        foreach (string path in new[] { model.ToUpperInvariant(), custom, texture, @"generated\nomadobjecttemplates.fcb" })
        {
            Assert.True(names.TryGetPath(FileHash.Compute(path), out var found));
            Assert.Equal(path, found);
        }
        Assert.True(WatchDogsNames.Default.TryGetPath(FileHash.Compute(model), out _));
    }

    [Fact]
    public void Unlisted_assets_keep_their_hash_and_open_by_format()
    {
        var (fat, _) = FakeArchive();
        var archive = FatArchiveNode.OpenRoot(fat, new WatchDogsKeys(WatchDogsNames.Empty));
        try
        {
            string model = $"0x{FileHash.Compute(@"graphics\props\crate.xbg"):X8}.xbg";
            string texture = $"0x{FileHash.Compute(@"graphics\props\textures\crate_d.xbt"):X8}.xbt";
            Assert.Equal("MOEG"u8.ToArray(), archive.EntryAt(model)!.Read());
            Assert.Equal("TBX\0"u8.ToArray(), archive.EntryAt(texture)!.Read());
            Assert.Equal("XBG Model", RpfProvider.FileKind(model));
            Assert.Equal("XBT Texture", RpfProvider.FileKind(texture));
            Assert.Equal("Material", RpfProvider.FileKind("street.material.bin"));
            Assert.NotNull(GameModule.ImageReaderFor(texture));
        }
        finally
        {
            archive.Close();
        }
    }

    [Fact]
    public void The_explorer_opens_a_fat_archive()
    {
        var (fat, _) = FakeArchive();
        var provider = new RpfProvider();
        provider.OpenArchive(fat);
        Assert.True(provider.InArchive);
        Assert.False(provider.ArchiveWritable);
        Assert.Throws<ArgumentException>(() => provider.CreationTarget());
        Assert.Equal("FAT3", provider.Info.Version);
        provider.Close();
        Assert.True(ExplorerViewModel.Opens(new EntryRecord("common.fat", fat, "File", 0, 0, null)));
    }

    [Fact]
    public void The_installed_game_opens_with_its_name_lists()
    {
        string root = TestGames.WatchDogs();
        LoadedGame game = RpfProvider.LoadGame(root);
        Assert.Equal(WatchDogsGame.Id, game.Edition);
        Assert.IsType<WatchDogsKeys>(game.Keys);
        Assert.IsType<WatchDogsGame>(game.Module);

        var provider = new RpfProvider();
        provider.ApplyLoadedGame(game);
        Assert.Equal("Watch Dogs", provider.GameEdition);
        Assert.Null(provider.NewArchiveExtension);
        provider.OpenArchive(Path.Combine(root, "data_win64", "common.fat"));
        var entries = provider.ArchiveEntries(".");
        Assert.Contains(entries, entry => entry.IsDirectory);
        provider.Close();
        var archive = ArchiveNode.OpenRoot(Path.Combine(root, "data_win64", "common.fat"), game.Keys);
        try
        {
            int files = archive.EnumerateEntries().Count(entry => !entry.IsDirectory);
            int unnamed = archive.RootDirectory.Children.Count(entry => !entry.IsDirectory && entry.Name.StartsWith("0x", StringComparison.Ordinal));
            Assert.True(unnamed < files / 10, $"{unnamed} of {files} files are unnamed");
            Assert.NotNull(archive.FindEntry("generated/nomadobjecttemplates.fcb"));
        }
        finally
        {
            archive.Close();
        }
    }

    [Theory]
    [InlineData(@"graphics\objects\_street_funiture\02_busstation_01.xbg", "02_BusStation_01")]
    [InlineData(@"graphics\objects\_street_funiture\02_urbanstreetbench_02_bk.xbg", "02_UrbanStreetBench_02_BK")]
    [InlineData(@"graphics\objects\_gunshop\tv_gunshop_02.xbg", "Tv_Gunshop_02")]
    [InlineData(@"graphics\objects\_interactive\junctionbox_large.xbg", "JunctionBox_Large")]
    public void Breakable_props_draw_the_intact_node_at_each_available_detail_level(string path, string intact)
    {
        var files = WatchDogsFiles.ForGame(TestGames.WatchDogs());
        byte[] data = files.Read(path)!;
        var model = DogsFury.Models.XbgFile.Read(data);
        var scene = WatchDogsScene.Read(path, data, files.Read, out var distances);
        Assert.Contains(model.NodeNames, name => name.StartsWith(intact + "_frag_", StringComparison.OrdinalIgnoreCase));
        Assert.Equal(Math.Min(model.Lods.Count, Rendering.World.WorldAsset.Lods), distances.Length);
        for (int lod = 0; lod < distances.Length; lod++)
        {
            var meshes = model.Lods[lod].Meshes;
            int expected = meshes.SelectMany(mesh => mesh.Subsets).Where(s => s.Node == intact).Sum(s => s.IndexCount);
            // The distant TV only has fragments. Keep that level visible.
            if (expected == 0)
                expected = meshes.Sum(mesh => mesh.IndexCount);
            Assert.Equal(expected, scene.Parts.Where(part => part.Lod == lod).Sum(part => (int)part.IndexCount));
        }
    }

    [Fact]
    public void Paving_joints_line_up_on_both_sidewalks_of_the_bridge()
    {
        const string path = @"worlds\windy_city\generated\roadresources\roadres_00000000e4f4d6cf.hgfx";
        var files = WatchDogsFiles.ForGame(TestGames.WatchDogs());
        var road = DogsFury.Worlds.HighResolutionRoadFile.Read(files.Read(path)!);
        var scene = WatchDogsScene.ReadDetailedRoad(path, road, files, new WatchDogsShaderFiles(files.Read));

        void Check(Vector3 position, float u, float v)
        {
            var matches = scene.Vertices.Where(vertex => vertex.Normal.Z > .99f
                && Vector3.Distance(vertex.Position + scene.Origin, position) < .01f).ToArray();
            Assert.NotEmpty(matches);
            Assert.All(matches, vertex => Assert.InRange(Vector2.Distance(vertex.Uv0, new(u, v)), 0, .001f));
        }

        // Both edges share the same repeat at the join, including the strip across the road.
        Check(new(1585.504f, 473.127f, 71.870f), .97447f, 12.7571f);
        Check(new(1584.997f, 468.456f, 71.840f), -.18072f, 12.7571f);
        Check(new(1586.914f, 486.089f, 71.870f), .97447f, 12.7571f);
        Check(new(1587.421f, 490.760f, 71.840f), -.18072f, 12.7571f);
        // At the next knot only V has advanced.
        Check(new(1547.116f, 477.863f, 70.120f), .97447f, 21.954f);
        Check(new(1546.485f, 473.207f, 70.090f), -.18072f, 21.954f);
        // The curb tiles along U instead.
        Check(new(1585.487f, 472.966f, 71.904f), 8.859f, 1.19885f);
        Check(new(1547.094f, 477.703f, 70.154f), 15.24565f, 1.19885f);
    }

    [Fact]
    public void Roads_meet_the_junctions_and_carry_their_paint_and_medians()
    {
        var files = WatchDogsFiles.ForGame(TestGames.WatchDogs());
        float[] Heights(string road, float x, float y, float reach)
        {
            string path = $@"worlds\windy_city\generated\roadresources\{road}.hgfx";
            var scene = WatchDogsScene.ReadDetailedRoad(path, DogsFury.Worlds.HighResolutionRoadFile.Read(files.Read(path)!), files, new WatchDogsShaderFiles(files.Read));
            return [.. scene.Vertices.Select(v => v.Position + scene.Origin).Where(p => Vector2.Distance(new(p.X, p.Y), new(x, y)) < reach).Select(p => p.Z)];
        }

        // Where a street runs into a junction: the road's middle, and the paint four centimetres over it.
        float[] seam = Heights("roadres_000000007e516dc5", 172.93f, -10.98f, .35f);
        Assert.Contains(seam, z => Math.Abs(z - 72.405f) < .005f);
        Assert.All(seam, z => Assert.True(Math.Abs(z - 72.405f) < .005f || Math.Abs(z - 72.445f) < .005f, $"{z}"));
        // A median's edge, its own ten centimetres over the middle of the road.
        float[] median = Heights("roadres_0000000000ab006b", -749, -1621, 2.5f);
        Assert.Contains(median, z => Math.Abs(z - 67.281f) < .01f);
        // It covers the stripes, which stay on the road.
        Assert.All(median, z => Assert.True(z < 67.36f, $"{z}"));
    }

    [Fact]
    public void An_inner_corner_s_sidewalk_and_wall_are_behind_its_curb()
    {
        const string path = @"worlds\windy_city\generated\roadresources\roadres_00000000de9bea88.hgfx";
        var files = WatchDogsFiles.ForGame(TestGames.WatchDogs());
        var road = DogsFury.Worlds.HighResolutionRoadFile.Read(files.Read(path)!);
        var scene = WatchDogsScene.ReadDetailedRoad(path, road, files, new WatchDogsShaderFiles(files.Read));
        var positions = scene.Vertices.Select(v => v.Position + scene.Origin).ToArray();
        var indices = scene.Parts.SelectMany(part => Enumerable.Range((int)part.FirstIndex, (int)part.IndexCount).Select(i => part.BaseVertex + (int)scene.Indices[i])).ToArray();
        var built = new CommonFury.Geometry.TriangleBvh(positions, indices);

        // Under Wacker Drive, where the curb runs against its path: from the street, over the sidewalk, to the brick wall.
        Assert.True(built.Raycast(new Vector3(-408, -856.7f, 63), -Vector3.UnitX, 20, out var wall));
        Assert.InRange(-408 - wall.Distance, -416.6f, -415.8f);
        foreach (float x in new[] { -412.5f, -414, -415.5f })
        {
            Assert.True(built.Raycast(new Vector3(x, -856.7f, 63), -Vector3.UnitZ, 4, out var ground));
            Assert.InRange(63 - ground.Distance, 60.9f, 61.1f);
        }
    }

    [Fact]
    public void An_island_s_pavement_fills_it_and_stays_off_the_street()
    {
        const string path = @"worlds\windy_city\generated\roadresources\roadres_00000000c20cc3f3.hgfx";
        var files = WatchDogsFiles.ForGame(TestGames.WatchDogs());
        var road = DogsFury.Worlds.HighResolutionRoadFile.Read(files.Read(path)!);
        var scene = WatchDogsScene.ReadDetailedRoad(path, road, files, new WatchDogsShaderFiles(files.Read));
        var positions = scene.Vertices.Select(v => v.Position + scene.Origin).ToArray();
        var indices = scene.Parts.SelectMany(part => Enumerable.Range((int)part.FirstIndex, (int)part.IndexCount).Select(i => part.BaseVertex + (int)scene.Indices[i])).ToArray();
        var ground = new CommonFury.Geometry.TriangleBvh(positions, indices);
        float Height(float x, float y) => ground.Raycast(new Vector3(x, y, 76), -Vector3.UnitZ, 4, out var hit) ? 76 - hit.Distance : float.NaN;

        // Beside both curbs and at the tip, where the two roads part: the pavement, six centimetres over the street.
        foreach (var (x, y) in new[] { (-612f, 129.5f), (-612f, 137.8f), (-606f, 131.8f), (-606f, 136f), (-603f, 133.6f), (-618f, 133.7f) })
            Assert.InRange(Height(x, y), 74.49f, 74.6f);
        // The street on either side, which the corner used to spill over, and between the roads past the tip.
        foreach (var (x, y) in new[] { (-606f, 126.5f), (-601f, 128f), (-606f, 141.5f), (-601f, 140f), (-594.5f, 134.1f) })
            Assert.InRange(Height(x, y), 74.5f, 74.575f);
    }

    [Fact]
    public void Wide_paint_bends_with_the_road()
    {
        var paint = new DogsFury.Worlds.RoadProfile(Vector2.Zero, false, false, 0,
            [new(new(-1, 0), Vector2.UnitY, Vector2.Zero, Vector2.UnitY), new(new(1, 0), Vector2.UnitY, Vector2.UnitX, Vector2.UnitY)], [new(0, 1)]);
        var split = WatchDogsScene.Pliable(paint);
        Assert.Equal([-1f, -.5f, 0, .5f, 1], split.Section.Select(v => v.Position.X).Order());
        Assert.Equal([0f, .25f, .5f, .75f, 1], split.Section.Select(v => v.Uv.X).Order());
        Assert.Equal(4, split.Edges.Length);
        Assert.Same(split, WatchDogsScene.Pliable(split));
    }

    [Fact]
    public void Bark_follows_the_branch_and_uses_the_tree_s_blend_for_the_second_texture()
    {
        const string path = @"graphics\vegetation\realtree\rt_huge_a.rtx";
        var files = WatchDogsFiles.ForGame(TestGames.WatchDogs());
        var tree = DogsFury.Models.RealTreeFile.Read(files.Read(path)!);
        var scene = WatchDogsScene.ReadTree(path, tree, files.Read, new WatchDogsShaderFiles(files.Read));
        var trunk = Assert.IsType<WatchDogsSurface>(scene.Materials[0]).Material!;
        Assert.NotNull(trunk.Textures[1]);

        // The base layer wraps three times. The second wraps once but has zero weight here.
        var root = scene.Vertices[0];
        Assert.Equal(0u, root.Colour1 & 0xFF00);
        Assert.InRange(root.Colour1 & 255, 250u, 253u);
        Assert.Contains(scene.Vertices, v => v.Uv0 == new Vector2(3, 0) && v.Uv1 == Vector2.UnitX);
        Assert.Contains(scene.Vertices, v => Vector2.Distance(v.Uv0, new(.08248f, .32387f)) < .0001f
            && Vector2.Distance(v.Uv1, new(0, .05499f)) < .0001f);
        var tangent = new Vector3(root.Tangent.X, root.Tangent.Y, root.Tangent.Z);
        Assert.Equal(Vector3.UnitZ, Vector3.Cross(tangent, root.Normal) * root.Tangent.W);
    }

    [AvaloniaFact]
    public void A_model_draws_with_its_streamed_detail_levels()
    {
        WatchDogsFiles files = WatchDogsFiles.ForGame(TestGames.WatchDogs());
        foreach (string path in new[] { @"graphics\objects\_street_funiture\firehydrant_01.xbg", @"graphics\characters\char\char17\char17_dlc_body.xbg" })
        {
            byte[] data = files.Read(path) ?? throw new InvalidOperationException($"{path} isn't in the game");
            var content = HikariHopper.Rendering.ModelContent.Read(Path.GetFileName(path), data, source: new(RpfProvider.LoadGame(TestGames.WatchDogs()), null));
            var scene = content.Surfaces!;
            Assert.DoesNotContain(scene.Diagnostics, line => line.StartsWith("Detail levels", StringComparison.Ordinal));
            Assert.Contains(scene.Parts, part => part.Primary && part.TriangleCount > 0);
            // The most detailed level is the streamed one, with more triangles than any level the .xbg stores.
            var model = DogsFury.Models.XbgFile.Read(data);
            Assert.True(model.StreamedLodCount > 0);
            int primary = scene.Parts.Where(part => part.Primary).Sum(part => part.TriangleCount);
            Assert.True(primary >= scene.Parts.Where(part => !part.Primary).GroupBy(part => part.Lod).Max(group => group.Sum(part => part.TriangleCount)));
            // Its triangles face the viewer's way: counter-clockwise, along their corners' normals.
            int along = 0, against = 0;
            foreach (var part in scene.Parts)
                for (uint i = part.FirstIndex; i + 2 < part.FirstIndex + part.IndexCount; i += 3)
                {
                    // A part's indices count from its first vertex.
                    var (a, b, c) = (scene.Vertices[part.BaseVertex + (int)scene.Indices[i]], scene.Vertices[part.BaseVertex + (int)scene.Indices[i + 1]],
                        scene.Vertices[part.BaseVertex + (int)scene.Indices[i + 2]]);
                    Vector3 face = Vector3.Cross(b.Position - a.Position, c.Position - a.Position);
                    float dot = Vector3.Dot(face, a.Normal + b.Normal + c.Normal);
                    if (dot > 0) along++; else if (dot < 0) against++;
                }
            Assert.True(along > 9 * against, $"{along} triangles face along their normals, {against} against");
            // Every corner inside the model's own box, a little margin allowed.
            Vector3 size = model.BoundsMax - model.BoundsMin;
            foreach (var vertex in scene.Vertices)
            {
                Vector3 at = vertex.Position + scene.Origin;
                Assert.True(Vector3.Distance(Vector3.Clamp(at, model.BoundsMin, model.BoundsMax), at) <= .02f * size.Length() + 1e-3f);
            }
            if (Environment.GetEnvironmentVariable("HIKARI_TEST_RENDER_OUT") is { Length: > 0 } output)
                WatchDogsRender.SavePng(scene, Path.Combine(output, Path.GetFileNameWithoutExtension(path) + ".png"));
        }
    }

    [AvaloniaFact]
    public async Task A_texture_opens_in_the_image_viewer_as_the_dds_it_wraps()
    {
        LoadHook = RpfProvider.LoadGame;
        var bridge = new ExplorerViewModel();
        bridge.OpenGame(TestGames.WatchDogs());
        Settle(bridge);
        Assert.True(bridge.HasWorld);
        Assert.Equal("Downtown", bridge.WorldLandmark?.Name);
        Assert.True(bridge.GoToAddress(@"data_win64\common.fat\ui\fire\sources\textures\nexus_drivingjobs\medals2_gold.xbt"), bridge.Status);
        ImageViewerViewModel? image = null;
        bridge.ImageFileOpened += (_, opened) => image = opened;
        bridge.ActivateEntry(bridge.SelectedIndex);
        using var viewer = Assert.IsType<ImageViewerViewModel>(image);
        bridge.Provider.Close();
        await viewer.Loading;
        Assert.Equal("", viewer.Error);
        Assert.True(viewer.Width > 0 && viewer.Height > 0);
    }

    [AvaloniaFact]
    public void An_archived_model_keeps_its_lookup_paths_when_the_tab_moves_on()
    {
        LoadHook = RpfProvider.LoadGame;
        var bridge = new ExplorerViewModel();
        bridge.OpenGame(TestGames.WatchDogs());
        Settle(bridge);
        Assert.True(bridge.GoToAddress(@"data_win64\worlds\windy_city\windy_city.fat\graphics\objects\_street_funiture\firehydrant_01.xbg"), bridge.Status);
        ModelFile? model = null;
        bridge.ModelFileOpened += (_, opened) => model = opened;
        bridge.ActivateEntry(bridge.SelectedIndex);
        bridge.Provider.Close();
        Assert.NotNull(model);
        Assert.Null(model.SaveTarget);
        Assert.EndsWith("windy_city.fat", model.Source?.ArchivePath, StringComparison.OrdinalIgnoreCase);
        var scene = Rendering.ModelContent.Read(model.Name, model.Data, source: model.Source).Surfaces!;
        Assert.Contains(scene.Materials, item => item is WatchDogsSurface { Material.Type: "DriverGeneric", Diffuse: not null });
        Assert.DoesNotContain(scene.Diagnostics, line => line.StartsWith("Detail levels", StringComparison.Ordinal));
    }

    [AvaloniaFact]
    public void DriverGeneric_materials_are_drawn_with_the_ported_shader()
    {
        WatchDogsFiles files = WatchDogsFiles.ForGame(TestGames.WatchDogs());
        string[] paths =
        [
            @"graphics\objects\_street_funiture\firehydrant_01.xbg",
            @"graphics\buildings\_interior\cafe\cafe_exit_sign_01.xbg",
            @"graphics\buildings\specific\07_motel_roadsign.xbg",
            @"graphics\buildings\specific\07_drugstore_sign_01.xbg",
            @"graphics\objects\_buildingdressing\00_fire_hydrant_wall_01.xbg",
            @"graphics\objects\_exterior_furniture\06_toy_mechanicalhorse_02_body.xbg",
        ];
        int ported = 0;
        foreach (string path in paths)
        {
            byte[] data = files.Read(path) ?? throw new InvalidOperationException($"{path} isn't in the game");
            var scene = HikariHopper.Rendering.ModelContent.Read(Path.GetFileName(path), data, source: new(RpfProvider.LoadGame(TestGames.WatchDogs()), null)).Surfaces!;
            ported += scene.Materials.OfType<WatchDogsSurface>().Count(material => material.Material is not null);
        }
        Assert.True(ported > 0, "No DriverGeneric material among them");
        // The Clear weather's preset follows the hour: no sun at night, the most by day.
        byte[] hydrant = files.Read(paths[0])!;
        var lit = HikariHopper.Rendering.ModelContent.Read("firehydrant_01.xbg", hydrant, source: new(RpfProvider.LoadGame(TestGames.WatchDogs()), null)).Surfaces!;
        var environment = Assert.IsType<WatchDogsEnvironment>(((WatchDogsSurface)lit.Materials[0]).Environment);
        Assert.Equal(WatchDogsEnvironment.ClearPreset, environment.Name);
        Assert.True(environment.At(12).SunFront.Length() > 50 && environment.At(22).SunFront.Length() < 1);
        Assert.True(environment.At(22).Moon.Length() > 0);
        Assert.True(environment.CityLights(22).X > environment.CityLights(12).X);
        Assert.True(environment.At(12).ExposureScale < 1 && environment.At(22).ExposureScale > 1);
        if (Environment.GetEnvironmentVariable("HIKARI_TEST_RENDER_OUT") is { Length: > 0 } hours)
            foreach (float hour in new[] { 7f, 12f, 18f, 22f })
                WatchDogsRender.SavePng(lit, Path.Combine(hours, $"hours_{hour:00}.png"), 384, 0, -12, hour);
    }

    [Fact]
    public void Every_shipped_material_of_a_ported_type_maps_without_error()
    {
        string root = TestGames.WatchDogs();
        WatchDogsFiles files = WatchDogsFiles.ForGame(root);
        var shaders = new WatchDogsShaderFiles(files.Read);
        var names = WatchDogsNames.Default;
        Assert.True(names.Count > 0, "The name lists are needed to find the material files");
        int materials = 0, ported = 0;
        var types = new SortedSet<string>(StringComparer.Ordinal);
        foreach (string path in names.Paths.Where(path => path.EndsWith(".material.bin", StringComparison.OrdinalIgnoreCase)).Distinct(StringComparer.OrdinalIgnoreCase))
        {
            if (files.Read(path) is not { } bytes)
                continue;
            var file = DogsFury.Materials.MaterialFile.Read(bytes);
            materials++;
            // Without textures: the mapping alone, for every value the game ships.
            if (WatchDogsMaterial.From(file, shaders.Descriptor(file.Type), _ => null) is { } material)
            {
                ported++;
                Assert.Equal(file.Type, material.Type);
                Assert.Equal(WatchDogsMaterial.UniformBytes, material.Uniforms.Length);
                Assert.All(System.Runtime.InteropServices.MemoryMarshal.Cast<byte, float>(material.Uniforms).ToArray(), value => Assert.True(float.IsFinite(value), $"{path}: a constant isn't finite"));
            }
            else
                types.Add(file.Type);
        }
        Assert.True(materials > 12_000, $"{materials} materials");
        // All but the types with no shader of their own.
        Assert.True(ported > 0.99 * materials, $"{ported} of {materials} ported; not: {string.Join(", ", types)}");
    }

    [AvaloniaFact]
    public void A_model_of_every_ported_type_draws()
    {
        WatchDogsFiles files = WatchDogsFiles.ForGame(TestGames.WatchDogs());
        (string Type, string Path)[] models =
        [
            ("AloneBarrier", @"graphics\objects\_pills\07_alone\07_barrier_25m.xbg"),
            ("Character", @"graphics\characters\kits\common\female\head\com_f_hea_cau03\com_f_hea_cau03.xbg"),
            ("Dots", @"graphics\minimap_e3\minimap_b_04_building_minimapdots.xbg"),
            ("DriverBuilding", @"graphics\buildings\facade\facade_industrial_base_12x20_07c.xbg"),
            ("DriverCarGeneric", @"graphics\vehicles_nexus\sea\boat\sportboat_01\sportboat_01.xbg"),
            ("DriverCarPaint", @"graphics\vehicles_nexus\sea\boat\sportboat_01\sportboat_01.xbg"),
            ("DriverCloth", @"graphics\characters\kits\casual\male\legs\cas_m_leg_jeans03\cas_m_leg_jeans03.xbg"),
            ("DriverEye", @"graphics\characters\kits\common\female\head\com_f_hea_cau03\com_f_hea_cau03.xbg"),
            ("DriverGeneric", @"graphics\infrastructures\parking\parkingbooth_barrier_01.xbg"),
            ("DriverGlass", @"graphics\buildings\landmark\00_atrium_wall_base_door_01.xbg"),
            ("DriverHair", @"graphics\characters\kits\common\female\wig\com_f_wig_short02\com_f_wig_short02.xbg"),
            ("DriverMinimap", @"graphics\minimap_e3\minimap_e_04_building_minimapdots.xbg"),
            ("DriverNexusmon", @"graphics\objects\_interactive\goldrushcoin_finish.xbg"),
            ("DriverVegetation", @"graphics\vegetation\bushes\bush_a_hedge_8m.xbg"),
            ("DriverWater", @"graphics\infrastructures\plaza\02_fountain_05.xbg"),
            ("DriverWaterDecal", @"graphics\objects\_decal\waterpuddle_01.xbg"),
            ("DriverWire", @"graphics\test\test_electricpost\test_electricwire.xbg"),
            ("NeonSign", @"graphics\buildings\store\windyneonsign_01a.xbg"),
            ("Unlit", @"graphics\buildings\specific\07_drugstore_sign_01.xbg"),
            ("VehicleLightHalo", @"graphics\objects\_street_funiture\trafficlight_02a.xbg"),
            ("WaterFlow", @"graphics\terrain\07_rivers\07_riverbloom.xbg"),
            ("WindowLight", @"graphics\buildings\facade\facade_parkersquare_mid_12x4_04a.xbg"),
        ];
        var lines = new List<string>();
        foreach (var (type, path) in models)
        {
            byte[] data = files.Read(path) ?? throw new InvalidOperationException($"{path} isn't in the game");
            var scene = HikariHopper.Rendering.ModelContent.Read(Path.GetFileName(path), data, source: new(RpfProvider.LoadGame(TestGames.WatchDogs()), null)).Surfaces!;
            var ofType = scene.Materials.OfType<WatchDogsSurface>().Where(material => material.Material?.Type == type).ToList();
            Assert.True(ofType.Count > 0, $"{path} has no {type} material drawn with its shader");
            lines.Add($"{type}: {path} [{string.Join("; ", ofType.Select(m => string.Join(",", m.Material!.Defines)))}] missing {ofType.Sum(m => m.Material!.MissingTextures.Count)}");
            if (Environment.GetEnvironmentVariable("HIKARI_TEST_RENDER_OUT") is { Length: > 0 } output)
            {
                // From the light's side, by day and by night.
                WatchDogsRender.SavePng(scene, System.IO.Path.Combine(output, $"type_{type}.png"), 384, pitch: -12, fromLight: 30);
                WatchDogsRender.SavePng(scene, System.IO.Path.Combine(output, $"night_{type}.png"), 384, pitch: -12, hours: 23, fromLight: 30);
                WatchDogsRender.SavePng(scene, System.IO.Path.Combine(output, $"side_{type}.png"), 384, pitch: -12, fromLight: 100);
            }
        }
        if (Environment.GetEnvironmentVariable("HIKARI_TEST_RENDER_OUT") is { Length: > 0 } folder)
            File.WriteAllLines(System.IO.Path.Combine(folder, "types.txt"), lines);
    }

    [Fact]
    public async Task A_new_patch_refreshes_model_reads_and_the_shared_and_saved_world_indexes()
    {
        string root = FakeWatchDogs();
        string data = Directory.CreateDirectory(Path.Combine(root, "data_win64")).FullName;
        using var common = new FatArchive();
        common.Set("model.xbg", "old"u8);
        common.Set(@"worlds\windy_city\generated\sdat\sd0.sdhr", "one"u8);
        common.Save(Path.Combine(data, "common.fat"));
        var keys = new WatchDogsKeys(WatchDogsNames.Empty);
        GameWorld.Builder = (path, _, _, report, cancel) => WatchDogsWorldIndex.Build(path, keys, report, cancel);
        var world = GameWorld.ForGame(root, keys);
        var original = WatchDogsFiles.ForGame(root);
        Assert.Equal("old"u8.ToArray(), original.Read("model.xbg"));
        var first = await world.Load();
        Assert.Equal(2, first.Lod.Nodes.Count);
        Assert.Same(first, await world.Load());

        using var patch = new FatArchive();
        patch.Set("model.xbg", "new"u8);
        patch.Set(@"worlds\windy_city\generated\sdat\sd4.sdhr", "two"u8);
        patch.Save(Path.Combine(data, "patch.fat"));
        var current = WatchDogsFiles.ForGame(root);
        Assert.Equal("new"u8.ToArray(), current.Read("model.xbg"));
        Assert.Equal("old"u8.ToArray(), original.Read("model.xbg"));
        var second = await world.Load();
        Assert.Equal(4, second.Lod.Nodes.Count);
        Assert.Same(second, await world.Load());
        var stages = new List<string>();
        var cached = WatchDogsWorldIndex.Build(root, keys, p => stages.Add(p.Stage), TestContext.Current.CancellationToken);
        Assert.Equal(["Reading the world from the cache", "Ready"], stages);
        Assert.Equal(4, cached.Lod.Nodes.Count);
    }

    [Fact]
    public void An_unavailable_data_file_does_not_leave_a_partial_world_in_the_cache()
    {
        string root = FakeWatchDogs();
        string data = Directory.CreateDirectory(Path.Combine(root, "data_win64")).FullName;
        using var archive = new FatArchive();
        archive.Set(@"worlds\windy_city\generated\sdat\sd0.sdhr", "one"u8);
        archive.Save(Path.Combine(data, "common.fat"));
        var keys = new WatchDogsKeys(WatchDogsNames.Empty);
        WatchDogsWorldIndex Open() => WatchDogsWorldIndex.Build(root, keys, _ => { }, TestContext.Current.CancellationToken);
        using (File.Open(Path.Combine(data, "common.dat"), FileMode.Open, FileAccess.Read, FileShare.None))
            Assert.Empty(Open().Lod.Nodes);
        Assert.False(File.Exists(GameWorld.CachePath(root, "watchdogs-world")));
        Assert.Equal(2, Open().Lod.Nodes.Count);
    }

    [Fact]
    public void An_index_from_before_road_lod_pairing_is_rebuilt_once()
    {
        string root = FakeWatchDogs();
        string cache = GameWorld.CachePath(root, "watchdogs-world");
        Directory.CreateDirectory(Path.GetDirectoryName(cache)!);
        using (var writer = new BinaryWriter(File.Create(cache)))
        {
            writer.Write(GameWorld.Fingerprint(root, "hh-watchdogs-world-18"));
            writer.Write(42); // A valid but stale unit count for this empty installation.
            writer.Write(0); // No material variants.
            writer.Write(0); // No nodes.
        }
        var keys = new WatchDogsKeys(WatchDogsNames.Empty);
        var stages = new List<string>();
        WatchDogsWorldIndex Open() => WatchDogsWorldIndex.Build(root, keys, p => stages.Add(p.Stage), TestContext.Current.CancellationToken);
        Assert.Equal(0, Open().MapCount);
        Assert.Contains("Finding the world's loading units", stages);
        stages.Clear();
        Assert.Equal(0, Open().MapCount);
        Assert.Equal(["Reading the world from the cache", "Ready"], stages);
    }

    [Fact]
    public void The_light_cache_accepts_empty_lists_and_rejects_impossible_counts()
    {
        using var memory = new MemoryStream();
        using var reader = new BinaryReader(memory);
        using var writer = new BinaryWriter(memory);
        new WatchDogsWorldLights().Write(writer);
        memory.Position = 0;
        Assert.Empty(WatchDogsWorldLights.Read(reader).Near((0, 0)));
        memory.Position = 0;
        writer.Write(int.MaxValue);
        memory.Position = 0;
        Assert.Throws<InvalidDataException>(() => WatchDogsWorldLights.Read(reader));
    }

    [Fact]
    public void The_world_places_the_city_s_buildings_ground_and_entity_models_without_name_lists()
    {
        string root = TestGames.WatchDogs();
        var stages = new List<string>();
        var unnamed = new WatchDogsKeys(WatchDogsNames.Empty);
        WatchDogsWorldIndex index = WatchDogsWorldIndex.Build(root, unnamed, progress => stages.Add(progress.Stage), TestContext.Current.CancellationToken);
        // Each unit once: windy_city_cache.fat holds 1,322 of windy_city.fat's again.
        Assert.True(index.MapCount > 2300, $"{index.MapCount} units");
        var nodes = index.Lod.Nodes;
        int tiles = nodes.Count(node => node.Asset.Extension == 7);
        int roofs = nodes.Count(node => node.Asset.Extension == 8);
        uint skylineHash = FileHash.Compute(@"worlds\windy_city\generated\batchmeshentity\batchmeshentity_c0_i0_xn2047_yn2559_xp2047_yp2559_building_low.xbg");
        var skyline = Assert.Single(nodes, node => node.Asset.Hash == skylineHash);
        Assert.InRange(Vector3.Distance(skyline.Transform.Translation, new Vector3(-334.695f, -349.603f, 106.318f)), 0, .01f);
        Assert.Contains(nodes, node => node.Id.Map == skyline.Id.Map && node.Transform == skyline.Transform
            && node.Asset.Extension == 8);
        Assert.True(skyline.ExpectedChildren > 0);
        Assert.Equal(skyline.ExpectedChildren, nodes.Count(node => node.Parent == skyline.Id));
        Assert.True(tiles > 190, $"{tiles} building tiles");
        Assert.True(roofs > 190, $"{roofs} roof tiles");
        // Every terrain sector, and the road meshes with geometry (four of the 444 are empty).
        int sectors = nodes.Count(node => node.Asset.Extension == 3), roads = nodes.Count(node => node.Asset.Extension == 4);
        Assert.Equal(320, sectors);
        Assert.Equal(sectors, nodes.Count(node => node.Asset.Extension == 9));
        var hillside = nodes.Single(node => node.Asset is { Extension: 9, Member: 816 });
        var coarse = nodes.Single(node => node.Id == hillside.Parent);
        Assert.Equal(3, coarse.Asset.Extension);
        var ground = index.LoadAsset(hillside.Asset).Scene;
        Assert.Equal(16 * 65 * 65, ground.Vertices.Length);
        var paint = Assert.IsType<WatchDogsSurface>(ground.Materials[0]).Material!;
        Assert.Equal("terrain", paint.Type);
        Assert.Equal(9, paint.Textures[0]!.MipCount);
        Assert.True(paint.Srgb[1]);
        Assert.False(paint.Srgb[2]);
        Assert.All(paint.Textures, texture => Assert.NotNull(texture));
        int detailed = nodes.Count(node => node.Asset.Extension == 6);
        Assert.True(detailed >= 444, $"{detailed} high-resolution roads and plazas");
        Assert.True(roads >= 440, $"{roads} road meshes");
        var parents = nodes.Where(n => n.Asset.Extension == 6 && n.Parent.HasValue).Select(n => n.Parent!.Value).ToHashSet();
        Assert.Equal(roads, parents.Count);
        Assert.All(nodes.Where(n => n.Asset.Extension == 4), n => Assert.Contains(n.Id, parents));
        Assert.True(nodes.Count - tiles - roofs - sectors - roads > 1000, $"{nodes.Count - tiles - roofs - sectors - roads} entity models");
        int placements = nodes.Sum(node => Math.Max(1, node.Instances.Count));
        int trees = nodes.Where(node => node.Asset.Extension == 5).Sum(node => Math.Max(1, node.Instances.Count));
        uint spike = FileHash.Compute(@"graphics\objects\_interactive\ctos_roadspike_stand_01_kinematic.xbg");
        uint arrow = FileHash.Compute(@"graphics\editor\gd_arrow.xbg");
        uint flower = FileHash.Compute(@"graphics\objects\_pills\07_bouncingflowerfar_l.xbg");
        Assert.Contains(nodes, node => node.Asset.Hash == spike);
        Assert.DoesNotContain(nodes, node => node.Asset.Hash == arrow || node.Asset.Hash == flower);
        Assert.True(trees > 35_000, $"{trees} trees and shrubs");
        Assert.True(placements > 3_400_000, $"{placements} placements");
        Assert.Empty(index.Lod.Diagnostics);
        // Exercise every kind of world asset through the streaming layout.
        var read = new List<string>();
        foreach (Func<Rendering.World.WorldLodNode, bool> kind in (Func<Rendering.World.WorldLodNode, bool>[])[
            node => node.Asset.Hash == spike,
            node => node.Asset.Extension == 3, node => node.Asset.Extension == 4, node => node.Asset.Extension == 5,
            node => node.Asset.Extension == 6, node => node.Asset.Extension == 7, node => node.Asset.Extension == 8])
        {
            Rendering.World.WorldAsset asset = index.LoadAsset(nodes.First(kind).Asset);
            Assert.False(asset.Layout.Vertices.IsEmpty);
            var scene = asset.Scene;
            if (asset.Key.Extension is 7 or 8)
                Assert.Contains(scene.Vertices, vertex => vertex.Uv2.X == 1 && vertex.Colour0 != uint.MaxValue);
            if (asset.Key.Extension is 4 or 6)
                Assert.Contains(scene.Materials, material => material is WatchDogsSurface { Diffuse: not null });
            if (asset.Key.Extension == 5)
            {
                var surfaces = scene.Materials.Cast<WatchDogsSurface>().ToArray();
                Assert.Equal(["RealTreeDriverTrunk", "RealTreeDriverLeaf"], surfaces.Select(surface => surface.Material?.Type));
                Assert.All(surfaces, surface => Assert.NotNull(surface.Diffuse));
            }
            read.Add($"{scene.Models[0].Name}: {scene.Materials.OfType<WatchDogsSurface>().Count(material => material.Diffuse is not null)} of {scene.Materials.Count} materials textured; "
                + string.Join("; ", scene.Diagnostics));
        }
        // Read again, from the cache.
        Assert.Contains("Ready", stages);
        stages.Clear();
        WatchDogsWorldIndex cached = WatchDogsWorldIndex.Build(root, WatchDogsKeys.Default, progress => stages.Add(progress.Stage), TestContext.Current.CancellationToken);
        Assert.Equal(["Reading the world from the cache", "Ready"], stages);
        Assert.Equal(roads, cached.Lod.Nodes.Count(node => node.Asset.Extension == 4));
        Assert.Equal(detailed, cached.Lod.Nodes.Count(node => node.Asset.Extension == 6));
        Assert.Equal(nodes.Count, cached.Lod.Nodes.Count);
        var lamp = new Vector3(-896.112f, -1197.24f, 76.128f);
        var block = WatchDogsWorldLights.Cell(lamp);
        Assert.Equal((-8, -10), block);
        var nearby = cached.Lights.Near(block);
        Assert.Contains(nearby, light => Vector3.Distance(light.Position, lamp) < .01f
            && light.Type == Rendering.World.LocalLightType.Point && light.Flags == WatchDogsWorldLights.CitySwitch
            && light.Radius == 25 && light.Intensity == 120 && light.Colour.Z > light.Colour.X);
        Assert.Contains(nearby, light => light.Type == Rendering.World.LocalLightType.Spot
            && light.Direction.Z < -.95f && light.InnerCos > light.OuterCos);
        Assert.DoesNotContain(cached.Lights.Near((block.X + 2, block.Y)), light => Vector3.Distance(light.Position, lamp) < .01f);
        Assert.Equal(index.Lights.Near(block).Select(light => light.Position), nearby.Select(light => light.Position));
        Assert.True(index.Lights.Halos.Length > 35_000 * 4);
        Assert.True(cached.Lights.Halos.SequenceEqual(index.Lights.Halos));
        Assert.Contains(cached.Lod.Nodes, node => node.Asset == hillside.Asset && node.Parent == hillside.Parent);
        Assert.Equal(nodes[^1].Center, cached.Lod.Nodes[^1].Center);
        // These façades share the same diffuse texture. The batch overrides change the shader constants.
        uint facade = FileHash.Compute(@"graphics\buildings\facade\facade_deco_middle_4x16_02a.xbg");
        var variants = nodes.Select(n => n.Asset).Where(k => k.Hash == facade && k.Member != 0).Distinct().ToArray();
        Assert.True(variants.Length > 1);
        // A façade's member selects its finish. Its model and the batch that placed it have their own paths.
        var section = nodes.First(n => n.Asset == variants[0]);
        var named = cached.PlacementFiles(section.Asset, section.Id.Map);
        Assert.Equal("facade_deco_middle_4x16_02a", named.Name);
        Assert.EndsWith(".cbatch", named.Source);
        Assert.Equal(named.Source, named.Map!.Name);
        Assert.EndsWith("/graphics/buildings/facade/facade_deco_middle_4x16_02a.xbg", named.Model!.Path);
        Assert.Contains(".fat/", named.Map.Path);
        var unknown = index.PlacementFiles(section.Asset, section.Id.Map);
        Assert.Equal($"0x{facade:X8}", unknown.Name);
        Assert.Equal($"0x{section.Id.Map:X8}", unknown.Source);
        Assert.Null(unknown.Map);
        Assert.Null(unknown.Model);
        var sector = cached.PlacementFiles(hillside.Asset, hillside.Id.Map);
        Assert.Equal("sd816.sdhr", sector.Source);
        Assert.Null(sector.Model);
        byte[] Finish(WatchDogsWorldIndex world, Rendering.World.WorldAssetKey key) =>
            Assert.IsType<WatchDogsSurface>(world.LoadAsset(key).Scene.Materials[0]).Material!.Uniforms;
        var original = Finish(index, variants[0]);
        Assert.Equal(original, Finish(cached, variants[0]));
        Assert.Contains(variants.Skip(1), key => !original.SequenceEqual(Finish(cached, key)));
        // The two ends of this roof trim meet at an oblique corner. Check the outer lip after a cache reload.
        Vector3 RoofCorner(uint model, Vector3 placement, bool left)
        {
            foreach (var node in cached.Lod.Nodes.Where(n => n.Asset.Hash == model))
            {
                for (int i = 0; i < Math.Max(1, node.Instances.Count); i++)
                {
                    var transform = node.Instances.Count == 0 ? node.Transform : node.Instances[i].Transform;
                    if (Vector3.Distance(transform.Translation, placement) > .02f)
                        continue;
                    var scene = cached.LoadAsset(node.Asset).Scene;
                    var tip = scene.Vertices.Where(v => left ? v.Uv2.X < -.34f : v.Uv2.Y > .34f).MaxBy(v => v.Position.Z);
                    Vector3 local = tip.Position + scene.Origin;
                    local.X += Vector2.Dot(tip.Uv2, node.MorphWeights![i]);
                    return Vector3.Transform(local, transform);
                }
            }
            throw new InvalidOperationException($"Missing roof section at {placement}.");
        }
        var leftTip = RoofCorner(0x135EF2A6, new(649.86f, 275.11f, 83.81f), true);
        var rightTip = RoofCorner(0x89D73259, new(655.77f, 276.92f, 83.81f), false);
        Assert.InRange(Vector3.Distance(leftTip, rightTip), 0, .005f);
        // At the park bend the coarse curb cuts across the path. Keep it only until the full path loads.
        uint park = FileHash.Compute(@"worlds\windy_city\generated\roadresources\roadres_000000001aeda6fe.hgfx");
        var path = cached.Lod.Nodes.Single(n => n.Asset.Hash == park);
        var fallback = cached.Lod.Nodes.Single(n => n.Id == path.Parent);
        var pair = new Rendering.World.WorldLodGraph([fallback, path]);
        var eye = new Vector3(-935.34f, 8.26f, 66.76f);
        Assert.Equal(fallback, Assert.Single(pair.Select(eye, key => key == fallback.Asset).Visible));
        Assert.Equal(path, Assert.Single(pair.Select(eye, _ => true).Visible));
        Assert.Equal(fallback, Assert.Single(pair.Select(fallback.Center + Vector3.UnitZ * (fallback.Radius + 400), _ => true).Visible));
        var pavement = cached.LoadAsset(path.Asset).Scene;
        foreach (var edge in new Vector3[] { new(-931.67f, 4.80f, 60.39f), new(-933.37f, .10f, 60.39f) })
            Assert.Contains(pavement.Vertices, v => v.Normal.Z > .99f && Vector3.Distance(v.Position + pavement.Origin, edge) < .04f);
        // Both raised curb faces point towards the lane at the same cross-section.
        uint street = FileHash.Compute(@"worlds\windy_city\generated\roadresources\roadres_00000000887b79eb.hgfx");
        var road = cached.LoadAsset(nodes.First(n => n.Asset.Hash == street).Asset).Scene;
        // The sidewalk is wider than the turn. Its two straight back edges meet behind the bend.
        var corner = new Vector3(-887.24f, -1239.30f, 67.51f);
        Assert.Contains(road.Vertices, v => v.Normal.Z > .99f && Vector3.Distance(v.Position + road.Origin, corner) < .1f);
        foreach (int side in new[] { -1, 1 })
        {
            var lip = new Vector3(-906.316f + side * 11, -1210.81f, 67.64f);
            Assert.Contains(road.Vertices, v => side * v.Normal.X < -.9f && Vector3.Distance(v.Position + road.Origin, lip) < .25f);
        }
        int batch = Enumerable.Range(0, nodes.Count).First(i => nodes[i].Instances.Count > 1);
        Assert.Equal(nodes[batch].Instances, cached.Lod.Nodes[batch].Instances);
        Assert.Equal(skyline.ExpectedChildren, cached.Lod.Nodes.Count(node => node.Parent == skyline.Id));
        Assert.Equal(placements, cached.Lod.Nodes.Sum(node => Math.Max(1, node.Instances.Count)));
        if (Environment.GetEnvironmentVariable("HIKARI_TEST_RENDER_OUT") is { Length: > 0 } folder)
        {
            // The tallest tiles, for the world's landmark.
            var tallest = nodes.Where(node => node.Asset.Extension == 7)
                .OrderByDescending(node => node.Center.Z + node.Radius).Take(8)
                .Select(node => $"{index.NameOf(node.Asset.Hash)} centre {node.Center} radius {node.Radius} reach {node.Distance}");
            File.WriteAllLines(System.IO.Path.Combine(folder, "world.txt"),
                [$"units {index.MapCount} nodes {nodes.Count} placements {placements} trees {trees} tiles {tiles} roofs {roofs} sectors {sectors} roads {roads} detailed {detailed}", .. read, .. tallest]);
            // Downtown, from the south, looking north (-π/2) and a little down; and from above.
            WatchDogsRender.SaveWorldPng(index, System.IO.Path.Combine(folder, "world_downtown.png"), new Vector3(-902, -1300, 103), -MathF.PI / 2, .15f);
            WatchDogsRender.SaveWorldPng(index, System.IO.Path.Combine(folder, "world_above.png"), new Vector3(-600, -2200, 900), -MathF.PI / 2, .6f);
            WatchDogsRender.SaveWorldPng(index, System.IO.Path.Combine(folder, "world_bank.png"), new Vector3(830, -1160, 98), -1.57f, .45f);
            WatchDogsRender.SaveWorldPng(index, System.IO.Path.Combine(folder, "world_night.png"), new Vector3(-600, -2200, 240), -1.57f, .08f, 22);
            // Junction and lane paint up close, then a pedestrian's view of the same block.
            WatchDogsRender.SaveWorldPng(index, System.IO.Path.Combine(folder, "world_junction.png"), new Vector3(-911, -1220, 77), -MathF.PI / 2, .37f);
            WatchDogsRender.SaveWorldPng(index, System.IO.Path.Combine(folder, "world_curb.png"), new Vector3(-896.2f, -1215, 68.1f), -1.7f, .18f);
            WatchDogsRender.SaveWorldPng(index, System.IO.Path.Combine(folder, "world_street.png"), new Vector3(-895, -1210, 69), -MathF.PI / 2, .08f);
        }
    }
}
