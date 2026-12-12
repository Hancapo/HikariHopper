using System.Numerics;
using RedFury.Meta;
using RedFury.World;
using RedFury.Ymap;
using RedFury.Ytyp;

namespace HikariHopper.Tests;

// RedFury's test of how the world catalog places a rotated interior, which the world copied from it.
public sealed class Rdr2WorldCatalogMloTests
{
    internal static MetaDocument Schemas(bool map = false)
    {
        var f = new Rdr2WorldFixture(); var root = f.Add(map ? Rdr2WorldFixture.MapSchema() : Rdr2WorldFixture.TypeSchema());
        f.Add(Rdr2WorldFixture.ArchetypeSchema()); f.Add(Rdr2WorldFixture.ArchetypeSchema(0x10506455));
        f.Add(Rdr2WorldFixture.ArchetypeSchema(0x76B0C56C)); f.Add(Rdr2WorldFixture.EntitySchema()); f.Add(Rdr2WorldFixture.EntitySchema(true));
        f.Add(new Rdr2WorldFixture.Schema(0x0B1811F1).Add(MetaDataType.String, 0xE6E17F14)
            .Add(MetaDataType.AlignedVector3, 0xD9EF8236, 0xE78AA618).Add(MetaDataType.Single, 0xEA73A60B)
            .Add(MetaDataType.Hash, 0xA261E0A9, 0xC208509C).Add(MetaDataType.UInt32, 0x67D26872, 0x41E225B3)
            .Add(MetaDataType.Int32, 0x8264E631, 0x20F3D23E).Add(MetaDataType.Array, 0x8E05312C, 0x4B496F93));
        f.Add(new Rdr2WorldFixture.Schema(0x995072CA).Add(MetaDataType.UInt32, 0xF470D2FD, 0x9B649621, 0x67D26872, 0x46A92719, 0xD9394F28, 0x4131E934)
            .Add(MetaDataType.Single, 0x7C096C2E, 0x91171666, 0x96816DDF, 0x0854FDEE).Add(MetaDataType.Array, 0x4F42AEB3, 0x8E05312C));
        f.Add(new Rdr2WorldFixture.Schema(0xD6A799F9).Add(MetaDataType.Hash, 0xE6E17F14).Add(MetaDataType.Array, 0xDDFC2211, 0xCCAB9307));
        f.Add(new Rdr2WorldFixture.Schema(0x301D99A8).Add(MetaDataType.Hash, 0xE6E17F14).Add(MetaDataType.Vector4, 0x38DA06A2)
            .Add(MetaDataType.Single, 0xAFB02915, 0x13D14FA4).Add(MetaDataType.UInt32, 0x2543DC07, 0x16AF8FB2));
        return MetaDocument.Read(f.Build(root));
    }
    [Fact]
    public void MloRotationUsesDirectQuaternionForTransformBoundsAndCatalog()
    {
        var rotation = new Vector4(0, 0, 3 * MathF.Sqrt(0.5f), 3 * MathF.Sqrt(0.5f));
        var map = new YmapBuilder(Schemas(map: true)) { NameHash = 11 };
        map.Entities.Add(new MloInstanceInput { ArchetypeNameHash = 10, Position = new(10,20,30), Rotation = rotation, ScaleXY = 2, ScaleZ = 3,
            Minimum = new(1,2,-1), Maximum = new(4,6,3) });
        var read = RedFury.Ymap.Ymap.Read(map.Build().Write());
        WorldPlacement placement = Assert.IsType<MloInstance>(Assert.Single(read.Entities));
        Assert.Equal(rotation, placement.Rotation);
        Assert.Equal(2f, placement.ScaleXY); Assert.Equal(3f, placement.ScaleZ);
        Assert.True(Vector3.Distance(new(7,22,34), Vector3.Transform(new(2,3,4), placement.Transform)) < 0.0001f);
        Assert.True(Vector3.Distance(new(4,21,29), read.EntitiesMinimum) < 0.0001f);
        Assert.True(Vector3.Distance(new(8,24,33), read.EntitiesMaximum) < 0.0001f);

        var types = new YtypBuilder(Schemas()) { NameHash = 12 };
        types.Archetypes.Add(new ArchetypeInput { NameHash = 10, AssetNameHash = 10, Minimum = new(1,2,-1), Maximum = new(4,6,3) });
        string path = Path.Combine(Path.GetTempPath(), $"redfury-mlo-rotation-{Guid.NewGuid():N}.rpf");
        try
        {
            var archive = new RedFury.Rpf.RpfBuilder();
            archive.Files.Add(RedFury.Rpf.RpfFile.FromResource(new(12), types.Build().Meta.Resource, 74));
            archive.Files.Add(RedFury.Rpf.RpfFile.FromResource(new(11), read.Meta.Resource, 73)); archive.Save(path);
            var catalog = Rdr2WorldCatalog.Load(new RedFury.Textures.RpfTextureCatalog([path]), null, cancellation: TestContext.Current.CancellationToken);
            var node = Assert.Single(catalog.Lod.Nodes);
            Assert.True(Vector3.Distance(new(7,22,34), Vector3.Transform(new(2,3,4), node.Transform)) < 0.0001f);
            Assert.Equal(types.Build().Archetypes[0].SphereRadius, node.Radius);
            string fingerprint = new('C', 64); catalog.SaveCache(path + ".index", fingerprint);
            Assert.Equal(node.Transform, Assert.Single(Rdr2WorldCatalog.ReadCache(path + ".index", fingerprint).Lod.Nodes).Transform);
            byte[] obsolete = File.ReadAllBytes(path + ".index");
            System.Buffers.Binary.BinaryPrimitives.WriteInt32LittleEndian(obsolete.AsSpan(4), 7);
            System.Security.Cryptography.SHA256.HashData(obsolete.AsSpan(0, obsolete.Length - 32)).CopyTo(obsolete, obsolete.Length - 32);
            File.WriteAllBytes(path + ".index", obsolete);
            Assert.Throws<InvalidDataException>(() => Rdr2WorldCatalog.ReadCache(path + ".index", fingerprint));
        }
        finally { File.Delete(path); File.Delete(path + ".index"); }
    }
}
