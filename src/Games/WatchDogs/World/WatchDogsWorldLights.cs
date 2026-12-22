using System.Numerics;
using System.Runtime.InteropServices;
using DogsFury.Hashing;
using DogsFury.Worlds;
using HikariHopper.Rendering.World;

namespace HikariHopper.Games.WatchDogs;

internal sealed class WatchDogsWorldLights
{
    // A cell and its neighbours cover the draw distance even at a cell boundary.
    private const int CellSize = 128;
    internal const uint CitySwitch = 32; // WatchDogs/common.wgsl
    internal const string HaloTexture = @"graphics\_textures\lights\lens_flare_02_d.xbt";
    private static readonly uint HaloHash = FileHash.Compute(HaloTexture);
    private readonly Dictionary<(int X, int Y), List<LocalLight>> cells = [];
    private readonly List<Vector4> halos = [];

    internal ReadOnlySpan<Vector4> Halos => CollectionsMarshal.AsSpan(halos);

    internal static (int X, int Y) Cell(Vector3 point) =>
        ((int)MathF.Floor(point.X / CellSize), (int)MathF.Floor(point.Y / CellSize));

    internal IReadOnlyList<LocalLight> Near((int X, int Y) cell)
    {
        var result = new List<LocalLight>();
        for (int y = -1; y <= 1; y++)
            for (int x = -1; x <= 1; x++)
                if (cells.TryGetValue((cell.X + x, cell.Y + y), out var group))
                    result.AddRange(group);
        return result;
    }

    internal void Add(BatchFile batch)
    {
        // A damaged processor need not hide the other lights or the batch's meshes.
        try
        {
            foreach (var light in batch.ReadLights())
            {
                // Type 4 has no cone. Approximate it with a point source.
                bool spot = light.Type == 3;
                Add(new LocalLight(spot ? LocalLightType.Spot : LocalLightType.Point, light.Position, light.Colour,
                    light.Intensity, light.Radius, light.Direction, spot ? MathF.Cos(light.InnerAngle * .5f) : 1,
                    spot ? MathF.Cos(light.OuterAngle * .5f) : 0)
                {
                    Flags = light.CitySwitch ? CitySwitch : 0,
                    FadeDistance = CellSize,
                });
            }
        }
        catch (InvalidDataException) { }
        try
        {
            foreach (var effect in batch.ReadLightEffects())
            {
                if (effect.Texture != HaloHash || effect.Size.X <= 0 || effect.Size.Y <= 0 || effect.Intensity <= 0)
                    continue;
                halos.Add(new(effect.Position, effect.FadeDistance));
                halos.Add(new(effect.Direction, MathF.Cos(float.DegreesToRadians(effect.FadeAngle))));
                halos.Add(new(effect.Colour, effect.Intensity));
                halos.Add(new(effect.Size, effect.FadeLength, effect.CitySwitch ? 1 : 0));
            }
        }
        catch (InvalidDataException) { }
    }

    private void Add(LocalLight light)
    {
        var cell = Cell(light.Position);
        if (!cells.TryGetValue(cell, out var group))
            cells.Add(cell, group = []);
        group.Add(light);
    }

    internal void Write(BinaryWriter writer)
    {
        void Vector(Vector3 v)
        {
            writer.Write(v.X);
            writer.Write(v.Y);
            writer.Write(v.Z);
        }
        writer.Write(cells.Values.Sum(group => group.Count));
        foreach (var group in cells.Values)
        foreach (var light in group)
        {
            writer.Write((byte)light.Type);
            Vector(light.Position);
            Vector(light.Direction);
            Vector(light.Colour);
            writer.Write(light.Intensity);
            writer.Write(light.Radius);
            writer.Write(light.InnerCos);
            writer.Write(light.OuterCos);
            writer.Write(light.Flags);
        }
        writer.Write(halos.Count / 4);
        foreach (var v in halos)
        {
            writer.Write(v.X);
            writer.Write(v.Y);
            writer.Write(v.Z);
            writer.Write(v.W);
        }
    }

    internal static WatchDogsWorldLights Read(BinaryReader reader)
    {
        Vector3 Vector() => new(reader.ReadSingle(), reader.ReadSingle(), reader.ReadSingle());
        int Count(int bytes)
        {
            int count = reader.ReadInt32();
            if (count < 0 || count > (reader.BaseStream.Length - reader.BaseStream.Position) / bytes)
                throw new InvalidDataException("Invalid world light count.");
            return count;
        }
        var lights = new WatchDogsWorldLights();
        int count = Count(sizeof(byte) + 13 * sizeof(float) + sizeof(uint));
        for (int i = 0; i < count; i++)
        {
            var type = (LocalLightType)reader.ReadByte();
            var position = Vector();
            var direction = Vector();
            lights.Add(new LocalLight(type, position, Vector(), reader.ReadSingle(), reader.ReadSingle(),
                direction, reader.ReadSingle(), reader.ReadSingle()) { Flags = reader.ReadUInt32(), FadeDistance = CellSize });
        }
        int halos = Count(16 * sizeof(float));
        for (int i = 0; i < halos; i++)
            for (int j = 0; j < 4; j++)
                lights.halos.Add(new(Vector(), reader.ReadSingle()));
        return lights;
    }
}
