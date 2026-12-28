using System.Numerics;
using RedFury.Pso;

namespace HikariHopper.Games.Rdr2.Rendering;

/// <summary>A box's cells, as its texture holds them, four bytes each: sRGB, or already the floats the GPU takes.</summary>
internal readonly record struct Rdr2AmbientCells(int X, int Y, int Z, bool Floats, ReadOnlyMemory<byte> Data);

/// <summary>
/// One of the game's ambient boxes (its amv_zone_ files' lists): how open a room, a porch or a street between houses is to
/// each side, cell by cell, where the ground's volumes at 4 m steps say too little.
/// </summary>
/// <param name="Zone">The zone its cells are in, and <paramref name="Cells"/> their textures' name there, less its end.</param>
/// <param name="Rotation">Its axes in the world, one a row.</param>
/// <param name="Half">Half its size, along its own axes.</param>
/// <param name="Inner">Where it starts fading out, as a share of its half size; and <paramref name="Outer"/>, where it's gone.</param>
/// <param name="Offset">How far off the surface its second sample is taken, in cells.</param>
/// <param name="Planes">What cuts it: each plane in the world, times how fast the box comes in past it.</param>
/// <param name="Upper">Whether it goes over those that aren't, whatever their order.</param>
/// <param name="Inside">Whether it lights what's inside interiors, and <paramref name="Outside"/> the rest.</param>
internal sealed record Rdr2AmbientBox(int Zone, string Cells, Vector3 Position, Matrix4x4 Rotation, Vector3 Half, Vector3 Inner, Vector3 Outer,
    float Power, float Offset, (int X, int Y, int Z) Size, IReadOnlyList<Vector4> Planes, bool Upper, int Order, bool Inside, bool Outside)
{
    /// <summary>How much of it a place has: one inside, less as it fades out, nought past that or past its planes.</summary>
    internal float Held(Vector3 place)
    {
        Vector3 at = Vector3.Abs(Vector3.Transform(place - Position, Matrix4x4.Transpose(Rotation)) / Half);
        Vector3 left = (Outer - at) / Vector3.Max(Outer - Inner, new(1e-4f));
        return Planes.Any(plane => Vector4.Dot(plane, new(place, 1)) < 0) ? 0 : Math.Clamp(MathF.Min(left.X, MathF.Min(left.Y, left.Z)), 0, 1);
    }

    // The fields' names' hashes.
    private const uint List = 0xF9E74101, Enabled = 0x5B12990F, Placed = 0x01166164, Turned = 0x77DD4010, Scale = 0x50032CDC, FadeFrom = 0x9AD8489E,
        FadeTo = 0x8209FBE6, SampleOffset = 0x9AE0CFEF, FadePower = 0x631936CD, CountX = 0x4F39D6A7, CountY = 0x3CF83224, CountZ = 0xEFF99828,
        Layer = 0xB5317599, Place = 0x458F864B, Natural = 0xFFE1A346, OnDoor = 0x403A9A9E, Interior = 0x216993EA, Exterior = 0x3E5ADF3C,
        InVehicle = 0x1AE1333E, Name = 0x5A7CA146, WithMap = 0x2A8520D8;

    private static readonly uint[] Plane = [0xB7C257ED, 0xC554F312, 0x1FF0A850, 0x3794D798], PlaneBlend = [0x01969CF3, 0x106C3A9E, 0x1F1157E8, 0x2E1FF605];

    /// <summary>
    /// The boxes a zone's list has that are always there: not a door's, a vehicle's or one that comes with a map of its
    /// own, nor those of a room's lamps.
    /// </summary>
    internal static IEnumerable<Rdr2AmbientBox> Read(int zone, PsoNode root)
    {
        if (root.Find(List)?.Value is not PsoArray list)
            yield break;
        foreach (PsoNode box in list.OfType<PsoNode>())
        {
            bool Is(uint field) => box.Find(field)?.Value is true;
            double Number(uint field) => Convert.ToDouble(box.Find(field)?.Value ?? 0, System.Globalization.CultureInfo.InvariantCulture);
            Vector3 Three(uint field) => box.Find(field)?.Value switch { Vector4 v => new(v.X, v.Y, v.Z), Vector3 v => v, _ => default };
            if (!Is(Enabled) || !Is(Natural) || Is(OnDoor) || Is(InVehicle) || Number(WithMap) != 0)
                continue;
            Vector3 half = Three(Scale), degrees = Three(Turned) * (MathF.PI / 180);
            (int X, int Y, int Z) size = ((int)Number(CountX), (int)Number(CountY), (int)Number(CountZ));
            if (MathF.Min(half.X, MathF.Min(half.Y, half.Z)) <= 0 || size.X < 1 || size.Y < 1 || size.Z < 1)
                continue;
            var planes = new List<Vector4>();
            for (int i = 0; i < Plane.Length; i++)
                // One that isn't used is nought or has no direction, or was never written.
                if (box.Find(Plane[i])?.Value is Vector4 plane && new Vector3(plane.X, plane.Y, plane.Z).Length() is > .5f and < 1.5f)
                    planes.Add(plane * (Number(PlaneBlend[i]) is var blend and not 0 ? (float)blend : 1));
            ulong name = box.Find(Name)?.Value switch { ulong u => u, long s => unchecked((ulong)s), _ => 0 };
            yield return new Rdr2AmbientBox(zone, name.ToString(System.Globalization.CultureInfo.InvariantCulture), Three(Placed),
                // Turned clockwise, seen from above, as headings go.
                Matrix4x4.Transpose(Matrix4x4.CreateRotationX(degrees.Z) * Matrix4x4.CreateRotationY(degrees.Y) * Matrix4x4.CreateRotationZ(degrees.X)),
                half, Three(FadeFrom), Three(FadeTo), MathF.Max((float)Number(FadePower), .01f), .70710677f * (1 - (float)Number(SampleOffset)),
                size, planes, Number(Layer) != 0, (int)Number(Place), Is(Interior), Is(Exterior));
        }
    }
}
