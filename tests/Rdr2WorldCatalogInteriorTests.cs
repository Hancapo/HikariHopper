using System.Numerics;
using System.Runtime.InteropServices;
using HikariHopper.Games.Rdr2.World;
using HikariHopper.Rendering.World;
using RedFury.Meta;
using RedFury.Rpf;
using RedFury.Textures;

namespace HikariHopper.Tests;

/// <summary>How the interiors of Red Dead Redemption 2's world are placed: the objects in them, and their rooms.</summary>
public sealed class Rdr2WorldCatalogInteriorTests
{
    [Fact]
    public void An_interior_is_placed_as_the_objects_in_it_with_its_rooms_and_the_cache_keeps_both()
    {
        string archive = Path.Combine(Path.GetTempPath(), $"hikari-interior-{Guid.NewGuid():N}.rpf"), cache = archive + ".index";
        try
        {
            CreateArchive(archive);
            var catalog = Rdr2WorldCatalog.Load(new RpfTextureCatalog([archive]), null, cancellation: TestContext.Current.CancellationToken);
            Check(catalog);
            string fingerprint = new('D', 64);
            catalog.SaveCache(cache, fingerprint);
            Check(Rdr2WorldCatalog.ReadCache(cache, fingerprint));
        }
        finally { File.Delete(archive); File.Delete(cache); }
    }

    private static void Check(Rdr2WorldCatalog catalog)
    {
        // The model it's the detail of, whose one child in the map is the interior: now both of its objects.
        WorldLodNode shell = Assert.Single(catalog.Lod.Nodes, node => !catalog.Interiors.ContainsKey(node.Id));
        Assert.Equal(2, shell.ExpectedChildren);
        WorldLodNode[] held = [.. catalog.Lod.Nodes.Where(node => catalog.Interiors.ContainsKey(node.Id)).OrderBy(node => catalog.Interiors[node.Id])];
        Assert.Equal([0, 1], held.Select(node => catalog.Interiors[node.Id]));
        Assert.All(held, node => Assert.Equal(shell.Id, node.Parent));
        // A quarter turn puts what's 3 m along x 3 m along y; the interior's reach is less than the archetype's.
        Assert.True(Vector3.Distance(new(100, 203, 10), held[0].Transform.Translation) < 1e-4f);
        Assert.True(Vector3.Distance(new(98, 200, 11), held[1].Transform.Translation) < 1e-4f);
        Assert.All(held, node => Assert.Equal(60, node.Distance));
        // The outside's room is left out; the other's round its objects and its opening.
        Rdr2PlacedInterior interior = Assert.Single(catalog.Rooms);
        Assert.Equal(new Rdr2Room(new(0, -1, 0), new(3, 2, 2), 77, 78), Assert.Single(interior.Rooms));
        Assert.True(Vector3.Distance(new(100, 200, 10), interior.Transform.Translation) < 1e-4f);
    }

    [Fact]
    public void A_place_has_what_the_smallest_room_round_it_changes()
    {
        var values = new Dictionary<uint, IReadOnlyDictionary<string, float>>
        {
            [1] = new Dictionary<string, float> { ["a"] = 1, ["b"] = 2, ["far_clip"] = 0 },
            [2] = new Dictionary<string, float> { ["b"] = 3 },
            [3] = new Dictionary<string, float> { ["a"] = 9 },
        };
        Rdr2Room hall = new(Vector3.Zero, new(10, 10, 4), 1, 2), closet = new(new(4, 4, 0), new(6, 6, 3), 3, 0);
        var interiors = new Rdr2Interiors([new(Matrix4x4.CreateTranslation(100, 0, 0), [hall, closet])], values);
        // The secondary goes over the first, and how far the world's drawn stays as it is.
        Assert.Equal(new Dictionary<string, float> { ["a"] = 1, ["b"] = 3 }, interiors.At(new(101, 1, 1)));
        Assert.Equal(new Dictionary<string, float> { ["a"] = 9 }, interiors.At(new(105, 5, 1)));
        Assert.Null(interiors.At(new(5, 5, 1)));
        Assert.Null(interiors.At(new(1000, 0, 0)));
    }

    private static void CreateArchive(string path)
    {
        var types = new Rdr2WorldFixture(); var typeRoot = types.Add(Rdr2WorldFixture.TypeSchema());
        var chair = types.Add(Rdr2WorldFixture.ArchetypeSchema());
        chair.U(0xE6E17F14, 9); chair.U(0x9A77C7C5, 10); chair.U(0x069004B2, 2); chair.F(0x82E8C5DE, 1); chair.F(0xBF74DFA7, 100);
        var entity = Rdr2WorldFixture.EntitySchema();
        Rdr2WorldFixture.Object Placed(Rdr2WorldFixture into, Rdr2WorldFixture.Schema schema, uint archetype, Vector3 at, Vector4 turn, int parent = -1)
        {
            var value = into.Add(schema);
            value.U(0xA023A02C, archetype); value.U(0xD89231BD, unchecked((uint)parent)); value.V(0x01166164, new(at, 0)); value.V(0x77DD4010, turn);
            value.F(0x9CA32637, 1); value.F(0x10FB7C42, 1);
            return value;
        }
        var interior = types.Add(Rdr2WorldFixture.ArchetypeSchema(0x10506455));
        interior.U(0xE6E17F14, 20);
        types.Pointers(interior, 0xCCAB9307, Placed(types, entity, 9, new(3, 0, 0), new(0, 0, 0, 1)), Placed(types, entity, 9, new(0, 2, 1), new(0, 0, 0, 1)));
        // The outside, then a room holding both, with an opening onto it.
        var rooms = new Rdr2WorldFixture.Schema(0x0B1811F1).Add(MetaDataType.Hash, 0xA261E0A9, 0xC208509C).Add(MetaDataType.Array, 0x8E05312C);
        var outside = types.Add(rooms); var inside = types.Add(rooms);
        inside.U(0xA261E0A9, 77); inside.U(0xC208509C, 78); types.UInts(inside, 0x8E05312C, false, 0, 1);
        interior.Array(0xCD20D7A8, types.Block(rooms.Hash, [.. outside.Bytes, .. inside.Bytes]), 2);
        var portals = new Rdr2WorldFixture.Schema(0x995072CA).Add(MetaDataType.UInt32, 0xF470D2FD, 0x9B649621).Add(MetaDataType.Array, 0x4F42AEB3);
        var opening = types.Add(portals); opening.U(0x9B649621, 1);
        Vector4[] corners = [new(1, -1, 0, 0), new(1, -1, 2, 0)];
        opening.Array(0x4F42AEB3, types.Block((uint)MetaDataType.AlignedVector3, MemoryMarshal.AsBytes(corners.AsSpan()).ToArray()), corners.Length);
        interior.Array(0x89F7E992, types.Block(portals.Hash, opening.Bytes), 1);
        types.Pointers(typeRoot, 0x018A3B1B, chair, interior);

        var maps = new Rdr2WorldFixture(); var root = maps.Add(Rdr2WorldFixture.MapSchema()); root.U(0xE6E17F14, 123);
        var shell = Placed(maps, entity, 9, new(100, 200, 10), new(0, 0, 0, 1)); shell.U(0xA687AC89, 1);
        float half = MathF.Sqrt(.5f);
        var placed = Placed(maps, Rdr2WorldFixture.EntitySchema(true), 20, new(100, 200, 10), new(0, 0, half, half), parent: 0); placed.F(0xBF74DFA7, 60);
        maps.Pointers(root, 0xCCAB9307, shell, placed);
        var builder = new RpfBuilder();
        builder.Files.Add(RpfFile.FromResource(new(1), types.Build(typeRoot), 74));
        builder.Files.Add(RpfFile.FromResource(new(123), maps.Build(root), 73)); builder.Save(path);
    }
}
