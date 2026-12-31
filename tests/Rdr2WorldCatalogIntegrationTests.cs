using HikariHopper.Core;
using HikariHopper.Rendering.World;
using RedFury.Rpf;
using RedFury.Textures;
using RedFury.World;

namespace HikariHopper.Tests;

[Trait("Category", "Integration")]
// RedFury's test of the world catalog over the installed game, which the world copied from it.
public sealed class Rdr2WorldCatalogIntegrationTests(ITestOutputHelper output)
{
    [Fact]
    public void InstalledBaseMapsProduceResolvableLodCoverage()
    {
        string game = TestGames.Rdr2();
        var crypto = Rdr2Keys.Bundled.Crypto; var sources = WorldGameSource.ForGame(game, crypto);
        var catalog = sources.CreateBaseCatalog();
        Assert.Equal("commoncrc:\\data\\levels\\rdr3\\rdr3", WorldLevelRegistry.Read(sources.Read("platformcrc:/data/levels.ymt")!).ResolveContentPath("rdr3"));
        Assert.Contains(sources.Diagnostics, d => d.StartsWith("Content policy:", StringComparison.Ordinal));
        int snapshots = 0, interleaves = 0, firstMaps = 0;
        var world = Rdr2WorldCatalog.Load(catalog, crypto, output.WriteLine, TestContext.Current.CancellationToken,
            partial => { snapshots++; if (firstMaps == 0) firstMaps = partial.MapCount; }, () => interleaves++);
        Assert.True(snapshots > 0); Assert.True(firstMaps < world.MapCount); Assert.True(interleaves >= world.MapCount);
        Assert.True(world.MapCount > 1000, string.Join('\n', world.Diagnostics.Take(10)));
        Assert.True(world.Lod.Nodes.Count > 10000);
        Assert.Contains(world.Lod.Nodes, n => (n.EntityFlags & 0x00400000) != 0);
        output.WriteLine($"Authored no-shadow nodes: {world.Lod.Nodes.Count(n => (n.EntityFlags & 0x00400000) != 0)}");
        Assert.Contains(world.Lod.Nodes, n => n.ArchetypeFlags != 0);
        using (var ambient = new Rdr2WorldReads(catalog, crypto))
        {
            // The ambient boxes, and the cells of one of them.
            IReadOnlyList<Rdr2AmbientBox> boxes = ambient.AmbientBoxes();
            Assert.InRange(boxes.Count, 4000, 6000);
            Assert.Contains(boxes, box => box.Inside && !box.Outside);
            Rdr2AmbientBox porch = boxes.First(box => box.Outside);
            Rdr2AmbientCells cells = ambient.AmbientCells(porch.Zone)![$"{porch.Cells}_0"];
            Assert.Equal((porch.Size, porch.Size.X * porch.Size.Y * porch.Size.Z * 4), ((cells.X, cells.Y, cells.Z), cells.Data.Length));
            // A road's ruts only bend its normals: they're drawn by how that changes the light, not by their colour.
            var road = catalog.Find(RedFury.Hashing.Jenkins.Hash("val_03_road_d_11"), 2).Last().Load(crypto, e => RedFury.Ydr.Ydr.FromEntry(e));
            Assert.All(road.Drawable.Materials, material => Assert.True(Rdr2SurfaceMaterial.From(material, _ => null).Modulates));
            // Grass has how it moves and is tinted in its material, and where it takes its plant's colour on its vertices.
            var meadow = catalog.Find(RedFury.Hashing.Jenkins.Hash("rdr_grass_med_aa"), 2).Last().Load(crypto, e => RedFury.Ydr.Ydr.FromEntry(e));
            Rdr2Material grassy = Rdr2SurfaceMaterial.From(Assert.Single(meadow.Drawable.Materials), _ => null).Material;
            float[] grassValues = System.Runtime.InteropServices.MemoryMarshal.Cast<byte, float>(grassy.Uniforms.AsSpan()).ToArray();
            Assert.True(grassy is { Grass: true, DoubleSided: true, SubSampled: false });
            Assert.Equal((.25f, .45f, .85f), (grassValues[9], grassValues[136], grassValues[127]));
            Assert.True(grassValues[120] > 0 && grassValues[125] > grassValues[124]);
        }
        output.WriteLine($"Archetype shadow-only nodes: {world.Lod.Nodes.Count(n => (n.ArchetypeFlags & 0x800) != 0)}");
        var grassNodes = world.Lod.Nodes.Where(n => n.Grass is not null).ToArray();
        Assert.True(grassNodes.Length > 1000);
        Assert.All(grassNodes, n => Assert.Empty(n.Instances)); // Catalog must not expand the full map's grass.
        using (var reads = new RpfReadSession(crypto))
        {
            foreach (var grass in grassNodes.Where(n => n.Grass!.InstanceCount > 16).Take(6))
            {
                var expanded = Rdr2Grass.Load(grass, catalog, crypto, reads);
                var source = catalog.Find(grass.Id.Map, 73).Last().Load(crypto, e => RedFury.Ymap.Ymap.FromEntry(e), reads);
                Assert.Equal(source.GrassBatches[grass.Grass!.BatchIndex].Flags, grass.EntityFlags);
                Assert.Equal(grass.EntityFlags, expanded.EntityFlags);
                Assert.Equal(grass.ArchetypeFlags, expanded.ArchetypeFlags);
                Assert.NotEmpty(expanded.Instances); Assert.InRange(expanded.Instances.Count, 1, grass.Grass!.InstanceCount);
                Assert.All(expanded.Instances, p =>
                {
                    Assert.NotNull(p.Grass);
                    Assert.True(System.Numerics.Vector3.Distance(p.Center,grass.Center)+p.Radius <= grass.Radius+.01f);
                });
            }
        }
        var selected = world.Lod.Select(world.StartPosition, _ => true);
        Assert.NotEmpty(selected.Visible); Assert.NotEmpty(selected.Requested);
        Assert.Contains(world.Lod.Nodes, n => n.Parent is { } p && p.Map != n.Id.Map);
        using (var archive = RpfArchive.Open(Path.Combine(game,"levels_1.rpf"),crypto))
        using (var area = archive.Entries[289].OpenArchive())
        {
            var fenceMap = RedFury.Ymap.Ymap.FromEntry(area.Entries[62]);
            var a = fenceMap.Entities[25]; var b = fenceMap.Entities[26];
            var node = Assert.Single(world.Lod.Nodes, n => n.Id == new WorldEntityId(fenceMap.NameHash,25));
            Assert.Equal(a.Transform,node.Transform);
            Assert.Equal(a.Flags, node.EntityFlags);
            var axis = System.Numerics.Vector3.Normalize(System.Numerics.Vector3.TransformNormal(System.Numerics.Vector3.UnitX,node.Transform));
            var line = System.Numerics.Vector3.Normalize(b.Position-a.Position);
            Assert.True(Math.Abs(System.Numerics.Vector3.Dot(axis,line)) > .999f);
        }
        // Real tree batches are separate from the regular entity array. Their inherited
        // zero quaternion/scale must not erase the authored instance matrices.
        var treeMap = catalog.Find(0x1EE765B9, 73).Last().Load(crypto, e => RedFury.Ymap.Ymap.FromEntry(e));
        var batch = treeMap.PropBatches.Single(b => b.ArchetypeNameHash == 0x71E10D9A);
        Assert.True(batch.Instances.Count > 0);
        foreach (var instance in batch.Instances)
        {
            var rows = instance.TransformRows;
            var position = new System.Numerics.Vector3(rows.Row0.W, rows.Row1.W, rows.Row2.W);
            var treeNodes = world.Lod.Nodes.Where(n => n.Id.Map == treeMap.NameHash && n.Asset.Hash == 0x71E10D9A).ToArray();
            Assert.All(treeNodes, n => Assert.Null(n.Parent));
            Assert.All(treeNodes, n => Assert.Equal(batch.Flags, n.EntityFlags));
            var placed = Assert.Single(treeNodes.SelectMany(n => n.Instances), n => n.Transform.Translation == position);
            Assert.True(placed.Radius > 0); Assert.Equal(instance.Transform, placed.Transform);
        }
        string temporary = Path.Combine(Path.GetTempPath(), $"hikari-rdr2-world-{Guid.NewGuid():N}.bin");
        try
        {
            string fingerprint = new('A', 64); world.SaveCache(temporary, fingerprint);
            var restored = Rdr2WorldCatalog.ReadCache(temporary, fingerprint);
            Assert.Equal(world.StartPosition, restored.StartPosition); Assert.Equal(world.MapCount, restored.MapCount);
            Assert.Equal(world.Lod.Nodes.Count, restored.Lod.Nodes.Count);
            for (int i = 0; i < world.Lod.Nodes.Count; i++)
            {
                Assert.Equal(world.Lod.Nodes[i] with { Instances = [], ArchetypeLights = WorldLightSet.Empty, EntityLights = WorldLightSet.Empty },
                    restored.Lod.Nodes[i] with { Instances = [], ArchetypeLights = WorldLightSet.Empty, EntityLights = WorldLightSet.Empty });
                Assert.Equal(world.Lod.Nodes[i].Instances, restored.Lod.Nodes[i].Instances);
                Assert.Equal(world.Lod.Nodes[i].ArchetypeLights.Primary, restored.Lod.Nodes[i].ArchetypeLights.Primary);
                Assert.Equal(world.Lod.Nodes[i].ArchetypeLights.Secondary, restored.Lod.Nodes[i].ArchetypeLights.Secondary);
                Assert.Equal(world.Lod.Nodes[i].EntityLights.Primary, restored.Lod.Nodes[i].EntityLights.Primary);
                Assert.Equal(world.Lod.Nodes[i].EntityLights.Secondary, restored.Lod.Nodes[i].EntityLights.Secondary);
            }
            Assert.Throws<InvalidDataException>(() => Rdr2WorldCatalog.ReadCache(temporary, new string('B', 64)));
            // A valid checksum must not make an index without the 64-bit archetype mask reusable.
            byte[] obsolete = File.ReadAllBytes(temporary);
            System.Buffers.Binary.BinaryPrimitives.WriteInt32LittleEndian(obsolete.AsSpan(4), 5);
            System.Security.Cryptography.SHA256.HashData(obsolete.AsSpan(0,obsolete.Length-32)).CopyTo(obsolete,obsolete.Length-32);
            File.WriteAllBytes(temporary,obsolete);
            Assert.Throws<InvalidDataException>(() => Rdr2WorldCatalog.ReadCache(temporary,fingerprint));
            using (var file = new FileStream(temporary, FileMode.Open, FileAccess.Write)) file.SetLength(32);
            Assert.Throws<InvalidDataException>(() => Rdr2WorldCatalog.ReadCache(temporary, fingerprint));
        }
        finally { File.Delete(temporary); }
        output.WriteLine($"World {world.MapCount} maps, {world.Lod.Nodes.Count} nodes, {selected.Visible.Count} visible, start {world.StartPosition}; diagnostics {world.Diagnostics.Count}");
    }

    [Fact]
    public void A_drawable_dictionary_is_read_once_for_all_its_members()
    {
        string game = TestGames.Rdr2();
        var crypto = Rdr2Keys.Bundled.Crypto;
        using var reads = new RpfReadSession(crypto);
        var catalog = new RpfTextureCatalog([Path.Combine(game, "levels_1.rpf")], crypto);
        // A small one with several members, all of them drawable.
        var (location, names) = catalog.Assets(4).Take(200).Select(found => (found, Members: found.Load(crypto, entry =>
                entry.Record.LogicalSize > 2 << 20 ? [] : RedFury.Ydd.Ydd.FromEntry(entry).Drawables.Select(member => member.NameHash).ToArray(), reads)))
            .First(found => found.Members.Length is > 1 and < 20);
        using var assets = new Rdr2WorldReads(catalog, crypto);
        // Asked for at once, as the streamer's workers do.
        var loaded = new WorldAsset[names.Length * 4];
        Parallel.For(0, loaded.Length, n => loaded[n] = Rdr2WorldAssets.Load(new WorldAssetKey(location.NameHash, 4, names[n % names.Length]), assets));

        Assert.All(loaded, asset => Assert.NotEmpty(asset.Scene.Models));
        Assert.Same(assets.Drawables(location), assets.Drawables(location));
        Assert.Equal(1, assets.DrawablesRead);
    }
}
