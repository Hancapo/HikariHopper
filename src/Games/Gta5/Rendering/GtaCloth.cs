using System.Numerics;
using CommonFury.Assets;
using CommonFury.Vertices;
using FiveFury.Drawables;
using FiveFury.Yft;
using HikariHopper.Rendering;
using HikariHopper.Rendering.Cloth;

namespace HikariHopper.Games.Gta5.Rendering;

/// <summary>
/// The cloth GTA V's fragments carry (flags, awnings, canvas, windsocks, strip curtains) as the viewers move it
/// (<see cref="ClothSheet"/>), found among a scene's geometries as they're built: the most detailed level's cloth has a
/// particle for each vertex of one of its drawable's geometries, those pinned first. The other levels' follow that one's,
/// so a cloth hangs the same whichever is drawn.
/// </summary>
internal sealed class GtaCloth(IReadOnlyList<SceneModel> models, SceneGeometry built)
{
    // How far a cloth's particles are from the vertices they move, at most: a few of the game's are 3 mm out.
    private const float Apart = .01f;

    // The weight a point has, in the file's own measure, of what no breeze moves until it's hit: cargo nets and wire
    // fences, where a parasol's canvas has a tenth of it.
    private const float Heavy = .0045f;

    private int cloth = -1, material;

    /// <summary>The scene's cloth, once its geometry has been added; none for most models.</summary>
    public ClothSheet? Sheet { get; private set; }

    /// <summary>
    /// Takes a geometry just built, whose vertices are the scene's from <paramref name="baseVertex"/> on, when it's the
    /// cloth or another level of it; whether it is. The levels come most detailed first.
    /// </summary>
    public bool Add(DrawableGeometry geometry, in Matrix4x4 transform, Vector3 origin, int model, int lod, int materialIndex, int baseVertex)
    {
        if (models[model].Cloth is not { } source)
            return false;
        int count = geometry.Vertices.Count;
        if (Sheet is null)
        {
            if (Read(source, geometry, transform, origin, baseVertex) is not { } read)
                return false;
            (Sheet, cloth, material) = (read, model, materialIndex);
            return true;
        }
        // Another level's, of the same material and lying on it.
        return cloth == model && lod > 0 && materialIndex == material
            && Sheet.FollowNearest(baseVertex, Vertices(baseVertex, count), Math.Max(.05f, Size(Sheet.Rest) * .04f));
    }

    private SurfaceVertex[] Vertices(int first, int count)
    {
        var vertices = new SurfaceVertex[count];
        for (int i = 0; i < count; i++)
            vertices[i] = built[first + i];
        return vertices;
    }

    private static float Size(Vector3[] points) =>
        Vector3.Distance(points.Aggregate(Vector3.Min), points.Aggregate(Vector3.Max));

    private ClothSheet? Read(EnvironmentCloth source, DrawableGeometry geometry, in Matrix4x4 transform, Vector3 origin, int baseVertex)
    {
        if (source.Controller is not { } controller || controller.Lods[0] is not { } simulated || controller.Bridge?.Levels[0] is not { } bridge)
            return null;
        int count = geometry.Vertices.Count, particles = simulated.Vertices.Count;
        if (particles == 0 || bridge.DisplayMap.Count < count)
            return null;
        var rest = new Vector3[particles];
        for (int i = 0; i < particles; i++)
        {
            Vector4 at = simulated.Vertices[i];
            rest[i] = Vector3.Transform(new Vector3(at.X, at.Y, at.Z), transform) - origin;
        }
        SurfaceVertex[] vertices = Vertices(baseVertex, count);
        var particle = new int[count];
        for (int i = 0; i < count; i++)
        {
            particle[i] = bridge.DisplayMap[i];
            if (particle[i] >= particles || Vector3.Distance(vertices[i].Position, rest[particle[i]]) > Apart)
                return null;
        }
        ReadOnlySpan<ushort> indices = geometry.Indices.Indices;
        int start = (int)Math.Min(geometry.IndexBufferOffset, (uint)indices.Length);
        int corners = Math.Min(geometry.IndexCount > 0 ? geometry.IndexCount : indices.Length, indices.Length - start) / 3 * 3;
        var triangles = new int[corners];
        for (int i = 0; i < corners; i++)
            triangles[i] = indices[start + i] < count ? particle[indices[start + i]] : 0;
        ClothTuningFlags flags = source.Tuning?.Flags ?? ClothTuningFlags.None;
        // The game leaves what waits to be hit as it is until then: a parasol's top would look cut out of wood, so it flutters.
        bool waits = (flags & ClothTuningFlags.ActivateOnHit) != 0 || source.Behavior is { ActivateOnHit: true };
        bool heavy = bridge.VertexWeights.DefaultIfEmpty().Max() >= Heavy;
        var sheet = new ClothSheet(rest, simulated.ResourcePinVertexCount, simulated.Constraints.Concat(simulated.CustomConstraints).Where(Holds).Select(Edge), triangles,
            new ClothTraits(simulated.ClothWeight, source.Tuning?.ExtraForce ?? default,
                Rises: (flags & ClothTuningFlags.FlipGravity) != 0,
                Sheltered: (flags & ClothTuningFlags.IsInInterior) != 0 || (source.Flags & EnvironmentClothFlags.InInterior) != 0,
                Tube: simulated.CustomConstraints.Count > 0,
                Light: waits && !heavy,
                Still: waits && heavy),
            bridge.InflationScales.Count == particles ? [.. bridge.InflationScales] : null);
        sheet.Follow(baseVertex, vertices, particle);
        return sheet;
    }

    // The rows that only fill their list up to a multiple join the first particle to itself.
    private static bool Holds(ClothConstraint row) => row.Vertex0 != row.Vertex1;

    // A cloth's weight word is the first end's share of what sets the edge right: nought when that end is pinned.
    private static ClothEdge Edge(ClothConstraint row) => new(row.Vertex0, row.Vertex1, MathF.Sqrt(Math.Max(0, row.SquaredRestLength)),
        BitConverter.UInt32BitsToSingle(row.WeightWord) is >= 0 and <= 1 and var share ? share : .5f, Math.Clamp(row.CompressionWeight, 0, 1));
}
