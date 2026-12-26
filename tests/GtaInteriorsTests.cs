using System.Numerics;
using CommonFury.Hashing;
using FiveFury.Bounds;
using HikariHopper.Games.Gta5.Files;
using HikariHopper.Games.Gta5.World;
using HikariHopper.Rendering;

namespace HikariHopper.Tests;

/// <summary>What GTA V's interiors do to the light: of the whole view from inside one or looking in, and of what's in them.</summary>
public sealed class GtaInteriorsTests
{
    private static readonly uint Hall = new Hash32("hall").Value, Cellar = new Hash32("cellar").Value, Dim = new Hash32("dim").Value;

    private static readonly GameTimecycle Cycle = GameTimecycle.From(TimecycleXml.ParseWeather("""
        <timecycle_keyframe_data version="1.000000">
          <cycle name="EXTRASUNNY" regions="1">
            <region name="GLOBAL">
              <postfx_exposure>1 1 1 1 1 1 1 1 1 1 1 1 1</postfx_exposure>
            </region>
          </cycle>
        </timecycle_keyframe_data>
        """), new Dictionary<uint, TimecycleModifier>
    {
        [Hall] = Modifier(0, ("natural_ambient_multiplier", .2f), ("artificial_int_ambient_multiplier", .8f), ("postfx_exposure", 2)),
        [Cellar] = Modifier(1, ("natural_ambient_multiplier", 0), ("artificial_int_ambient_multiplier", .4f)),
        [Dim] = Modifier(2, ("artificial_int_ambient_multiplier", .5f)),
    });

    private static TimecycleModifier Modifier(int order, params (string Name, float Value)[] fields) =>
        new(order, 0, fields.ToDictionary(field => field.Name, field => (field.Value, 1f)));

    // A hall 10 m wide from the origin along x, a cellar after it, a doorway between them at x = 10 and one outside at x = 0,
    // each 2 m wide and high.
    private static GtaInteriorShape House(bool shut = false, uint hallFlags = 0) => new(1, new(0, -5, -1), new(20, 5, 9),
        [new(4, 0, 0, 0, 0), new(4, Hall, 0, 1, hallFlags), new(4, Cellar, 0, 1, 0)],
        [Door(1, 0, 0, shut), Door(1, 2, 10, false)]);

    private static GtaPortal Door(int from, int to, float x, bool shut, uint flags = 0) =>
        new(from, to, flags, shut, new(x, -1, 0), new(x, -1, 2), new(x, 1, 2), new(x, 1, 0));

    private static TimecyclePlace From(GtaInteriorShape shape, Vector3 eye, Vector3 forward)
    {
        var place = new TimecyclePlace();
        Vector3 right = Vector3.Normalize(Vector3.Cross(forward, Vector3.UnitZ));
        // Placed 100 m along x. Its floor is read in the background: none until it is.
        var interiors = new GtaInteriors([shape], [new(0, Matrix4x4.CreateTranslation(100, 0, 0))], Cycle, _ => GtaInteriorFloor.Read(Collision()));
        for (int i = 0; i < 100 && !place.InRoom; i++)
        {
            place.ClearRooms();
            interiors.Evaluate(eye + new Vector3(100, 0, 0), right, Vector3.Cross(right, forward), forward, new Vector2(1, 1), place);
            if (eye.X < 0)
                break;
            Thread.Sleep(5);
        }
        return place;
    }

    // The house's floors, each with its room's number, and its hall's ceiling 4 m up.
    private static BoundGeometry Collision()
    {
        var bound = new BoundGeometry();
        void Quad(byte room, float x, float z, bool up)
        {
            ushort first = (ushort)bound.Vertices.Count;
            bound.Vertices.AddRange([new(x, -5, z), new(x + 10, -5, z), new(x + 10, 5, z), new(x, 5, z)]);
            bound.Materials.Add(new BoundMaterial { RoomId = room });
            byte material = (byte)(bound.Materials.Count - 1);
            foreach (var (b, c) in new[] { (1, 2), (2, 3) })
                bound.Polygons.Add(new BoundTriangle(first, (ushort)(first + (up ? b : c)), (ushort)(first + (up ? c : b))) { MaterialIndex = material });
        }
        Quad(1, 0, 0, up: true);
        Quad(1, 0, 4, up: false);
        Quad(2, 10, 0, up: true);
        // The ground under it all, in no room.
        Quad(0, 0, .5f, up: true);
        return bound;
    }

    [Fact]
    public void The_room_is_the_first_floor_with_a_number_straight_down()
    {
        GtaInteriorFloor floor = GtaInteriorFloor.Read(Collision());
        Assert.Equal(1, floor.RoomAt(new(5, 0, 1.7f)).Room);
        Assert.Equal(2, floor.RoomAt(new(15, 0, 1.7f)).Room);
        // On the floor itself; over the ceiling, on the roof; past the walls; under the floor; and out of reach.
        Assert.Equal(1, floor.RoomAt(new(5, 0, 0)).Room);
        Assert.Equal(0, floor.RoomAt(new(5, 0, 6)).Room);
        Assert.Equal(0, floor.RoomAt(new(25, 0, 1)).Room);
        Assert.Equal(0, floor.RoomAt(new(5, 0, -1)).Room);
        Assert.Equal(0, floor.RoomAt(new(15, 0, 17)).Room);
    }

    [Fact]
    public void In_a_room_the_view_takes_its_modifiers_then_those_of_what_it_sees_through_its_openings()
    {
        // Facing the cellar's doorway from 4 m: 2 m of 8 each way.
        TimecyclePlace place = From(House(), new(6, 0, 1), Vector3.UnitX);
        Assert.True(place.InRoom);
        Assert.Equal(2, place.Rooms.Count);
        Assert.Equal((Cycle.Modifiers[Hall], 1f), (place.Rooms[0].Primary, place.Rooms[0].Weight));
        Assert.Same(Cycle.Modifiers[Cellar], place.Rooms[1].Primary);
        Assert.Equal(1 / 16f, place.Rooms[1].Weight, 3);
        // Facing the way out, the outside; shut, nothing.
        place = From(House(), new(4, 0, 1), -Vector3.UnitX);
        Assert.Null(place.Rooms[1].Primary);
        Assert.Equal(1 / 16f, place.Rooms[1].Weight, 3);
        Assert.Single(From(House(shut: true), new(4, 0, 1), -Vector3.UnitX).Rooms);
    }

    [Fact]
    public void Outside_the_view_takes_only_what_it_sees_through_the_openings()
    {
        TimecyclePlace place = From(House(), new(-4, 0, 1), Vector3.UnitX);
        Assert.False(place.InRoom);
        TimecycleRoom hall = Assert.Single(place.Rooms);
        Assert.Same(Cycle.Modifiers[Hall], hall.Primary);
        Assert.Equal(1 / 16f, hall.Weight, 3);
        Assert.Empty(From(House(), new(-4, 0, 1), -Vector3.UnitX).Rooms);
        Assert.Empty(From(House(shut: true), new(-4, 0, 1), Vector3.UnitX).Rooms);
    }

    [Fact]
    public void A_room_without_the_sun_says_so()
    {
        Assert.True(From(House(hallFlags: GtaRoom.NoDirectionalLight), new(6, 0, 1), Vector3.UnitX).NoSun);
        Assert.False(From(House(), new(6, 0, 1), Vector3.UnitX).NoSun);
    }

    [Fact]
    public void Higher_over_a_room_than_it_is_the_camera_is_outside()
    {
        // The cellar has no ceiling: 4 m high, by its map.
        Assert.True(From(House(), new(15, 0, 4), Vector3.UnitY).InRoom);
        Assert.False(From(House(), new(15, 0, 6), Vector3.UnitY).InRoom);
    }

    [Fact]
    public void What_takes_its_ambient_from_where_it_is_takes_its_rooms_and_near_an_opening_whats_beyond()
    {
        GtaInteriorShape house = House();
        Near(new Vector2(.2f, .8f), house.AmbientScale(1, new(5, 0, 1), Cycle));
        // In the doorway outside, the outside's: all the natural ambient and no artificial. Shut, its room's.
        Near(Vector2.UnitX, house.AmbientScale(1, new(0, 0, 1), Cycle));
        Near(new Vector2(.2f, .8f), House(shut: true).AmbientScale(1, new(0, 0, 1), Cycle));
        // The cellar's doorway lets the brighter hall in, and the darker cellar doesn't darken the hall.
        Near(new Vector2(0, .4f), house.AmbientScale(2, new(18, 0, 1), Cycle));
        Near(new Vector2(.2f, .8f), house.AmbientScale(2, new(10, 0, 1), Cycle));
        Near(new Vector2(.2f, .8f), house.AmbientScale(1, new(10, 0, 1), Cycle));
    }

    private static void Near(Vector2 expected, Vector2 actual) => Assert.True(Vector2.Distance(expected, actual) < 1e-4f, $"{expected}, not {actual}");

    [Fact]
    public void A_room_applies_its_modifiers_by_its_blend_and_the_secondary_over_the_primary()
    {
        GtaInteriorShape Of(uint primary, uint secondary, float blend) => new(1, default, Vector3.One, [default, new(4, primary, secondary, blend, 0)], []);
        Near(new Vector2(.6f, .9f), Of(Hall, 0, .5f).AmbientScale(1, default, Cycle));
        Near(new Vector2(.2f, .5f), Of(Hall, Dim, 1).AmbientScale(1, default, Cycle));
        // Without modifiers, or a value of its own: all the natural ambient, no artificial.
        Near(Vector2.UnitX, Of(0, 0, 1).AmbientScale(1, default, Cycle));
    }

    [Fact]
    public void An_openings_share_is_what_the_view_has_of_it()
    {
        Vector2 tangent = new(1, 1);
        Assert.Equal(1, GtaInteriors.Share([new(-9, -9, 1), new(-9, 9, 1), new(9, 9, 1), new(9, -9, 1)], tangent), 3);
        Assert.Equal(.25f, GtaInteriors.Share([new(0, 0, 1), new(0, 9, 1), new(9, 9, 1), new(9, 0, 1)], tangent), 3);
        Assert.Equal(0, GtaInteriors.Share([new(-1, -1, -1), new(-1, 1, -1), new(1, 1, -1), new(1, -1, -1)], tangent));
    }

    [Fact]
    public void Rooms_are_blended_over_a_field_by_their_share_of_the_view()
    {
        var first = new TimecycleRoom(Modifier(0, ("postfx_exposure", 2)), null, 1, 1);
        Assert.Equal(2, TimecycleModifierBlend.ApplyRooms("postfx_exposure", 1, [first], 1), 3);
        // Half inside: half way from the outside's.
        Assert.Equal(1.5f, TimecycleModifierBlend.ApplyRooms("postfx_exposure", 1, [first], .5f), 3);
        // A quarter of the view on a room of 6, over the first's.
        var second = new TimecycleRoom(Modifier(1, ("postfx_exposure", 6)), null, 1, .25f);
        Assert.Equal(3, TimecycleModifierBlend.ApplyRooms("postfx_exposure", 1, [first, second], 1), 3);
        // A field no room sets stays.
        Assert.Equal(7, TimecycleModifierBlend.ApplyRooms("postfx_intensity_bloom", 7, [first, second], 1), 3);
    }
}
