using HikariHopper.Rendering.World;
using RedFury.Rpf;
using RedFury.Textures;

namespace HikariHopper.Tests;

// RedFury's tests of the flags the world catalog reads, which the world copied from it.
public sealed class Rdr2WorldCatalogFlagsTests
{
    [Fact]
    public void CatalogUsesFull64BitArchetypeMaskNotLegacyFlagsAndCachesIt()
    {
        const ulong mask = 0xFEDCBA9800000800;
        var types = new Rdr2WorldFixture(); var typeRoot = types.Add(Rdr2WorldFixture.TypeSchema());
        var archetype = types.Add(Rdr2WorldFixture.ArchetypeSchema());
        archetype.U(0xE6E17F14, 9); archetype.U(0x9A77C7C5, 10); archetype.U(0x069004B2, 2);
        archetype.Q(0xC067A638, mask); archetype.U(0x67D26872, 0x2000);
        archetype.F(0x82E8C5DE, 2); archetype.F(0xBF74DFA7, 100);
        types.Pointers(typeRoot, 0x018A3B1B, archetype);
        var maps = new Rdr2WorldFixture(); var mapRoot = maps.Add(Rdr2WorldFixture.MapSchema()); mapRoot.U(0xE6E17F14, 123);
        var entity = maps.Add(Rdr2WorldFixture.EntitySchema());
        entity.U(0xA023A02C, 9); entity.U(0x67D26872, 0x08000002); entity.U(0xD89231BD, uint.MaxValue);
        entity.V(0x77DD4010, new(0, 0, 0, 1)); entity.F(0x9CA32637, 1); entity.F(0x10FB7C42, 1);
        maps.Pointers(mapRoot, 0xCCAB9307, entity);
        string path = Path.Combine(Path.GetTempPath(), $"redfury-flags-{Guid.NewGuid():N}.rpf");
        string cache = path + ".index";
        try
        {
            var builder = new RpfBuilder();
            builder.Files.Add(RpfFile.FromResource(new(1), types.Build(typeRoot), 74));
            builder.Files.Add(RpfFile.FromResource(new(123), maps.Build(mapRoot), 73)); builder.Save(path);
            var catalog = Rdr2WorldCatalog.Load(new RpfTextureCatalog([path]), null, cancellation: TestContext.Current.CancellationToken);
            var node = Assert.Single(catalog.Lod.Nodes);
            Assert.Equal(mask, node.ArchetypeFlags); Assert.Equal(0x08000002u, node.EntityFlags);
            Assert.Equal(WorldRenderPass.Shadows | WorldRenderPass.WaterReflections, WorldVisibility.Resolve(node.EntityFlags, node.ArchetypeFlags));
            string fingerprint = new('B', 64); catalog.SaveCache(cache, fingerprint);
            Assert.Equal(node, Assert.Single(Rdr2WorldCatalog.ReadCache(cache, fingerprint).Lod.Nodes));
        }
        finally { File.Delete(path); File.Delete(cache); }
    }

    [Fact]
    public void CatalogKnowsWhatTheGameAnimatesByItselfAndCachesIt()
    {
        var types = new Rdr2WorldFixture(); var typeRoot = types.Add(Rdr2WorldFixture.TypeSchema());
        // One that starts its clip, one a script plays, one whose texture scrolls.
        var made = new[] { (9u, 0x80200ul), (19u, 0x200ul), (29u, 0x400ul) }.Select(item =>
        {
            var archetype = types.Add(Rdr2WorldFixture.ArchetypeSchema());
            archetype.U(0xE6E17F14, item.Item1); archetype.U(0x9A77C7C5, item.Item1 + 1); archetype.U(0x069004B2, 2); archetype.U(0x19471791, 77);
            archetype.Q(0xC067A638, item.Item2); archetype.F(0x82E8C5DE, 2); archetype.F(0xBF74DFA7, 100); return archetype;
        }).ToArray();
        types.Pointers(typeRoot, 0x018A3B1B, made);
        var maps = new Rdr2WorldFixture(); var mapRoot = maps.Add(Rdr2WorldFixture.MapSchema()); mapRoot.U(0xE6E17F14, 123);
        var entity = maps.Add(Rdr2WorldFixture.EntitySchema());
        entity.U(0xA023A02C, 9); entity.U(0xD89231BD, uint.MaxValue);
        entity.V(0x77DD4010, new(0, 0, 0, 1)); entity.F(0x9CA32637, 1); entity.F(0x10FB7C42, 1);
        maps.Pointers(mapRoot, 0xCCAB9307, entity);
        string path = Path.Combine(Path.GetTempPath(), $"redfury-moving-{Guid.NewGuid():N}.rpf"), cache = path + ".index";
        try
        {
            var builder = new RpfBuilder();
            builder.Files.Add(RpfFile.FromResource(new(1), types.Build(typeRoot), 74));
            builder.Files.Add(RpfFile.FromResource(new(123), maps.Build(mapRoot), 73)); builder.Save(path);
            var catalog = Rdr2WorldCatalog.Load(new RpfTextureCatalog([path]), null, cancellation: TestContext.Current.CancellationToken);
            Assert.Equal([new WorldMovingObject(9, 77, true, false), new WorldMovingObject(29, 77, false, true)], catalog.Moving.Values.OrderBy(own => own.Name));
            Assert.Equal(new WorldMovingObject(9, 77, true, false), catalog.Moving[Assert.Single(catalog.Lod.Nodes).Asset]);
            string fingerprint = new('E', 64); catalog.SaveCache(cache, fingerprint);
            Assert.Equal(catalog.Moving, Rdr2WorldCatalog.ReadCache(cache, fingerprint).Moving);
        }
        finally { File.Delete(path); File.Delete(cache); }
    }

    [Fact]
    public void CatalogCarriesTimeArchetypeFlagsAndUntimedPlacementsAreActiveEveryHour()
    {
        var types = new Rdr2WorldFixture(); var typeRoot = types.Add(Rdr2WorldFixture.TypeSchema());
        var timed = types.Add(Rdr2WorldFixture.ArchetypeSchema(0x76B0C56C)); var plain = types.Add(Rdr2WorldFixture.ArchetypeSchema());
        foreach (var (archetype, name) in new[] { (timed, 9u), (plain, 11u) })
        { archetype.U(0xE6E17F14, name); archetype.U(0x9A77C7C5, name + 1); archetype.U(0x069004B2, 2); archetype.F(0x82E8C5DE, 2); archetype.F(0xBF74DFA7, 100); }
        timed.U(0x8609D52C, 0x01E0007F);
        types.Pointers(typeRoot, 0x018A3B1B, timed, plain);
        var maps = new Rdr2WorldFixture(); var mapRoot = maps.Add(Rdr2WorldFixture.MapSchema()); mapRoot.U(0xE6E17F14, 123);
        var entities = new[] { 9u, 11u }.Select((name, i) =>
        {
            var entity = maps.Add(Rdr2WorldFixture.EntitySchema());
            entity.U(0xA023A02C, name); entity.U(0xD89231BD, uint.MaxValue); entity.V(0x01166164, new(i * 50, 0, 0, 0));
            entity.V(0x77DD4010, new(0, 0, 0, 1)); entity.F(0x9CA32637, 1); entity.F(0x10FB7C42, 1); return entity;
        }).ToArray();
        maps.Pointers(mapRoot, 0xCCAB9307, entities);
        string path = Path.Combine(Path.GetTempPath(), $"redfury-time-{Guid.NewGuid():N}.rpf"), cache = path + ".index";
        try
        {
            var builder = new RpfBuilder();
            builder.Files.Add(RpfFile.FromResource(new(1), types.Build(typeRoot), 74));
            builder.Files.Add(RpfFile.FromResource(new(123), maps.Build(mapRoot), 73)); builder.Save(path);
            var catalog = Rdr2WorldCatalog.Load(new RpfTextureCatalog([path]), null, cancellation: TestContext.Current.CancellationToken);
            var nodes = catalog.Lod.Nodes.OrderBy(n => n.Id.Index).ToArray();
            Assert.Equal(0x01E0007Fu, nodes[0].TimeFlags); Assert.True(nodes[0].IsTimed);
            Assert.Equal(WorldTimeFlags.AllHours, nodes[1].TimeFlags); Assert.False(nodes[1].IsTimed);
            string fingerprint = new('D', 64); catalog.SaveCache(cache, fingerprint);
            Assert.Equal(nodes, Rdr2WorldCatalog.ReadCache(cache, fingerprint).Lod.Nodes.OrderBy(n => n.Id.Index));
        }
        finally { File.Delete(path); File.Delete(cache); }
    }
}
