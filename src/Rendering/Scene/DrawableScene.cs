using System.Numerics;
using CommonFury.Assets;
using CommonFury.Numerics;
using CommonFury.Textures;
using CommonFury.Vertices;
using FiveFury.Drawables;
using FiveFury.Textures;
using HikariHopper.Textures;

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
/// The passes its drawable model is drawn in (its render mask): the main view, the sun's shadow and the rest. The game
/// draws a model only into the passes its mask names: a tree's shadow proxy, say, only into the shadow. A format without
/// render masks (RDR2's) is drawn into every pass: the main view, the shadow and the reflection map.
/// </param>
internal readonly record struct SurfacePart(int Material, uint FirstIndex, uint IndexCount, int BaseVertex, Vector3 Center,
    int Model = 0, int Lod = 0, string Group = "", bool Primary = true, int VertexCount = 0, int EdgeCount = 0,
    DrawableRenderMask Passes = DrawableScene.EveryPass)
{
    public int TriangleCount => (int)(IndexCount / 3);

    /// <summary>Whether it is drawn in the main view.</summary>
    public bool Shown => (Passes & DrawableRenderMask.Default) != 0;

    /// <summary>Whether it casts into the sun's shadow.</summary>
    public bool Casts => (Passes & DrawableRenderMask.Shadow) != 0;
}

/// <summary>Which state of a fragment a model is drawn in: always, only intact, or only damaged.</summary>
internal enum ModelVariant
{
    Always,
    Intact,
    Damaged,
}

/// <summary>A drawable placed in a scene: a fragment's wheel at its bone, say; <paramref name="Group"/> gathers such models.</summary>
/// <param name="BoneGroups">
/// For a fragment's skinned drawable, the name of the part each bone belongs to (its physics child): its geometries are
/// split by the bone their triangles are bound to, one part each.
/// </param>
/// <param name="Variant">Whether it is drawn always, or only with the fragment intact or damaged.</param>
internal sealed record SceneModel(string Name, Drawable Drawable, Matrix4x4 Transform, string? Group = null,
    IReadOnlyDictionary<int, string>? BoneGroups = null, ModelVariant Variant = ModelVariant.Always);

/// <summary>
/// Drawables' surfaces made ready for the viewport (after RedFury's ViewerDocument): every level of detail's triangles
/// in one vertex and index buffer, relative to the middle of the most detailed levels' box, with a material for each
/// geometry; the parts say which model, level and drawable model they are, so any of them can be shown.
/// Each model is placed by its transform; parts bound rigidly to a bone are placed where the skeleton holds them, and
/// skinned ones are drawn in their bind pose. What couldn't be shown as the game shows it is in <see cref="Diagnostics"/>.
/// </summary>
internal sealed class DrawableScene
{
    public required Aabb3 Box { get; init; }
    public required Vector3 Origin { get; init; }
    public required SurfaceVertex[] Vertices { get; init; }
    public required uint[] Indices { get; init; }
    public required IReadOnlyList<SurfacePart> Parts { get; init; }

    private readonly SurfaceMaterial[] materials = [];

    public required IReadOnlyList<SurfaceMaterial> Materials { get => materials; init => materials = [.. value]; }

    /// <summary>The geometry each of <see cref="Parts"/> is drawn from: a geometry split by bone is several parts.</summary>
    public IReadOnlyList<DrawableGeometry> Geometries { get; init; } = [];

    /// <summary>The list of shader entries each of <see cref="Sources"/> is in: its drawable's, or its owner's.</summary>
    public IReadOnlyList<List<DrawableMaterial>> SourceLists { get; init; } = [];

    // Builds the scene again from the drawables as they are now, with the same textures.
    private Func<DrawableScene>? rebuild;

    /// <summary>
    /// The scene built again from the drawables as they are now (a geometry moved to a shader entry of its own, say),
    /// with the same textures and the same file to write; none when it wasn't built from drawables.
    /// </summary>
    public DrawableScene? Rebuild()
    {
        if (rebuild?.Invoke() is not { } again)
            return null;
        again.Writer = Writer;
        again.PutTextures = PutTextures;
        again.SettleTextureNames = SettleTextureNames;
        return again;
    }

    /// <summary>
    /// Puts a set of embedded textures into the drawables read, for <see cref="Writer"/> to write: the textures the 3D
    /// viewer was given from the texture editor. None for a file whose textures aren't its own to write (RDR2's).
    /// </summary>
    /// <remarks>Its second argument is the textures renamed since the drawables were read, by the name they had then.</remarks>
    public Action<IReadOnlyList<DictionaryTexture>, IReadOnlyDictionary<string, string>?>? PutTextures { get; set; }

    /// <summary>
    /// Takes the names <see cref="PutTextures"/> gave the textures as theirs from now on: once the drawables are written
    /// with them, later renames go from them, not from the names they were read with.
    /// </summary>
    public Action? SettleTextureNames { get; set; }

    /// <summary>How many geometries are drawn with a shader entry: what an edit of it changes.</summary>
    public int GeometriesUsing(DrawableMaterial material)
    {
        var geometries = new HashSet<DrawableGeometry>(ReferenceEqualityComparer.Instance);
        for (int i = 0; i < Parts.Count && i < Geometries.Count; i++)
            if (Parts[i].Material < Sources.Count && Sources[Parts[i].Material] == material)
                geometries.Add(Geometries[i]);
        return geometries.Count;
    }

    /// <summary>The file the drawables were read from, written again as they are now: with their shader values as edited.</summary>
    public Func<byte[]>? Writer { get; set; }

    /// <summary>The shader entry each of <see cref="Materials"/> is made from, in the drawables read: what its values edit.</summary>
    public IReadOnlyList<DrawableMaterial> Sources { get; init; } = [];

    // Makes a shader entry ready to draw, with the textures the scene found for it, in a vehicle's paint.
    private Func<DrawableMaterial, VehiclePaint, SurfaceMaterial>? remake;

    /// <summary>The colours its vehicle's paint slots are drawn in; the game's grey until <see cref="Repaint"/>.</summary>
    public VehiclePaint Paint { get; private set; } = VehiclePaint.Unset;

    /// <summary>Whether a material reads a vehicle's paint slots, so <see cref="Paint"/> shows on it.</summary>
    public bool Paintable => materials.Any(material => material.Vehicle);

    /// <summary>
    /// Draws its vehicle's paint slots in <paramref name="paint"/>'s colours: the vehicle materials made again, whose
    /// indices it gives; none when the scene can't make its materials again.
    /// </summary>
    public IReadOnlyList<int> Repaint(VehiclePaint paint)
    {
        if (remake is null)
            return [];
        Paint = paint;
        var changed = new List<int>();
        for (int i = 0; i < materials.Length && i < Sources.Count; i++)
            if (materials[i].Vehicle)
            {
                materials[i] = remake(Sources[i], paint);
                changed.Add(i);
            }
        return changed;
    }

    /// <summary>
    /// Makes <see cref="Materials"/>[<paramref name="index"/>] again from its shader entry, after its values changed,
    /// with the same textures; false when the scene doesn't know its entry.
    /// </summary>
    public bool Remake(int index)
    {
        if (remake is null || index < 0 || index >= materials.Length || index >= Sources.Count)
            return false;
        materials[index] = remake(Sources[index], Paint);
        return true;
    }

    /// <summary>The textures the drawables carry in their own dictionaries, each once.</summary>
    public int EmbeddedTextureCount { get; init; }

    /// <summary>The lights the drawables carry (GTA V's), in their own coordinates: what lights them in the viewer.</summary>
    public IReadOnlyList<RedFury.World.WorldLightDefinition> Lights { get; init; } = [];

    /// <summary>Each of <see cref="Lights"/>' corona values, in their order.</summary>
    public IReadOnlyList<DrawableLightCorona> LightCoronas { get; init; } = [];

    /// <summary>Each of <see cref="Lights"/>' GTA V values (GtaLightRules), in their order.</summary>
    public IReadOnlyList<GtaLightValues> LightValues { get; init; } = [];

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

    /// <summary>Builds a drawable's scene, finding textures in its own dictionary and then in <paramref name="dictionaries"/>.</summary>
    public static DrawableScene Build(Drawable drawable, IReadOnlyList<TextureDictionary> dictionaries) =>
        Build([new SceneModel(drawable.Name ?? "drawable", drawable, Matrix4x4.Identity)], new TextureLookup([.. dictionaries.Select(Gta5Textures.Of)], []));

    /// <summary>
    /// Builds one scene of placed drawables, finding textures in the drawables' own dictionaries and then through
    /// <paramref name="lookup"/>. A drawable placed more than once (a wheel at each of its bones) shares its materials,
    /// as does one using another's (a fragment's wheel, its main drawable's). A fragment's bounds are its physics
    /// composite, <paramref name="fragmentBound"/>, and its lights its own, <paramref name="fragmentLights"/>.
    /// </summary>
    public static DrawableScene Build(IReadOnlyList<SceneModel> models, TextureLookup lookup, FiveFury.Bounds.Bound? fragmentBound = null,
        IReadOnlyList<DrawableLight>? fragmentLights = null)
    {
        var own = new Dictionary<string, DictionaryTexture>(StringComparer.OrdinalIgnoreCase);
        foreach (TextureDictionary dictionary in models.Select(m => m.Drawable.TextureDictionary).OfType<TextureDictionary>())
            foreach (DictionaryTexture texture in Gta5Textures.Of(dictionary))
                own.TryAdd(texture.Name, texture);
        // An edit in the texture editor first, then the model's own high-definition texture, which takes the place of
        // the one it embeds, as the game swaps it in up close.
        DictionaryTexture? Resolve(TextureReference reference) =>
            (reference.Name ?? reference.EmbeddedTexture?.Name) is { } key && (lookup.Override(key) ?? lookup.HighDefinition(key)) is { } replaced ? replaced
                : Gta5Textures.Of(reference.EmbeddedTexture) ?? (reference.Name is { } name ? own.GetValueOrDefault(name) ?? lookup.Find(name) : null);

        var diagnostics = new List<string>();
        var materials = new List<SurfaceMaterial>();
        var sources = new List<DrawableMaterial>();
        var sourceLists = new List<List<DrawableMaterial>>();
        var geometries = new List<DrawableGeometry>();
        // By material list: a drawable placed more than once shares its materials, as do drawables using another's.
        var firstMaterial = new Dictionary<List<DrawableMaterial>, int>(ReferenceEqualityComparer.Instance);
        var placed = new List<(DrawableGeometry Geometry, Matrix4x4 Transform, int Material, int Model, int Lod, string Group, bool Primary,
            IReadOnlyDictionary<int, string>? Bones, DrawableRenderMask Passes)>();
        bool skinned = false;
        for (int index = 0; index < models.Count; index++)
        {
            SceneModel scene = models[index];
            Drawable drawable = scene.Drawable;
            // A drawable can use the shaders of another, its owner (as a fragment's pieces do).
            List<DrawableMaterial> entries = drawable.Materials.Count > 0 ? drawable.Materials : drawable.ShaderOwner?.Materials ?? [];
            if (!firstMaterial.TryGetValue(entries, out int first))
            {
                first = materials.Count;
                firstMaterial.Add(entries, first);
                materials.AddRange(entries.Select(material => SurfaceMaterial.From(material, Resolve)));
                sources.AddRange(entries);
                sourceLists.AddRange(entries.Select(_ => entries));
            }

            int best = Enumerable.Range(0, 4).Where(lod => drawable.Lods[(DrawableLod)lod].Models.Count > 0).DefaultIfEmpty(-1).First();
            Matrix4x4[]? bones = drawable.Skeleton?.DeriveAbsoluteTransforms();
            for (int lod = 0; lod < 4; lod++)
            {
                List<DrawableModel> level = drawable.Lods[(DrawableLod)lod].Models;
                for (int m = 0; m < level.Count; m++)
                {
                    DrawableModel model = level[m];
                    Matrix4x4 transform = scene.Transform;
                    if (model.SkeletonBinding.HasSkin != 0)
                        skinned |= lod == best;
                    else if (bones is not null && model.SkeletonBinding.BoneIndex < bones.Length)
                        transform = bones[model.SkeletonBinding.BoneIndex] * scene.Transform;
                    string group = level.Count == 1 ? "" : ModelName(drawable, model, m);
                    // A fragment's skinned drawable is split by the part each triangle's bone belongs to.
                    IReadOnlyDictionary<int, string>? boneParts = model.SkeletonBinding.HasSkin != 0 ? scene.BoneGroups : null;
                    foreach (DrawableGeometry geometry in model.Geometries)
                        if (geometry.MaterialIndex < entries.Count)
                            placed.Add((geometry, transform, first + geometry.MaterialIndex, index, lod, group,
                                lod == best && scene.Variant != ModelVariant.Damaged, boneParts, Passes(model.RenderMask)));
                }
            }
        }
        foreach (string texture in materials.SelectMany(m => m.MissingTextures).Distinct(StringComparer.OrdinalIgnoreCase).Order(StringComparer.OrdinalIgnoreCase))
            diagnostics.Add($"Texture not found: {texture}");
        foreach (string shader in materials.Where(m => !m.Rebuilt && !m.Terrain && !m.Ped).Select(m => m.Shader).Distinct().Order())
            diagnostics.Add($"Not rebuilt yet, drawn with the default material: {shader}");
        foreach (string shader in materials.Where(m => !m.Rebuilt && m.Ped).Select(m => m.Shader).Distinct().Order())
            diagnostics.Add($"Not rebuilt yet, drawn as the closest ped shader: {shader}");
        foreach (string shader in materials.Where(m => !m.Rebuilt && m.Terrain).Select(m => m.Shader).Distinct().Order())
            diagnostics.Add($"Not rebuilt yet, drawn as the closest terrain shader: {shader}");
        if (skinned)
            diagnostics.Add("Skinned parts are shown in their bind pose.");
        diagnostics.AddRange(lookup.Diagnostics);

        Aabb3 box = Aabb3.Empty;
        foreach (var (geometry, transform, _, _, _, _, _, _, _) in placed.Where(p => p.Primary))
        {
            var reader = new VertexReader(geometry.Vertices);
            for (int i = 0; i < geometry.Vertices.Count; i++)
            {
                Vector3 point = Vector3.Transform(reader.Position(i), transform);
                box = box.Merge(new Aabb3(point, point));
            }
        }
        Vector3 origin = box.IsEmpty ? Vector3.Zero : box.Center;

        // Every triangle list's indexes, as many as are read below.
        static int Corners(DrawableGeometry geometry, out int start)
        {
            int length = geometry.Indices.Indices.Length;
            start = (int)Math.Min(geometry.IndexBufferOffset, (uint)length);
            return Math.Min(geometry.IndexCount > 0 ? geometry.IndexCount : length, length - start) / 3 * 3;
        }
        int vertexTotal = 0, indexTotal = 0;
        foreach (var item in placed)
            if (item.Geometry.PrimitiveType == 3)
            {
                vertexTotal += item.Geometry.Vertices.Count;
                indexTotal += Corners(item.Geometry, out _);
            }
        var built = new SceneGeometry(vertexTotal, indexTotal);
        var parts = new List<SurfacePart>();
        foreach (var (geometry, transform, material, model, lod, group, primary, boneParts, passes) in placed)
        {
            if (geometry.PrimitiveType != 3)
                continue;
            int baseVertex = built.VertexCount;
            VertexBuffer source = geometry.Vertices;
            var reader = new VertexReader(source);
            SurfaceMaterial surface = materials[material];
            for (int i = 0; i < source.Count; i++)
                built.Add(reader.Read(i, transform, origin, surface));
            ReadOnlySpan<ushort> from = geometry.Indices.Indices;
            int count = Corners(geometry, out int start);
            int geometryFirst = built.IndexCount;
            Span<uint> corners = built.AddIndices(count);
            for (int i = 0; i < count; i++)
                corners[i] = from[start + i] < source.Count ? from[start + i] : 0u;
            // One part for the geometry, or one per part its triangles' bones belong to, in the order they first come,
            // their triangles laid out again in that order where the geometry's were.
            List<(string Name, int First, int Count)> pieces = [(group, geometryFirst, count)];
            if (Split(geometry, corners, boneParts, group) is { } split)
            {
                pieces.Clear();
                int next = geometryFirst;
                foreach (var (name, triangles) in split)
                {
                    triangles.CopyTo(built.Indices(next, triangles.Count));
                    pieces.Add((name, next, triangles.Count));
                    next += triangles.Count;
                }
            }
            foreach (var (name, first, length) in pieces)
            {
                if (length == 0)
                    continue;
                (int used, Vector3 middle) = built.Used(first, length, baseVertex, source.Count);
                geometries.Add(geometry);
                parts.Add(new SurfacePart(material, (uint)first, (uint)length, baseVertex, middle, model, lod, name, primary, used,
                    CountEdges(built.Indices(first, length)), passes));
            }
        }
        return new DrawableScene
        {
            Box = box,
            Origin = origin,
            Vertices = built.Vertices(),
            Indices = built.AllIndices(),
            Parts = parts,
            Models = [.. models.Select(m => (m.Name, m.Group))],
            Variants = [.. models.Select(m => m.Variant)],
            EmbeddedTextureCount = own.Count,
            Overlays = DrawableOverlays.Build(models, fragmentBound, origin, box.IsEmpty ? 1 : box.Size.Length() / 2, fragmentLights),
            Lights = DrawableLights.Of(models, fragmentLights),
            LightCoronas = DrawableLights.CoronasOf(models, fragmentLights),
            LightValues = DrawableLights.ValuesOf(models, fragmentLights, lookup),
            Materials = materials,
            Sources = sources,
            SourceLists = sourceLists,
            Geometries = geometries,
            rebuild = () => Build(models, lookup, fragmentBound, fragmentLights),
            remake = (material, paint) => SurfaceMaterial.From(material, Resolve, paint),
            Diagnostics = diagnostics,
        };
    }

    /// <summary>
    /// A geometry's triangles split by the part named for the bone each is bound to (<paramref name="group"/> where none
    /// is): the vertices' heaviest influence, through the geometry's bone table; null when they aren't split, all under
    /// <paramref name="group"/>. Vehicles bind rigidly, every triangle to one bone.
    /// </summary>
    private static List<(string Name, List<uint> Triangles)>? Split(DrawableGeometry geometry, ReadOnlySpan<uint> triangles,
        IReadOnlyDictionary<int, string>? bones, string group)
    {
        VertexLayout layout = geometry.Vertices.Layout;
        if (bones is null || !layout.TryFind(VertexSemantic.BlendIndices, out VertexElement table) || !layout.TryFind(VertexSemantic.BlendWeights, out _))
            return null;
        // Indices are kept as bytes, read back as they are or over 255.
        float scale = table.Format == VertexElementFormat.UNorm8x4 ? 255 : 1;
        string PartOf(uint vertex)
        {
            Vector4 indices = geometry.Vertices.ReadElement((int)vertex, VertexSemantic.BlendIndices);
            Vector4 weights = geometry.Vertices.ReadElement((int)vertex, VertexSemantic.BlendWeights);
            float best = weights.X;
            float slot = indices.X;
            if (weights.Y > best) (best, slot) = (weights.Y, indices.Y);
            if (weights.Z > best) (best, slot) = (weights.Z, indices.Z);
            if (weights.W > best) slot = indices.W;
            int entry = (int)MathF.Round(slot * scale);
            int bone = entry >= 0 && entry < geometry.BoneIndices.Count ? geometry.BoneIndices[entry] : 0;
            return bones.TryGetValue(bone, out string? name) ? name : group;
        }
        var split = new List<(string Name, List<uint> Triangles)>();
        var at = new Dictionary<string, int>();
        for (int i = 0; i + 2 < triangles.Length; i += 3)
        {
            string name = PartOf(triangles[i]);
            if (!at.TryGetValue(name, out int slot))
            {
                at[name] = slot = split.Count;
                split.Add((name, []));
            }
            split[slot].Triangles.AddRange([triangles[i], triangles[i + 1], triangles[i + 2]]);
        }
        return split;
    }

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

    /// <summary>The passes the viewer draws a model in: the main view, the sun's shadow and the reflection map.</summary>
    internal const DrawableRenderMask EveryPass = DrawableRenderMask.Default | DrawableRenderMask.Shadow | DrawableRenderMask.Reflection;

    /// <summary>
    /// The passes a drawable model is drawn in, from its render mask; a mask naming neither the main view nor the shadow
    /// (none set, as some made outside the game have) is taken as every pass.
    /// </summary>
    internal static DrawableRenderMask Passes(DrawableRenderMask mask) =>
        (mask & (DrawableRenderMask.Default | DrawableRenderMask.Shadow)) == 0 ? mask | EveryPass : mask;

    /// <summary>A drawable model's name: the bone it is bound to, "skinned" for one weighted to the skeleton, else its number.</summary>
    private static string ModelName(Drawable drawable, DrawableModel model, int index) =>
        model.SkeletonBinding.HasSkin != 0 ? "skinned"
        : drawable.Skeleton is { } skeleton && model.SkeletonBinding.BoneIndex < skeleton.Bones.Count
            && skeleton.Bones[model.SkeletonBinding.BoneIndex].Name is { Length: > 0 } bone ? bone
        : $"model {index + 1}";

    /// <summary>
    /// A vertex buffer read as Gta5/surface.wgsl reads its vertices: where each of the fields it takes is in a vertex, and in
    /// what format, looked up once for the buffer rather than once a field a vertex.
    /// </summary>
    private readonly ref struct VertexReader
    {
        private readonly ReadOnlySpan<byte> data;
        private readonly int stride;
        private readonly VertexElement? position, normal, tangent, uv0, uv1, colour0, colour1, uv2, centre, uv2Own, uv3;

        public VertexReader(VertexBuffer buffer)
        {
            VertexLayout layout = buffer.Layout;
            data = buffer.Data;
            stride = layout.Stride;
            VertexElement? Find(VertexSemantic semantic) => layout.TryFind(semantic, out VertexElement element) ? element : null;
            position = Find(VertexSemantic.Position);
            normal = Find(VertexSemantic.Normal);
            tangent = Find(VertexSemantic.Tangent);
            uv0 = Find(VertexSemantic.TexCoord0);
            uv1 = Find(VertexSemantic.TexCoord1);
            colour0 = Find(VertexSemantic.Color0);
            colour1 = Find(VertexSemantic.Color1);
            // The parallax controls: TexCoord3, or TexCoord2 without it (SurfaceVertex.Uv2).
            uv2 = Find(VertexSemantic.TexCoord3) ?? Find(VertexSemantic.TexCoord2);
            // The trees': the camera cards' centre (their TANGENT1, which Legacy's layouts keep in the binormal's slot), and
            // the billboards' size and alignment (TEXCOORD2 and 3).
            centre = Find(VertexSemantic.Tangent1) ?? Find(VertexSemantic.Binormal);
            uv2Own = Find(VertexSemantic.TexCoord2);
            uv3 = Find(VertexSemantic.TexCoord3);
        }

        private Vector4 Element(int vertex, VertexElement? element, Vector4 missing) => element is { } found
            ? VertexElementCodec.Read(data.Slice(vertex * stride + found.Offset, found.ByteSize), found.Format)
            : missing;

        public Vector3 Position(int vertex) => Element(vertex, position, default).AsVector3();

        /// <summary>
        /// A vertex as Gta5/surface.wgsl reads it. A tree's carry what its vertex shader reads besides: trees_lod2's billboards
        /// their size (TEXCOORD2) in the tangent's XY, their alignment (TEXCOORD3) in the third UV set; the camera cards
        /// (_camera_facing, _camera_aligned) their centre (TANGENT1), from the vertex, in the second UV set and the third's X.
        /// </summary>
        public SurfaceVertex Read(int vertex, Matrix4x4 transform, Vector3 origin, SurfaceMaterial? material = null)
        {
            SurfaceVertex read = Surface(vertex, transform, origin);
            if (material is not { Tree: not TreeProgram.None } tree)
                return read;
            if (tree.Tree == TreeProgram.Billboard)
            {
                Vector2 size = Element(vertex, uv2Own, Vector4.One).AsVector2();
                return read with { Tangent = new Vector4(size, 0, 1), Uv2 = Element(vertex, uv3, default).AsVector2() };
            }
            if (tree.TreeCards && centre is not null)
            {
                Vector3 own = Position(vertex);
                Vector3 towards = Vector3.TransformNormal(Element(vertex, centre, default).AsVector3() - own, transform);
                return read with { Uv1 = new Vector2(towards.X, towards.Y), Uv2 = new Vector2(towards.Z, 0) };
            }
            return read;
        }

        private SurfaceVertex Surface(int vertex, Matrix4x4 transform, Vector3 origin)
        {
            Vector3 place = Vector3.Transform(Position(vertex), transform) - origin;
            // As the vertex shaders: a normal shorter than about a third (squared under 0.1) is taken as straight up.
            Vector3 own = Element(vertex, normal, Vector4.UnitZ).AsVector3();
            Vector3 turned = Vector3.TransformNormal(own.LengthSquared() < .1f ? Vector3.UnitZ : own, transform);
            Vector4 along = Element(vertex, tangent, Vector4.UnitX + Vector4.UnitW);
            var direction = Vector3.TransformNormal(along.AsVector3(), transform);
            // A missing first colour reads as white: full natural and artificial ambient, emissive where the shader is. A
            // missing second colour reads as nothing, so terrain weighted by it draws its first layer (or its lookup map).
            return new SurfaceVertex(
                place,
                turned,
                new Vector4(direction, along.W < 0 ? -1 : 1),
                Element(vertex, uv0, default).AsVector2(),
                Element(vertex, uv1, default).AsVector2(),
                SurfaceVertex.Pack(Element(vertex, colour0, Vector4.One)),
                SurfaceVertex.Pack(Element(vertex, colour1, Vector4.Zero)),
                Element(vertex, uv2, default).AsVector2());
        }
    }
}
