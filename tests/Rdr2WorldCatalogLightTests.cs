using System.Buffers.Binary;
using System.Numerics;
using System.Security.Cryptography;
using HikariHopper.Rendering.World;
using RedFury.Meta;
using RedFury.Rpf;
using RedFury.Textures;

namespace HikariHopper.Tests;

// RedFury's tests of the lights the world catalog reads, which the world copied from it.
public sealed class Rdr2WorldCatalogLightTests
{
    [Fact]
    public void CatalogPreservesSharedArchetypeAndSeparateEntityLightsAcrossCache()
    {
        string archive = Path.Combine(Path.GetTempPath(), $"redfury-lights-{Guid.NewGuid():N}.rpf");
        string cache = archive + ".index";
        try
        {
            CreateArchive(archive);
            var catalog = Rdr2WorldCatalog.Load(new RpfTextureCatalog([archive]), null, cancellation: TestContext.Current.CancellationToken);
            Check(catalog);
            string fingerprint = new('A', 64);
            catalog.SaveCache(cache, fingerprint);
            var restored = Rdr2WorldCatalog.ReadCache(cache, fingerprint);
            Check(restored);
            Assert.Equal(catalog.Lod.Nodes[0].ArchetypeLights.Primary, restored.Lod.Nodes[0].ArchetypeLights.Primary);
            Assert.Equal(catalog.Lod.Nodes[0].ArchetypeLights.Secondary, restored.Lod.Nodes[0].ArchetypeLights.Secondary);
            Assert.Equal(catalog.Lod.Nodes[0].EntityLights.Primary, restored.Lod.Nodes[0].EntityLights.Primary);
            // The entity tint index travels with its node through the cache.
            Assert.Equal([3u, 0u], restored.Lod.Nodes.OrderBy(n => n.Id.Index).Select(n => n.TintValue));

            byte[] bytes = File.ReadAllBytes(cache);
            // A correctly checksummed obsolete cache must still be rejected.
            BinaryPrimitives.WriteInt32LittleEndian(bytes.AsSpan(4), 6);
            SHA256.HashData(bytes.AsSpan(0, bytes.Length - 32)).CopyTo(bytes, bytes.Length - 32);
            File.WriteAllBytes(cache, bytes);
            Assert.Throws<InvalidDataException>(() => Rdr2WorldCatalog.ReadCache(cache, fingerprint));
        }
        finally { File.Delete(archive); File.Delete(cache); }
    }

    [Theory]
    [InlineData(60, uint.MaxValue)] // Shared set table count.
    [InlineData(64, uint.MaxValue)] // First primary list count.
    [InlineData(563, 2u)] // First node's set reference: only indices 0 and 1 exist.
    public void CacheRejectsInvalidLightCountsAndReferencesEvenWithValidChecksum(int offset, uint invalid)
    {
        string archive = Path.Combine(Path.GetTempPath(), $"redfury-light-limits-{Guid.NewGuid():N}.rpf");
        string cache = archive + ".index";
        try
        {
            CreateArchive(archive);
            var catalog = Rdr2WorldCatalog.Load(new RpfTextureCatalog([archive]), null, cancellation: TestContext.Current.CancellationToken);
            string fingerprint = new('C', 64); catalog.SaveCache(cache, fingerprint);
            byte[] bytes = File.ReadAllBytes(cache);
            BinaryPrimitives.WriteUInt32LittleEndian(bytes.AsSpan(offset), invalid);
            SHA256.HashData(bytes.AsSpan(0, bytes.Length - 32)).CopyTo(bytes, bytes.Length - 32);
            File.WriteAllBytes(cache, bytes);
            Assert.Throws<InvalidDataException>(() => Rdr2WorldCatalog.ReadCache(cache, fingerprint));
        }
        finally { File.Delete(archive); File.Delete(cache); }
    }

    private static void Check(Rdr2WorldCatalog catalog)
    {
        Assert.Equal(2, catalog.Lod.Nodes.Count);
        var first = catalog.Lod.Nodes[0]; var second = catalog.Lod.Nodes[1];
        Assert.Same(first.ArchetypeLights, second.ArchetypeLights);
        var light = Assert.Single(first.ArchetypeLights.Primary);
        Assert.Equal(new Vector3(1, 2, 3), light.Position);
        Assert.Equal(new Vector3(1, 128 / 255f, 0), light.Color);
        Assert.Equal(new Vector3(4, 5, 6), light.ExtensionOffset);
        Assert.Equal(new Vector3(0, 0, -1), light.Direction);
        Assert.Equal(new Vector3(1, 0, 0), light.Tangent);
        Assert.Equal(new Vector3(2, 3, 4), light.Extents);
        Assert.Equal(-123, light.BoneTag); Assert.Equal(2, light.LightType);
        Assert.Equal(13, light.LightHash); Assert.Equal(0xFEDCBA98u, light.TimeFlags);
        Assert.Equal(17, light.Flashiness); Assert.Equal(21, light.GroupId);
        Assert.Equal(0xDEADBEEFu, light.Value66657D69); Assert.Equal(0xCAFEBABEu, light.ValueCED22A4C);
        Assert.Equal(0x87654321u, light.Flags); Assert.Equal(7.5f, light.Intensity);
        Assert.Equal(20, light.Falloff); Assert.Equal(2.5f, light.FalloffExponent);
        Assert.Equal(15, light.ConeInnerAngle); Assert.Equal(35, light.ConeOuterAngle);
        Assert.Equal(9, Assert.Single(first.ArchetypeLights.Secondary).Intensity);
        Assert.Equal(11, Assert.Single(first.EntityLights.Primary).Intensity);
        Assert.Empty(first.EntityLights.Secondary);
        Assert.Same(WorldLightSet.Empty, second.EntityLights);
    }

    private static void CreateArchive(string path)
    {
        var types = new Rdr2WorldFixture(); var typeRoot = types.Add(Rdr2WorldFixture.TypeSchema());
        var archetype = types.Add(Rdr2WorldFixture.ArchetypeSchema());
        archetype.U(0xE6E17F14, 9); archetype.U(0x9A77C7C5, 10); archetype.U(0x069004B2, 2);
        archetype.F(0x82E8C5DE, 2); archetype.F(0xBF74DFA7, 100);
        types.Pointers(typeRoot, 0x018A3B1B, archetype);
        AddLights(types, archetype, 7.5f, true);
        var maps = new Rdr2WorldFixture(); var root = maps.Add(Rdr2WorldFixture.MapSchema()); root.U(0xE6E17F14, 123);
        var schema = Rdr2WorldFixture.EntitySchema();
        var first = maps.Add(schema); var second = maps.Add(schema);
        foreach (var entity in new[] { first, second })
        {
            entity.U(0xA023A02C, 9); entity.U(0xD89231BD, uint.MaxValue);
            entity.V(0x77DD4010, new(0, 0, 0, 1)); entity.F(0x9CA32637, 1); entity.F(0x10FB7C42, 1);
        }
        first.U(0x3C852527, 3);
        AddLights(maps, first, 11, false);
        maps.Pointers(root, 0xCCAB9307, first, second);
        var builder = new RpfBuilder();
        builder.Files.Add(RpfFile.FromResource(new(1), types.Build(typeRoot), 74));
        builder.Files.Add(RpfFile.FromResource(new(123), maps.Build(root), 73)); builder.Save(path);
    }

    private static void AddLights(Rdr2WorldFixture fixture, Rdr2WorldFixture.Object owner, float intensity, bool secondary)
    {
        var extension = fixture.Add(new Rdr2WorldFixture.Schema(0x27922C43)
            .Add(MetaDataType.Hash, 0xE6E17F14).Add(MetaDataType.AlignedVector3, 0xD8950703)
            .Add(MetaDataType.Array, 0x10579DF2, 0xC4E96A00));
        extension.V(0xD8950703, new(4, 5, 6, 0));
        var schema = Rdr2WorldFixture.LightSchema(); var light = fixture.Add(schema);
        Vector(light, 0x39A625E4, new(1, 2, 3)); Vector(light, 0x34DF9828, new(0, 0, -1));
        Vector(light, 0x8E6F0BA9, new(1, 0, 0)); Vector(light, 0x2D3F79C0, new(2, 3, 4));
        light.Raw(0x5BDC13E3, [255, 128, 0]); light.U(0x29D7F7B0, unchecked((uint)-123));
        light.U(0x1CBBBE30, 2); light.U(0x26542706, 13); light.U(0x8609D52C, 0xFEDCBA98);
        light.U(0xE4447B12, 17); light.U(0x951BDD14, 21);
        light.U(0x66657D69, 0xDEADBEEF); light.U(0xCED22A4C, 0xCAFEBABE);
        light.U(0x67D26872, 0x87654321); light.F(0xEFCD993D, intensity); light.F(0xCC6806E8, 20);
        light.F(0x2BB342BA, 2.5f); light.F(0x455C3938, 15); light.F(0xF8D9E344, 35);
        extension.Array(0x10579DF2, light.Block, 1);
        if (secondary)
        {
            var other = fixture.Add(schema); other.F(0xEFCD993D, 9);
            extension.Array(0xC4E96A00, other.Block, 1);
        }
        fixture.Pointers(owner, 0xF17E7F28, extension);
    }

    private static void Vector(Rdr2WorldFixture.Object value, uint hash, Vector3 vector)
    {
        Span<byte> bytes = stackalloc byte[12];
        BinaryPrimitives.WriteSingleLittleEndian(bytes, vector.X);
        BinaryPrimitives.WriteSingleLittleEndian(bytes[4..], vector.Y);
        BinaryPrimitives.WriteSingleLittleEndian(bytes[8..], vector.Z);
        value.Raw(hash, bytes);
    }
}
