using System.Numerics;
using CommonFury.Numerics;
using HikariHopper.Textures;
using HikariHopper.Rendering.World;

namespace HikariHopper.Rendering;

/// <summary>A run of a scene's indices drawn with one material: one geometry of a drawable's model, at one LOD.</summary>
/// <param name="Center">The middle of its triangles, relative to the scene's origin: blended parts are drawn far to near.</param>
/// <param name="Model">The scene model (<see cref="DrawableScene.Models"/>) it belongs to.</param>
/// <param name="Lod">Its level of detail: 0 high, 1 medium, 2 low, 3 very low.</param>
/// <param name="Group">The drawable model it is a geometry of: the bone it is bound to, or "" when its drawable has one.</param>
/// <param name="Primary">Whether it is at its drawable's most detailed level and not only drawn damaged: what is shown at first.</param>
/// <param name="VertexCount">Its geometry's vertices.</param>
/// <param name="EdgeCount">Its triangles' distinct edges.</param>
/// <param name="Passes">
/// The passes it is drawn in. A game can draw a model only into some: GTA V's tree shadow proxies, say, only into the
/// shadow, as their render mask says. A format without render masks (RDR2's) is drawn into every pass.
/// </param>
/// <param name="TwoSided">Whether it's seen from behind as well, whatever its material says: a cloth, one layer thick.</param>
internal readonly record struct SurfacePart(int Material, uint FirstIndex, uint IndexCount, int BaseVertex, Vector3 Center,
    int Model = 0, int Lod = 0, string Group = "", bool Primary = true, int VertexCount = 0, int EdgeCount = 0,
    ScenePasses Passes = ScenePasses.Every, bool TwoSided = false)
{
    public int TriangleCount => (int)(IndexCount / 3);

    /// <summary>Whether it is drawn in the main view.</summary>
    public bool Shown => (Passes & ScenePasses.Main) != 0;

    /// <summary>Whether it casts into the sun's shadow.</summary>
    public bool Casts => (Passes & ScenePasses.Shadow) != 0;

    /// <summary>Whether it is drawn into the reflection map.</summary>
    public bool Reflected => (Passes & ScenePasses.Reflection) != 0;
}

/// <summary>Which state of a fragment a model is drawn in: always, only intact, or only damaged.</summary>
internal enum ModelVariant
{
    Always,
    Intact,
    Damaged,
}

/// <summary>
/// A game's models made ready for the viewport, whichever game they are from: every level of detail's triangles in one
/// vertex and index buffer, relative to the middle of the most detailed levels' box, with a material for each geometry;
/// the parts say which model, level and drawable model they are, so any of them can be shown. What couldn't be shown as
/// the game shows it is in <see cref="Diagnostics"/>. What the 3D viewer can change in it, and write, is the game's to
/// give: <see cref="Editing"/> and <see cref="Saving"/>.
/// </summary>
internal sealed class DrawableScene
{
    public required Aabb3 Box { get; init; }
    public required Vector3 Origin { get; init; }
    public required SurfaceVertex[] Vertices { get; init; }
    public required uint[] Indices { get; init; }
    public required IReadOnlyList<SurfacePart> Parts { get; init; }

    private readonly SceneMaterial[] materials = [];

    public required IReadOnlyList<SceneMaterial> Materials { get => materials; init => materials = [.. value]; }

    /// <summary>Puts <paramref name="material"/> in place of material <paramref name="index"/>: one made again by <see cref="Editing"/>.</summary>
    internal void Replace(int index, SceneMaterial material) => materials[index] = material;

    /// <summary>What the 3D viewer can change in the scene; none when its game gives nothing to change.</summary>
    public SceneEditing? Editing { get; set; }

    /// <summary>How the file the scene was read from is written again as changed; none when its game can't write it.</summary>
    public SceneSaving? Saving { get; set; }

    /// <summary>The textures the drawables carry in their own dictionaries, each name once; none for a world's.</summary>
    public TextureSet? EmbeddedTextures { get; init; }

    /// <summary>
    /// The textures a material names, by what each is for ("Diffuse"), whether the drawables carry them or not; none for
    /// a game whose materials don't say.
    /// </summary>
    public Func<int, IEnumerable<(string Role, string Name)>>? TexturesNamed { get; init; }

    /// <summary>
    /// What a material's parameter is for, from its name: "BumpTex", "BumpSampler" and "bump_texture" are all "Bump".
    /// </summary>
    internal static string RoleOf(string parameter)
    {
        string role = parameter;
        foreach (string ending in (string[])["Sampler", "Texture", "Tex", "Map"])
            if (role.Length > ending.Length && role.EndsWith(ending, StringComparison.OrdinalIgnoreCase))
                role = role[..^ending.Length];
        role = role.Trim('_').Replace('_', ' ');
        return role.Length == 0 ? parameter : char.ToUpperInvariant(role[0]) + role[1..];
    }

    /// <summary>The lights the drawables carry (GTA V's), in their own coordinates: what lights them in the viewer.</summary>
    public IReadOnlyList<HikariHopper.Rendering.World.WorldLightDefinition> Lights { get; init; } = [];

    /// <summary>Each of <see cref="Lights"/>' corona values, in their order.</summary>
    public IReadOnlyList<DrawableLightCorona> LightCoronas { get; init; } = [];

    /// <summary>The game's rules on <see cref="Lights"/> (GTA V's); none for lights shown as their definitions say.</summary>
    public World.DrawableLightRules? LightRules { get; init; }

    /// <summary>The cloth its models carry, which hangs from them and moves in the wind; none for most.</summary>
    public Cloth.ClothSheet? Cloth { get; init; }

    /// <summary>What of it follows its model's bones, worked out once a clip is to move them; none for one without bones, or a world's.</summary>
    public Lazy<Animation.SceneRig?>? Rig { get; init; }

    /// <summary>What the models carry, as their files have it, for an object of a game's maps.</summary>
    public World.ObjectFacts Facts { get; set; }

    /// <summary>What can be drawn over the drawables: their skeletons, bounds and lights.</summary>
    public DrawableOverlays Overlays { get; init; } = DrawableOverlays.None;

    /// <summary>The drawables placed, by name and group, as <see cref="SurfacePart.Model"/> counts them.</summary>
    public IReadOnlyList<(string Name, string? Group)> Models { get; init; } = [];

    /// <summary>Whether each model is drawn always, or only with the fragment intact or damaged.</summary>
    public IReadOnlyList<ModelVariant> Variants { get; init; } = [];

    /// <summary>Whether the scene is a fragment with a damaged state to show.</summary>
    public bool HasDamaged => Variants.Contains(ModelVariant.Damaged);

    /// <summary>What isn't shown as the game shows it: textures not found, shaders not rebuilt yet, skinned models.</summary>
    public IReadOnlyList<string> Diagnostics { get; init; } = [];

    /// <summary>The most detailed levels' triangles, what is shown at first.</summary>
    public int TriangleCount => Parts.Where(part => part.Primary).Sum(part => part.TriangleCount);

    /// <summary>The most detailed levels' vertices.</summary>
    public int VertexCount => Parts.Where(part => part.Primary).Sum(part => part.VertexCount);

    /// <summary>The most detailed levels' distinct edges, a shared edge once, as modelling tools count them.</summary>
    public int EdgeCount => Parts.Where(part => part.Primary).Sum(part => part.EdgeCount);

    /// <summary>
    /// A geometry's triangles' distinct edges; a geometry has vertices of its own, so none is shared with another.
    /// Counted by sorting them rather than in a hash set, where an edge's two corners, packed in a long, would hash to
    /// little more than their difference and collide by the thousand.
    /// </summary>
    internal static int CountEdges(List<uint> indices, int first, int count) =>
        CountEdges(System.Runtime.InteropServices.CollectionsMarshal.AsSpan(indices).Slice(first, count));

    internal static int CountEdges(ReadOnlySpan<uint> corners)
    {
        // Sorted in a buffer lent for it: a model's parts would otherwise allocate one each.
        ulong[] lent = System.Buffers.ArrayPool<ulong>.Shared.Rent(Math.Max(1, corners.Length / 3 * 3));
        try
        {
            return Count(corners, lent);
        }
        finally
        {
            System.Buffers.ArrayPool<ulong>.Shared.Return(lent);
        }
    }

    private static int Count(ReadOnlySpan<uint> corners, ulong[] edges)
    {
        int n = 0;
        for (int i = 0; i + 2 < corners.Length; i += 3)
        {
            uint a = corners[i], b = corners[i + 1], c = corners[i + 2];
            edges[n++] = Edge(a, b);
            edges[n++] = Edge(b, c);
            edges[n++] = Edge(c, a);
        }
        Span<ulong> sorted = edges.AsSpan(0, n);
        sorted.Sort();
        int distinct = 0;
        for (int i = 0; i < sorted.Length; i++)
            if (i == 0 || sorted[i] != sorted[i - 1])
                distinct++;
        return distinct;

        static ulong Edge(uint a, uint b) => a < b ? (ulong)a << 32 | b : (ulong)b << 32 | a;
    }
}
