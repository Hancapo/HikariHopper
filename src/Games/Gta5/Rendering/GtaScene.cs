using System.Numerics;
using CommonFury.Assets;
using CommonFury.Numerics;
using CommonFury.Vertices;
using FiveFury.Drawables;
using FiveFury.Textures;
using HikariHopper.Textures;
using HikariHopper.Games.Gta5.Textures;
using HikariHopper.Games.Gta5.World;
using HikariHopper.Rendering;
using HikariHopper.Rendering.World;

namespace HikariHopper.Games.Gta5.Rendering;

/// <summary>A drawable placed in a scene: a fragment's wheel at its bone, say; <paramref name="Group"/> gathers such models.</summary>
/// <param name="BoneGroups">
/// For a fragment's skinned drawable, the name of the part each bone belongs to (its physics child): its geometries are
/// split by the bone their triangles are bound to, one part each.
/// </param>
/// <param name="Variant">Whether it is drawn always, or only with the fragment intact or damaged.</param>
/// <param name="Cloth">The fragment's cloth that is part of it, if one is.</param>
/// <param name="Bone">The bone of the first model's skeleton it's placed at, and moves with; -1 for none.</param>
internal sealed record SceneModel(string Name, Drawable Drawable, Matrix4x4 Transform, string? Group = null,
    IReadOnlyDictionary<int, string>? BoneGroups = null, ModelVariant Variant = ModelVariant.Always, FiveFury.Yft.EnvironmentCloth? Cloth = null,
    int Bone = -1);

/// <summary>
/// GTA V's drawables made ready for the viewport as a <see cref="DrawableScene"/> (after RedFury's ViewerDocument): every
/// level of detail's triangles in one vertex and index buffer, relative to the middle of the most detailed levels' box,
/// with a material for each geometry, and their shader entries to edit (<see cref="GtaSceneEditing"/>). Each model is
/// placed by its transform; parts bound rigidly to a bone are placed where the skeleton holds them, and skinned ones are
/// drawn in their bind pose.
/// </summary>
internal static class GtaScene
{
    /// <summary>Builds a drawable's scene, finding textures in its own dictionary and then in <paramref name="dictionaries"/>.</summary>
    public static DrawableScene Build(Drawable drawable, IReadOnlyList<TextureDictionary> dictionaries) =>
        Build([new SceneModel(drawable.Name ?? "drawable", drawable, Matrix4x4.Identity)], new TextureLookup([.. dictionaries.Select(Gta5Textures.Of)], []));

    /// <summary>
    /// Builds one scene of placed drawables, finding textures in the drawables' own dictionaries and then through
    /// <paramref name="lookup"/>. A drawable placed more than once (a wheel at each of its bones) shares its materials,
    /// as does one using another's (a fragment's wheel, its main drawable's). A fragment's collision is its physics',
    /// <paramref name="physics"/>, and its lights its own, <paramref name="fragmentLights"/>. The world's don't have what
    /// the model viewer alone draws over them. Those of a file of a known edition, <paramref name="target"/>, can be changed.
    /// A world's follow their bones only when the game <paramref name="moves"/> them. For a streamed model,
    /// <paramref name="upload"/> takes its geometry and the scene needs no editing data.
    /// </summary>
    public static DrawableScene Build(IReadOnlyList<SceneModel> models, TextureLookup lookup, FiveFury.Yft.PhysicsLod? physics = null,
        IReadOnlyList<DrawableLight>? fragmentLights = null, bool viewer = true, FiveFury.GameTarget? target = null, bool moves = false,
        WorldLayout? upload = null)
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

        Func<TextureReference, DictionaryTexture?> resolve = Resolve;
        var diagnostics = new List<string>();
        var materials = new List<SurfaceMaterial>();
        var sources = new List<DrawableMaterial>();
        var sourceLists = new List<List<DrawableMaterial>>();
        var geometries = new List<DrawableGeometry>();
        // By material list: a drawable placed more than once shares its materials, as do drawables using another's.
        var firstMaterial = new Dictionary<List<DrawableMaterial>, int>(ReferenceEqualityComparer.Instance);
        var placed = new List<(DrawableGeometry Geometry, Matrix4x4 Transform, int Material, int Model, int Lod, string Group, bool Primary,
            IReadOnlyDictionary<int, string>? Bones, ScenePasses Passes, SkeletonBinding Binding)>();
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
                foreach (DrawableMaterial material in entries)
                {
                    materials.Add(SurfaceMaterial.From(material, resolve));
                    if (upload is null)
                    {
                        sources.Add(material);
                        sourceLists.Add(entries);
                    }
                }
            }

            int best = -1;
            Matrix4x4[]? bones = drawable.Skeleton?.DeriveAbsoluteTransforms();
            for (int lod = 0; lod < 4; lod++)
            {
                List<DrawableModel> level = drawable.Lods[(DrawableLod)lod].Models;
                if (best < 0 && level.Count > 0)
                    best = lod;
                for (int m = 0; m < level.Count; m++)
                {
                    DrawableModel model = level[m];
                    Matrix4x4 transform = scene.Transform;
                    if (model.SkeletonBinding.HasSkin != 0)
                        skinned |= lod == best;
                    // A map's own flags and awnings have the turn they're placed with in their root bone too: the world's
                    // placement has already turned them.
                    else if (bones is not null && model.SkeletonBinding.BoneIndex < bones.Length
                        && (viewer || scene.Cloth is null || model.SkeletonBinding.BoneIndex != 0))
                        transform = bones[model.SkeletonBinding.BoneIndex] * scene.Transform;
                    string group = level.Count == 1 ? "" : ModelName(drawable, model, m);
                    // A fragment's skinned drawable is split by the part each triangle's bone belongs to.
                    IReadOnlyDictionary<int, string>? boneParts = model.SkeletonBinding.HasSkin != 0 ? scene.BoneGroups : null;
                    foreach (DrawableGeometry geometry in model.Geometries)
                        if (geometry.MaterialIndex < entries.Count)
                            placed.Add((geometry, transform, first + geometry.MaterialIndex, index, lod, group,
                                lod == best && scene.Variant != ModelVariant.Damaged, boneParts, Passes(model.RenderMask), model.SkeletonBinding));
                }
            }
        }
        if (materials.Exists(m => m.MissingTextures.Count > 0 || !m.Rebuilt))
        {
            foreach (string texture in materials.SelectMany(m => m.MissingTextures).Distinct(StringComparer.OrdinalIgnoreCase).Order(StringComparer.OrdinalIgnoreCase))
                diagnostics.Add($"Texture not found: {texture}");
            foreach (string shader in materials.Where(m => !m.Rebuilt && !m.Terrain && !m.Ped).Select(m => m.Shader).Distinct().Order())
                diagnostics.Add($"Not rebuilt yet, drawn with the default material: {shader}");
            foreach (string shader in materials.Where(m => !m.Rebuilt && m.Ped).Select(m => m.Shader).Distinct().Order())
                diagnostics.Add($"Not rebuilt yet, drawn as the closest ped shader: {shader}");
            foreach (string shader in materials.Where(m => !m.Rebuilt && m.Terrain).Select(m => m.Shader).Distinct().Order())
                diagnostics.Add($"Not rebuilt yet, drawn as the closest terrain shader: {shader}");
        }
        if (skinned)
            diagnostics.Add("Skinned parts are shown in their bind pose.");
        diagnostics.AddRange(lookup.Diagnostics);

        Aabb3 box = Aabb3.Empty;
        foreach (var (geometry, transform, _, _, _, _, primary, _, _, _) in placed)
        {
            if (!primary)
                continue;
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
            int length = geometry.Indices.Count;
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
        // The connectors of a stunt piece still need the scene's triangles. Cloth keeps its rest vertices.
        bool temporary = upload is not null && !GtaStuntConnectors.MayConnect(models[0].Name) && !models.Any(model => model.Cloth is not null);
        using var built = new SceneGeometry(vertexTotal, indexTotal, temporary ? upload!.Pool : null);
        var parts = new List<SurfacePart>();
        var cloth = new GtaCloth(models, built);
        var bound = new List<(DrawableGeometry, SkeletonBinding, int, int)>();
        foreach (var (geometry, transform, material, model, lod, group, primary, boneParts, passes, binding) in placed)
        {
            if (geometry.PrimitiveType != 3)
                continue;
            int baseVertex = built.VertexCount;
            VertexBuffer source = geometry.Vertices;
            var reader = new VertexReader(source);
            SurfaceMaterial surface = materials[material];
            for (int i = 0; i < source.Count; i++)
                built.Add(reader.Read(i, transform, origin, surface));
            ReadOnlySpan<ushort> from = geometry.Indices.Values;
            int count = Corners(geometry, out int start);
            int geometryFirst = built.IndexCount;
            Span<uint> corners = built.AddIndices(count);
            for (int i = 0; i < count; i++)
                corners[i] = from[start + i] < source.Count ? from[start + i] : 0u;
            bool hangs = cloth.Add(geometry, transform, origin, model, lod, material, baseVertex);
            if (!hangs && (viewer || moves))
                bound.Add((geometry, binding, model, baseVertex));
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
                if (upload is null)
                    geometries.Add(geometry);
                parts.Add(new SurfacePart(material, (uint)first, (uint)length, baseVertex, middle, model, lod, name, primary, used,
                    upload is null ? DrawableScene.CountEdges(built.Indices(first, length)) : 0, passes, hangs));
            }
        }
        var made = new DrawableScene
        {
            Box = box,
            Origin = origin,
            Vertices = temporary ? [] : built.Vertices(),
            Indices = temporary ? [] : built.AllIndices(),
            Parts = parts,
            Models = [.. models.Select(m => (m.Name, m.Group))],
            Variants = [.. models.Select(m => m.Variant)],
            EmbeddedTextures = viewer ? TextureSet.Gta5(own.Values, target ?? FiveFury.GameTarget.Legacy) : null,
            TexturesNamed = upload is not null ? null : index => sources[index].GetParameters().Where(value => value.Texture is not null)
                .Select(value => (DrawableScene.RoleOf(value.Name), value.Texture!.Name ?? value.Texture.EmbeddedTexture?.Name ?? "")),
            Overlays = viewer ? GtaOverlays.Build(models, physics, origin, box.IsEmpty ? 1 : box.Size.Length() / 2, fragmentLights, target) : DrawableOverlays.None,
            Lights = DrawableLights.Of(models, fragmentLights),
            LightCoronas = DrawableLights.CoronasOf(models, fragmentLights),
            LightRules = DrawableLights.RulesOf(models, fragmentLights, lookup),
            Cloth = cloth.Sheet,
            Rig = viewer ? new(() => GtaRig.Of(models, bound)) : moves ? new(GtaRig.Of(models, bound)) : null,
            Materials = materials,
            Diagnostics = diagnostics,
        };
        if (upload is not null)
        {
            upload.Pack(made, built.Written, built.Indices(0, built.IndexCount), rent: temporary);
            return made;
        }
        made.Editing = new GtaSceneEditing(made, sources, sourceLists, geometries, () => Build(models, lookup, physics, fragmentLights, viewer, target),
            (material, paint) => SurfaceMaterial.From(material, resolve, paint));
        return made;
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
    /// The passes a drawable model is drawn in, from its render mask; a mask naming neither the main view nor the shadow
    /// (none set, as some made outside the game have) is taken as every pass.
    /// </summary>
    internal static ScenePasses Passes(DrawableRenderMask mask) =>
        (mask & (DrawableRenderMask.Default | DrawableRenderMask.Shadow)) == 0 ? ScenePasses.Every
            : (ScenePasses)(mask & (DrawableRenderMask.Default | DrawableRenderMask.Shadow | DrawableRenderMask.Reflection));

    /// <summary>A drawable model's name: the bone it is bound to, "skinned" for one weighted to the skeleton, else its number.</summary>
    private static string ModelName(Drawable drawable, DrawableModel model, int index) =>
        model.SkeletonBinding.HasSkin != 0 ? "skinned"
        : drawable.Skeleton is { } skeleton && model.SkeletonBinding.BoneIndex < skeleton.Bones.Count
            && skeleton.Bones[model.SkeletonBinding.BoneIndex].Name is { Length: > 0 } bone ? bone
        : $"model {index + 1}";

    /// <summary>
    /// A vertex buffer read as Gta5/surface.hlsl reads its vertices: where each of the fields it takes is in a vertex, and in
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
            data = buffer.Bytes;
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
        /// A vertex as Gta5/surface.hlsl reads it. A tree's carry what its vertex shader reads besides: trees_lod2's billboards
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
