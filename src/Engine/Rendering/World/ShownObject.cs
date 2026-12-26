using System.Numerics;

namespace HikariHopper.Rendering.World;

/// <summary>An object of the user's maps the world draws: its placement, where it stands, and how far it's seen from (its placement's own distance when null).</summary>
internal readonly record struct ShownObject(WorldLodNode Node, Matrix4x4 At, float? Distance = null);

/// <summary>What a map says of how one of its objects looks: how much of the place's light it takes, of 255, what it's seen in, by its flags, and the row of its model's colours it takes.</summary>
internal readonly record struct ObjectLook(byte Natural, byte Artificial, uint Flags, uint Tint);
