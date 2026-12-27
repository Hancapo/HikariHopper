using System.IO.Compression;
using System.Numerics;
using HikariHopper.Core;
using HikariHopper.Games.Witness;
using HikariHopper.Rendering;
using HikariHopper.Rendering.World;
using HikariHopper.ViewModels;
using Witfury.Models;

namespace HikariHopper.Tests;

/// <summary>The Witness as a game HikariHopper knows: its catalog entry, its archive of packages, its models and its island.</summary>
[Collection(ExplorerCollection.Name)]
public sealed class WitnessGameTests : ExplorerTestBase
{
    // A game folder with an archive of one package: not a real installation.
    private string FakeWitness()
    {
        string root = Directory.CreateDirectory(Path.Combine(Work, "The Witness")).FullName;
        File.WriteAllBytes(Path.Combine(root, "witness64_d3d11.exe"), []);
        using var package = new MemoryStream();
        Zip(package, ("rock.mesh", [1, 2, 3]), ("rock.texture", [4]));
        using FileStream archive = File.Create(Path.Combine(root, "data-pc.zip"));
        Zip(archive, ("island_0.pkg", package.ToArray()), ("sky.variables.raw", ":/render/sky\nfog_start 12"u8.ToArray()));
        return root;
    }

    private static void Zip(Stream target, params (string Name, byte[] Data)[] files)
    {
        using var zip = new ZipArchive(target, ZipArchiveMode.Create, true);
        foreach (var (name, data) in files)
            using (Stream entry = zip.CreateEntry(name, CompressionLevel.NoCompression).Open())
                entry.Write(data);
    }

    [Fact]
    public void The_Witness_is_a_game_of_one_edition_in_the_catalog()
    {
        GameEditionInfo witness = GameCatalog.Edition(WitnessGame.Id)!;
        Assert.Single(witness.Game.Editions);
        Assert.Equal("The Witness", witness.ShortName);
        Assert.Equal("witness64_d3d11.exe", GameSettings.GameExecutable(WitnessGame.Id));
        Assert.True(witness.Game.HasWorld);
        Assert.Equal(WitnessGame.Id, GameSettings.GameEditionForPath(FakeWitness()));
    }

    [Fact]
    public void Its_archive_is_known_by_its_whole_name_and_its_packages_are_folders()
    {
        string archive = Path.Combine(FakeWitness(), "data-pc.zip");
        Assert.True(ArchiveFormat.IsArchive(archive));
        Assert.False(ArchiveFormat.IsArchive(Path.Combine(Work, "other.zip")));
        ArchiveNode node = ArchiveNode.OpenRoot(archive, new WitnessKeys());
        try
        {
            Assert.IsType<PackageArchiveNode>(node);
            Assert.Contains(node.EnumerateEntries(), entry => entry.Name == "island_0.pkg");
            Assert.Equal(":/render/sky\nfog_start 12"u8.ToArray(), node.EntryAt("sky.variables.raw")!.Read());
        }
        finally
        {
            node.Close();
        }
        Assert.Equal("Texture", RpfProvider.FileKind("rock.texture"));
        Assert.NotNull(GameModule.ImageReaderFor("rock.texture"));
    }

    [Fact]
    public void Files_are_found_by_name_whichever_package_holds_them()
    {
        WitnessFiles files = WitnessFiles.ForGame(FakeWitness());
        Assert.Same(files, WitnessFiles.ForGame(Path.Combine(Work, "The Witness")));
        Assert.Equal(new byte[] { 1, 2, 3 }, files.Read("ROCK.mesh"));
        Assert.Equal("data-pc.zip/island_0.pkg/rock.mesh", files.Locate("rock.mesh")!.Path);
        Assert.Null(files.Locate("missing.mesh"));
        Assert.Equal(12, files.Variables("sky.variables").Number("render/sky", "fog_start", 0));
        Assert.Null(files.Texture("rock"));
    }

    [Fact]
    public void Every_kind_of_surface_has_its_program_compiled()
    {
        GpuDeviceTestGate(gpu =>
        {
            foreach (string program in WitnessMaterial.Programs)
                Assert.NotNull(gpu.LazyModule("witness/" + program).Value);
        });
    }

    private static void GpuDeviceTestGate(Action<ViewportRenderer> test)
    {
        var gpu = TestGpu.Device();
        lock (gpu.Gate)
        {
            using var renderer = new ViewportRenderer(gpu);
            test(renderer);
        }
    }

    [Theory]
    [InlineData("ter_rocks_setA", "standard")]
    [InlineData("palmTree_short", "foliage")]
    [InlineData("obj_fol_shrub_shrub", "vegetation")]
    [InlineData("loc_swamp_catwalk_straight", "grate")]
    [InlineData("obj_sky_Clouds_puffCircular", "cloud")]
    public void Real_models_read_with_their_materials(string name, string program)
    {
        WitnessFiles files = WitnessFiles.ForGame(TestGames.Witness());
        DrawableScene scene = WitnessScene.Read(name, MeshAsset.Read(files.Read(name + ".mesh")!), files.Texture);
        Assert.NotEmpty(scene.Parts);
        Assert.Contains(scene.Materials.OfType<WitnessSurface>(), surface => surface.Material.Program == program || program == "standard");
        Assert.DoesNotContain(scene.Diagnostics, message => message.StartsWith("Texture not found", StringComparison.Ordinal));
        Assert.All(scene.Materials.OfType<WitnessSurface>().Where(surface => surface.Material.Program == program), surface => Assert.NotNull(surface.Material.Textures[0]));
    }

    [Fact]
    public void Moss_is_stacked_in_layers_that_grow_where_its_vertices_say()
    {
        WitnessFiles files = WitnessFiles.ForGame(TestGames.Witness());
        // Four layers by default; a hedge has eight, and half of them at its next level.
        foreach (var (name, layers, further) in new[] { ("loc_sym_Cliff_Piece03_Moss", 4, 4), ("loc_keep_maze_I", 8, 4) })
        {
            MeshAsset mesh = MeshAsset.Read(files.Read(name + ".mesh")!);
            DrawableScene scene = WitnessScene.Read(name, mesh, files.Texture);
            foreach (SurfacePart part in scene.Parts.Where(part => ((WitnessSurface)scene.Materials[part.Material]).Material.Type == MaterialType.Hedge))
                Assert.Contains(mesh.Surfaces, surface => surface.Lod == part.Lod && part.IndexCount == surface.IndexCount * (part.Lod == 0 ? layers : further));
        }
    }

    [Fact]
    public void The_island_is_indexed_with_its_clusters_grass_and_lights_and_leaves_out_what_the_game_hides()
    {
        string root = TestGames.Witness();
        var stages = new List<string>();
        WitnessWorldIndex index = WitnessWorldIndex.Build(root, progress => stages.Add(progress.Stage), TestContext.Current.CancellationToken);
        Assert.Equal("Ready", stages[^1]);
        Assert.Empty(index.Lod.Diagnostics);
        Assert.InRange(index.Lod.Nodes.Count, 25_000, 35_000);
        Assert.Contains(index.Lod.Nodes, node => node.ExpectedChildren > 0 && node.Transform == Matrix4x4.Identity);
        // The secret ending's rooms are far above the island, in a group that starts hidden.
        Assert.DoesNotContain(index.Lod.Nodes, node => node.Center is { X: < -350, Z: > 140 and < 200 } && index.NameOf(node.Asset.Hash).Contains("TheRoom", StringComparison.Ordinal));

        WorldLodNode grass = index.Lod.Nodes.First(node => node.Grass is { InstanceCount: > 100 });
        WorldLodNode expanded = index.CreateGrass()!(grass, TestContext.Current.CancellationToken);
        Assert.Equal(grass.Grass!.InstanceCount, expanded.Instances.Count);
        Assert.All(expanded.Instances, plant => Assert.InRange(Vector3.Distance(plant.Center, grass.Center), 0, grass.Radius * 1.5f + 2));

        WorldLodNode rock = index.Lod.Nodes.First(node => index.NameOf(node.Asset.Hash) == "ter_rocks_setA.mesh");
        Assert.NotEqual(0u, rock.TintValue);
        Assert.Equal("ter_rocks_setA", index.PlacementFiles(rock.Asset, 0).Name);
        Assert.NotEmpty(index.LoadAsset(rock.Asset).Scene.Parts);
    }

    [Fact]
    public void The_lightmaps_fill_their_atlases_within_the_layers()
    {
        string root = TestGames.Witness();
        WitnessFiles files = WitnessFiles.ForGame(root);
        string[] some = [.. files.Names.Where(name => name.EndsWith(".lightmap", StringComparison.Ordinal)).Order().Take(400)];
        WitnessLightmaps maps = WitnessLightmaps.Read(files, [.. some.Select(name => new WitnessPlacement(name, null)), new WitnessPlacement(null, new(1, 0, 0, .5f))]);
        Assert.Equal((ulong)(some.Length + 2) * WitnessLightmaps.RecordBytes, maps.RecordsSize);
        ReadOnlySpan<Vector4> records = maps.Values;
        // What has no lightmap is of neither atlas; an entity's colour says it's there.
        Assert.Equal(0, records[1].Z);
        Assert.Equal((0f, 1f), (records[^2].Z, records[^2].W));
        for (int i = 1; i <= some.Length; i++)
        {
            Vector4 rect = records[3 * i];
            float size = records[3 * i + 1].Z == 1 ? 4096 : 1024;
            Assert.True(rect.X + rect.Z <= size && rect.Y + rect.W <= size);
        }
    }
}
