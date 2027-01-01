using System.Numerics;
using HikariHopper.Games.Gta5.Files;
using HikariHopper.Rendering;

namespace HikariHopper.Games.Gta5.World;

/// <summary>
/// A room of an interior: how high it is, its timecycle modifiers (by name hash; 0 for none), the secondary's values over the primary's,
/// how strongly they apply, and its flags (FiveFury's RoomFlags). The first room is the outside (its limbo).
/// </summary>
internal readonly record struct GtaRoom(float Height, uint Primary, uint Secondary, float Blend, uint Flags)
{
    /// <summary>The sun doesn't light what's seen from the room (RoomFlags.NoDirLight).</summary>
    public const uint NoDirectionalLight = 4;
}

/// <summary>An opening between two rooms (0 for the outside), its four corners in the interior's own coordinates, and its flags (PortalFlags).</summary>
/// <param name="Shut">It has a door that shuts it (PortalFlags.AllowClosing), which stands shut as its map places it.</param>
internal readonly record struct GtaPortal(int From, int To, uint Flags, bool Shut, Vector3 A, Vector3 B, Vector3 C, Vector3 D)
{
    private const uint Link = 2, Mirror = 4, IgnoreModifier = 8, OneWay = 1, LightBleed = 8192;

    /// <summary>Light and the rooms' modifiers pass through: it's no mirror, isn't told not to, and isn't shut.</summary>
    public bool Open => (Flags & (Mirror | IgnoreModifier | Link)) == 0 && !Shut;

    public bool IsOneWay => (Flags & OneWay) != 0;

    /// <summary>What's outside comes in by its own rule (the game's "light bleed").</summary>
    public bool Bleeds => (Flags & LightBleed) != 0;

    /// <summary>The room on the other side from <paramref name="room"/>, or -1 where it isn't on either.</summary>
    public int Beyond(int room) => From == room ? To : To == room ? From : -1;

    /// <summary>
    /// How near a point is to the opening, as the game feathers the ambient past one: whole within its radius, gone a
    /// quarter past it, both along the opening's upright and across it.
    /// </summary>
    public float Feather(Vector3 point)
    {
        const float Outer = 1.25f * 1.25f;
        Vector3 first = A - B, second = B - C;
        Vector3 upright = MathF.Abs(first.Z) > MathF.Abs(second.Z) ? first : second, across = MathF.Abs(first.Z) > MathF.Abs(second.Z) ? second : first;
        if (upright.LengthSquared() < 1e-6f || across.LengthSquared() < 1e-6f)
            return 0;
        Vector3 normal = Vector3.Normalize(Vector3.Cross(upright, across)), u = Vector3.Normalize(upright), v = Vector3.Normalize(across);
        Vector3 to = point - (A + C) / 2;
        float along = Vector3.Dot(normal, to);
        Vector3 one = along * normal + Vector3.Dot(u, to) * u, two = along * normal + Vector3.Dot(v, to) * v;
        float facing = one.LengthSquared() > 1e-12f ? Math.Clamp(Vector3.Dot(normal, Vector3.Normalize(one)), 0, 1) : 0;
        float radius = float.Lerp((A - C).LengthSquared(), MathF.Min(upright.LengthSquared(), across.LengthSquared()), facing) / 4;
        return Fade(one.LengthSquared(), radius) * Fade(two.LengthSquared(), across.LengthSquared() / 4);

        static float Fade(float distance, float radius) => 1 - Math.Clamp((distance - radius) / (radius * Outer - radius), 0, 1);
    }
}

/// <summary>
/// An interior's rooms and the openings between them, shared by every placement of it: by its archetype's name, which
/// is its collision's too, and the box around all in it (<paramref name="Min"/>, <paramref name="Max"/>), in its own coordinates.
/// </summary>
internal sealed record GtaInteriorShape(uint Name, Vector3 Min, Vector3 Max, GtaRoom[] Rooms, GtaPortal[] Portals)
{
    /// <summary>
    /// The ambient scales, natural and artificial, of an object at <paramref name="local"/> in a room, as the game works
    /// them out for one that takes them from where it is: its room's modifiers' (the natural one whole and no artificial
    /// where they set none); near an opening, those of the room beyond where they're brighter, and near one to the
    /// outside towards the outside's. What's in none (room 0, as most interiors' shells) takes no opening's.
    /// </summary>
    public Vector2 AmbientScale(int room, Vector3 local, GameTimecycle timecycle)
    {
        Vector2 plain = Of(room), bled = plain;
        float outside = 0, bledOutside = 0;
        bool bleeds = false;
        foreach (GtaPortal portal in Portals)
        {
            int beyond = portal.Beyond(room);
            if (room == 0 || beyond < 0 || !portal.Open)
                continue;
            float feather = portal.Feather(local);
            if (feather <= 0)
                continue;
            if (beyond == 0)
            {
                if (portal.Bleeds)
                    (bledOutside, bleeds) = (bledOutside + feather, true);
                else
                    outside += feather;
                continue;
            }
            Vector2 other = Of(beyond);
            ref Vector2 into = ref portal.Bleeds ? ref bled : ref plain;
            Vector2 raised = into + Vector2.Max(other - into, Vector2.Zero) * feather;
            bleeds |= portal.Bleeds && raised != into;
            into = raised;
        }
        Vector2 scale = bleeds ? new Vector2(float.Lerp(bled.X, 1, Math.Clamp(bledOutside, 0, 1)), bled.Y)
            : Vector2.Lerp(plain, Vector2.UnitX, Math.Clamp(outside, 0, 1));
        return Vector2.Clamp(scale, Vector2.Zero, Vector2.One);

        Vector2 Of(int number)
        {
            if (number < 0 || number >= Rooms.Length || Rooms[number] is not { Primary: not 0, Blend: > 0 } from)
                return Vector2.UnitX;
            return new(Scale("natural_ambient_multiplier", 1), Scale("artificial_int_ambient_multiplier", 0));

            float Scale(string name, float without) =>
                timecycle.Modifiers.TryGetValue(from.Secondary, out var second) && second.TryGetValue(name, out float value)
                    || timecycle.Modifiers.TryGetValue(from.Primary, out var first) && first.TryGetValue(name, out value)
                    ? 1 + (value - 1) * from.Blend : without;
        }
    }
}

/// <summary>An interior placed in the world: its shape's place among the shapes, where it stands, and the map that places it.</summary>
internal readonly record struct GtaPlacedInterior(int Shape, Matrix4x4 Transform, uint Map = 0);

/// <summary>
/// The interiors of GTA V's world, and what the one the camera is in, or looks into, does to the whole view, as the game
/// works it out each frame: its room's timecycle modifiers over the outside's timecycle, then those of the rooms seen
/// through its openings, or the outside itself, each by how much of the view its opening takes.
/// </summary>
internal sealed class GtaInteriors
{
    // How far from an interior the camera still looks into it from outside.
    private const float LookIn = 60;

    // An opening smaller than this share of the view changes nothing.
    private const float SmallestOpening = 0.01f;

    private readonly record struct Placed(GtaInteriorShape Shape, Matrix4x4 Transform, Matrix4x4 ToLocal, Vector3 Center, float Radius);

    private readonly Placed[] placed;
    private readonly GameTimecycle timecycle;

    /// <summary>The timecycle their rooms' modifiers are of.</summary>
    public GameTimecycle Timecycle => timecycle;

    // Each interior's floor by its name, read in the background the first time the camera is near one.
    private readonly Func<uint, GtaInteriorFloor?> readFloor;
    private readonly Dictionary<uint, Task<GtaInteriorFloor?>> floors = [];

    // The last camera asked for and its room, kept while it stands still.
    private (Vector3 Eye, (int, int)? Room)? last;

    /// <param name="readFloor">Reads an interior's collision, by its archetype's name; none for one without. Called on other threads.</param>
    public GtaInteriors(IReadOnlyList<GtaInteriorShape> shapes, IReadOnlyList<GtaPlacedInterior> interiors, GameTimecycle timecycle,
        Func<uint, GtaInteriorFloor?> readFloor)
    {
        this.timecycle = timecycle;
        this.readFloor = readFloor;
        placed = Kept(interiors.Select(interior => (shapes[interior.Shape], interior.Transform)));
    }

    private GtaInteriors(Placed[] placed, GameTimecycle timecycle, Func<uint, GtaInteriorFloor?> readFloor) =>
        (this.placed, this.timecycle, this.readFloor) = (placed, timecycle, readFloor);

    /// <summary>These with others before them, whose floors are read by <paramref name="floorOf"/>, and where it has none as these's are.</summary>
    public GtaInteriors With(IEnumerable<(GtaInteriorShape Shape, Matrix4x4 Transform)> others, Func<uint, GtaInteriorFloor?> floorOf) =>
        new([.. Kept(others), .. placed], timecycle, name => floorOf(name) ?? readFloor(name));

    private static Placed[] Kept(IEnumerable<(GtaInteriorShape Shape, Matrix4x4 Transform)> interiors)
    {
        var kept = new List<Placed>();
        foreach (var (shape, transform) in interiors)
        {
            if (shape.Rooms.Length < 2 || !Matrix4x4.Invert(transform, out Matrix4x4 toLocal))
                continue;
            float radius = (shape.Max - shape.Min).Length() / 2;
            if (float.IsFinite(radius) && shape.Max.X >= shape.Min.X)
                kept.Add(new Placed(shape, transform, toLocal, Vector3.Transform((shape.Min + shape.Max) / 2, transform), radius));
        }
        return [.. kept];
    }

    /// <summary>The room the camera at <paramref name="eye"/> is in, by the floor under it; none until its interior's is read.</summary>
    private (int Interior, int Room)? RoomAt(Vector3 eye)
    {
        if (last is { } kept && kept.Eye == eye)
            return kept.Room;
        var found = RoomAt(eye, out bool reading);
        last = reading ? null : (eye, found);
        return found;
    }

    private (int Interior, int Room)? RoomAt(Vector3 eye, out bool reading)
    {
        reading = false;
        for (int i = 0; i < placed.Length; i++)
        {
            ref readonly Placed interior = ref placed[i];
            if (Vector3.DistanceSquared(eye, interior.Center) > interior.Radius * interior.Radius)
                continue;
            Vector3 local = Vector3.Transform(eye, interior.ToLocal);
            if (Vector3.Clamp(local, interior.Shape.Min, interior.Shape.Max) != local)
                continue;
            uint name = interior.Shape.Name;
            if (!floors.TryGetValue(name, out Task<GtaInteriorFloor?>? floor))
                floors[name] = floor = Reading(name);
            reading |= !floor.IsCompleted;
            if (floor.IsCompletedSuccessfully && floor.Result?.RoomAt(local) is var (room, over) && room > 0 && room < interior.Shape.Rooms.Length
                && over <= interior.Shape.Rooms[room].Height + 0.5f)
                return (i, room);
        }
        return null;
    }

    // Apart, as a lambda in the loop above makes an object for each interior of the map, every frame.
    private Task<GtaInteriorFloor?> Reading(uint name) => Task.Run(() => readFloor(name));

    /// <summary>
    /// Puts into <paramref name="place"/> the rooms the view takes its timecycle from, for a camera at
    /// <paramref name="eye"/> whose view is <paramref name="right"/>, <paramref name="up"/> and <paramref name="forward"/>
    /// and as wide as <paramref name="tangent"/> (the tangents of half its angles).
    /// </summary>
    public void Evaluate(Vector3 eye, Vector3 right, Vector3 up, Vector3 forward, Vector2 tangent, TimecyclePlace place)
    {
        if (RoomAt(eye) is var (at, room))
        {
            Placed interior = placed[at];
            GtaRoom inside = interior.Shape.Rooms[room];
            place.NoSun = (inside.Flags & GtaRoom.NoDirectionalLight) != 0;
            place.InRoom = true;
            place.Rooms.Add(Modifiers(inside, 1));
            Look(interior, room, place);
            return;
        }
        // Outside: into the interior whose openings take the most of the view.
        List<TimecycleRoom>? best = null;
        float most = 0;
        for (int i = 0; i < placed.Length; i++)
        {
            float reach = placed[i].Radius + LookIn;
            if (Vector3.DistanceSquared(eye, placed[i].Center) > reach * reach)
                continue;
            place.Rooms.Clear();
            float seen = Look(placed[i], 0, place);
            if (seen > most)
                (best, most) = ([.. place.Rooms], seen);
        }
        place.Rooms.Clear();
        if (best is not null)
            place.Rooms.AddRange(best);

        // The rooms beyond a room's openings, or the outside, each by its opening's share of the view; how much of it they take together.
        float Look(in Placed interior, int from, TimecyclePlace into)
        {
            float together = 0;
            Matrix4x4 transform = interior.Transform;
            foreach (GtaPortal portal in interior.Shape.Portals)
            {
                int beyond = portal.Beyond(from);
                if (beyond < 0 || beyond >= interior.Shape.Rooms.Length || beyond == from || !portal.Open || from == 0 && portal.IsOneWay)
                    continue;
                float share = Share([View(portal.A), View(portal.B), View(portal.C), View(portal.D)], tangent);
                if (share <= SmallestOpening)
                    continue;
                into.Rooms.Add(beyond == 0 ? new TimecycleRoom(null, null, 1, share) : Modifiers(interior.Shape.Rooms[beyond], share));
                together += share;
            }
            return together;

            Vector3 View(Vector3 corner)
            {
                Vector3 to = Vector3.Transform(corner, transform) - eye;
                return new(Vector3.Dot(to, right), Vector3.Dot(to, up), Vector3.Dot(to, forward));
            }
        }
    }

    private TimecycleRoom Modifiers(in GtaRoom room, float weight)
    {
        TimecycleModifier? primary = timecycle.Modifiers.GetValueOrDefault(room.Primary);
        return new(primary, primary is null ? null : timecycle.Modifiers.GetValueOrDefault(room.Secondary), Math.Clamp(room.Blend, 0, 1), weight);
    }

    /// <summary>The share of the view an opening takes, its corners in the view's axes (right, up, along): cut to the view, then its area on the screen.</summary>
    internal static float Share(ReadOnlySpan<Vector3> corners, Vector2 tangent)
    {
        const float Near = 0.05f;
        Span<Vector3> from = stackalloc Vector3[12], to = stackalloc Vector3[12];
        corners.CopyTo(from);
        int count = corners.Length;
        for (int plane = 0; plane < 5 && count > 0; plane++)
        {
            int next = 0;
            for (int i = 0; i < count; i++)
            {
                Vector3 a = from[i], b = from[(i + 1) % count];
                float da = Inside(a, plane), db = Inside(b, plane);
                if (da >= 0)
                    to[next++] = a;
                if (da >= 0 != db >= 0)
                    to[next++] = Vector3.Lerp(a, b, da / (da - db));
            }
            to[..next].CopyTo(from);
            count = next;
        }
        float area = 0;
        for (int i = 0; i < count; i++)
        {
            Vector2 a = Screen(from[i]), b = Screen(from[(i + 1) % count]);
            area += a.X * b.Y - a.Y * b.X;
        }
        // The screen is 2 by 2 there.
        return Math.Clamp(MathF.Abs(area) / 2 / 4, 0, 1);

        float Inside(Vector3 p, int plane) => plane switch
        {
            0 => p.Z - Near,
            1 => p.Z * tangent.X - p.X,
            2 => p.Z * tangent.X + p.X,
            3 => p.Z * tangent.Y - p.Y,
            _ => p.Z * tangent.Y + p.Y,
        };

        Vector2 Screen(Vector3 p) => new Vector2(p.X, p.Y) / (MathF.Max(p.Z, Near) * tangent);
    }
}
