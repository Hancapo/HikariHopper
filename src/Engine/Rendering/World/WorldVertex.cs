using System.Numerics;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Runtime.Intrinsics;

namespace HikariHopper.Rendering.World;

/// <summary>
/// A surface vertex as the world keeps it on the GPU: <see cref="SurfaceVertex"/>, its normal and tangent in half floats,
/// as the shaders read them unchanged. Not normalised or clamped: a distant tree's billboard (trees_lod2) carries its
/// corner and size in its tangent. 60 bytes instead of 72: the vertices were nine tenths of the world's buffers, over
/// 750 MB of GTA V's city.
/// </summary>
[StructLayout(LayoutKind.Sequential, Pack = 4)]
internal readonly struct WorldVertex : Animation.IMovingVertex<WorldVertex>
{
    public const int Size = 60;

    private readonly Vector3 position;
    private readonly Half normalX, normalY, normalZ, normalW;
    private readonly Half tangentX, tangentY, tangentZ, tangentW;
    private readonly Vector2 uv0, uv1;
    private readonly uint colour0, colour1;
    private readonly Vector2 uv2;

    public WorldVertex(in SurfaceVertex vertex, Vector3 offset)
    {
        position = vertex.Position + offset;
        (normalX, normalY, normalZ, normalW) = ((Half)vertex.Normal.X, (Half)vertex.Normal.Y, (Half)vertex.Normal.Z, Half.Zero);
        (tangentX, tangentY, tangentZ, tangentW) = ((Half)vertex.Tangent.X, (Half)vertex.Tangent.Y, (Half)vertex.Tangent.Z, (Half)vertex.Tangent.W);
        (uv0, uv1, colour0, colour1, uv2) = (vertex.Uv0, vertex.Uv1, vertex.Colour0, vertex.Colour1, vertex.Uv2);
    }

    private WorldVertex(in WorldVertex vertex, Vector3 position, Vector3 normal, Vector3 tangent)
    {
        this = vertex;
        this.position = position;
        (normalX, normalY, normalZ) = ((Half)normal.X, (Half)normal.Y, (Half)normal.Z);
        (tangentX, tangentY, tangentZ) = ((Half)tangent.X, (Half)tangent.Y, (Half)tangent.Z);
    }

    private WorldVertex(in WorldVertex vertex, Vector3 position, Vector128<ushort> normalAndTangent)
    {
        this = vertex;
        this.position = position;
        normalAndTangent.StoreUnsafe(ref Unsafe.As<Half, ushort>(ref normalX));
    }

    private WorldVertex(in WorldVertex vertex, Vector2 uv0)
    {
        this = vertex;
        this.uv0 = uv0;
    }

    // An animated model's are all placed again each time it's posed, so their half floats are read and written four at once:
    // one at a time, as Half converts, took most of it.
    public WorldVertex Placed(in WorldVertex rest, in Matrix4x4 by)
    {
        (Vector4 x, Vector4 y, Vector4 z) = (by.X, by.Y, by.Z);
        Vector4 at = x * rest.position.X + y * rest.position.Y + z * rest.position.Z + by.W;
        Vector128<ushort> halves = Vector128.LoadUnsafe(in Unsafe.As<Half, ushort>(ref Unsafe.AsRef(in rest.normalX)));
        Vector4 normal = Floats(Vector128.WidenLower(halves)), tangent = Floats(Vector128.WidenUpper(halves));
        normal = x * normal.X + y * normal.Y + z * normal.Z;
        tangent = (x * tangent.X + y * tangent.Y + z * tangent.Z) with { W = tangent.W };
        return new(this, at.AsVector3(), Vector128.Narrow(Halves(normal), Halves(tangent)));
    }

    // A half float's bits are a float's thirteen places down, but for where their exponents begin: 2 to the 112th apart.
    private const float HalfScale = 5.192296858534828e33f;

    private static Vector4 Floats(Vector128<uint> halves)
    {
        Vector128<uint> size = ((halves & Vector128.Create(0x7fffu)) << 13), sign = (halves & Vector128.Create(0x8000u)) << 16;
        return ((size.AsSingle() * HalfScale).AsUInt32() | sign).AsSingle().AsVector4();
    }

    // To the nearest.
    private static Vector128<uint> Halves(Vector4 floats)
    {
        Vector128<uint> bits = floats.AsVector128().AsUInt32(), sign = bits & Vector128.Create(0x80000000u);
        Vector128<uint> size = ((bits ^ sign).AsSingle() * (1 / HalfScale)).AsUInt32();
        return (size + Vector128.Create(0x1000u)) >> 13 | sign >> 16;
    }

    public WorldVertex Shifted(in WorldVertex rest, in Animation.TextureShift shift) => new(this, shift.Of(rest.uv0));

    public Vector2 Uv0 => uv0;

    /// <summary>The vertex elsewhere, facing another way, the rest of it as it is.</summary>
    public WorldVertex Moved(Vector3 position, Vector3 normal, Vector3 tangent) => new(this, position, normal, tangent);

    public Vector3 Position => position;

    public Vector3 Normal => new((float)normalX, (float)normalY, (float)normalZ);

    public Vector4 Tangent => new((float)tangentX, (float)tangentY, (float)tangentZ, (float)tangentW);

    /// <summary>The layout the world's pipelines read it with, at each location the surface shaders take.</summary>
    public static Gpu.VertexBufferLayout Layout(params int[] locations) => new()
    {
        ArrayStride = Size,
        Attributes = [.. locations.Select(location => location switch
        {
            0 => new Gpu.VertexAttribute { ShaderLocation = 0, Offset = 0, Format = Gpu.VertexFormat.Float32x3 },
            1 => new Gpu.VertexAttribute { ShaderLocation = 1, Offset = 12, Format = Gpu.VertexFormat.Float16x4 },
            2 => new Gpu.VertexAttribute { ShaderLocation = 2, Offset = 20, Format = Gpu.VertexFormat.Float16x4 },
            3 => new Gpu.VertexAttribute { ShaderLocation = 3, Offset = 28, Format = Gpu.VertexFormat.Float32x2 },
            4 => new Gpu.VertexAttribute { ShaderLocation = 4, Offset = 36, Format = Gpu.VertexFormat.Float32x2 },
            5 => new Gpu.VertexAttribute { ShaderLocation = 5, Offset = 44, Format = Gpu.VertexFormat.Unorm8x4 },
            6 => new Gpu.VertexAttribute { ShaderLocation = 6, Offset = 48, Format = Gpu.VertexFormat.Unorm8x4 },
            7 => new Gpu.VertexAttribute { ShaderLocation = 7, Offset = 52, Format = Gpu.VertexFormat.Float32x2 },
            _ => throw new ArgumentOutOfRangeException(nameof(locations)),
        })],
    };

    /// <summary>Every location a surface shader takes.</summary>
    public static Gpu.VertexBufferLayout Layout() => Layout(0, 1, 2, 3, 4, 5, 6, 7);
}
