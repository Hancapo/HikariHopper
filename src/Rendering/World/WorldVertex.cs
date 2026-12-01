using System.Numerics;
using System.Runtime.InteropServices;

namespace HikariHopper.Rendering.World;

/// <summary>
/// A surface vertex as the world keeps it on the GPU: <see cref="SurfaceVertex"/>, its normal in sixteen bits a component
/// and its tangent in eight, as the shaders read them unchanged (as floats from -1 to 1). 56 bytes instead of 72: the
/// vertices were nine tenths of the world's buffers, over 750 MB of GTA V's city.
/// </summary>
[StructLayout(LayoutKind.Sequential, Pack = 4)]
internal readonly struct WorldVertex
{
    public const int Size = 56;

    private readonly Vector3 position;
    private readonly short normalX, normalY, normalZ, normalW;
    private readonly sbyte tangentX, tangentY, tangentZ, tangentW;
    private readonly Vector2 uv0, uv1;
    private readonly uint colour0, colour1;
    private readonly Vector2 uv2;

    public WorldVertex(in SurfaceVertex vertex, Vector3 offset)
    {
        position = vertex.Position + offset;
        Vector3 normal = Unit(vertex.Normal);
        (normalX, normalY, normalZ, normalW) = (Short(normal.X), Short(normal.Y), Short(normal.Z), 0);
        Vector3 tangent = Unit(new Vector3(vertex.Tangent.X, vertex.Tangent.Y, vertex.Tangent.Z));
        (tangentX, tangentY, tangentZ) = (Byte(tangent.X), Byte(tangent.Y), Byte(tangent.Z));
        // The binormal's handedness, which is all W says.
        tangentW = vertex.Tangent.W < 0 ? (sbyte)-127 : (sbyte)127;
        (uv0, uv1, colour0, colour1, uv2) = (vertex.Uv0, vertex.Uv1, vertex.Colour0, vertex.Colour1, vertex.Uv2);
    }

    public Vector3 Position => position;

    public Vector3 Normal => new(normalX / 32767f, normalY / 32767f, normalZ / 32767f);

    public Vector4 Tangent => new(tangentX / 127f, tangentY / 127f, tangentZ / 127f, tangentW / 127f);

    // Unit length where it has one: a zero vector (a vertex without a normal or tangent) stays zero.
    private static Vector3 Unit(Vector3 value)
    {
        float length = value.Length();
        return length > 1e-6f && float.IsFinite(length) ? value / length : Vector3.Zero;
    }

    private static short Short(float value) => (short)MathF.Round(Math.Clamp(value, -1, 1) * 32767);

    private static sbyte Byte(float value) => (sbyte)MathF.Round(Math.Clamp(value, -1, 1) * 127);

    /// <summary>The layout the world's pipelines read it with, at each location the surface shaders take.</summary>
    public static Gpu.VertexBufferLayout Layout(params int[] locations) => new()
    {
        ArrayStride = Size,
        Attributes = [.. locations.Select(location => location switch
        {
            0 => new Gpu.VertexAttribute { ShaderLocation = 0, Offset = 0, Format = Gpu.VertexFormat.Float32x3 },
            1 => new Gpu.VertexAttribute { ShaderLocation = 1, Offset = 12, Format = Gpu.VertexFormat.Snorm16x4 },
            2 => new Gpu.VertexAttribute { ShaderLocation = 2, Offset = 20, Format = Gpu.VertexFormat.Snorm8x4 },
            3 => new Gpu.VertexAttribute { ShaderLocation = 3, Offset = 24, Format = Gpu.VertexFormat.Float32x2 },
            4 => new Gpu.VertexAttribute { ShaderLocation = 4, Offset = 32, Format = Gpu.VertexFormat.Float32x2 },
            5 => new Gpu.VertexAttribute { ShaderLocation = 5, Offset = 40, Format = Gpu.VertexFormat.Unorm8x4 },
            6 => new Gpu.VertexAttribute { ShaderLocation = 6, Offset = 44, Format = Gpu.VertexFormat.Unorm8x4 },
            7 => new Gpu.VertexAttribute { ShaderLocation = 7, Offset = 48, Format = Gpu.VertexFormat.Float32x2 },
            _ => throw new ArgumentOutOfRangeException(nameof(locations)),
        })],
    };

    /// <summary>Every location a surface shader takes.</summary>
    public static Gpu.VertexBufferLayout Layout() => Layout(0, 1, 2, 3, 4, 5, 6, 7);
}
