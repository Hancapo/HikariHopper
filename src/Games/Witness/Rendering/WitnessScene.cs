using System.Numerics;
using CommonFury.Numerics;
using HikariHopper.Rendering;
using HikariHopper.Rendering.World;
using HikariHopper.Textures;
using Witfury.Models;

namespace HikariHopper.Games.Witness;

/// <summary>A mesh of The Witness as a scene, each surface drawn with its material.</summary>
internal static class WitnessScene
{
    /// <summary>The levels of detail the game's world draws: the full one, and the next past the entity's distance.</summary>
    internal const int WorldLevels = 2;

    /// <param name="texture">Finds a texture by its name without extension; null when it isn't found.</param>
    /// <param name="levels">How many levels of detail are read at most.</param>
    public static DrawableScene Read(string name, MeshAsset mesh, Func<string, DictionaryTexture?> texture, int levels = WorldAsset.Lods)
    {
        var diagnostics = new List<string>();
        WitnessSurface[] materials = [.. mesh.Materials.Select(material => new WitnessSurface(WitnessMaterial.From(material, texture)))];
        if (materials.Length == 0)
            materials = [new WitnessSurface(WitnessMaterial.From(new MeshMaterial { Type = MaterialType.Standard, Layers = [default, default, default, default] }, texture))];

        MeshSurface[] surfaces = [.. mesh.Surfaces.Where(surface => surface.Lod < levels && surface is { VertexCount: > 0, IndexCount: >= 3 })];
        // A mesh's bounds leave out some of its surfaces.
        Aabb3 box = mesh.Bounds;
        Vector3 origin = box.IsEmpty ? Vector3.Zero : box.Center;
        int best = surfaces.Length > 0 ? surfaces.Min(surface => surface.Lod) : 0;
        int Layers(MeshSurface surface) => materials[surface.Material].Material.Layers(surface.Lod - best);
        var built = new SceneGeometry(surfaces.Sum(surface => surface.VertexCount * Layers(surface)), surfaces.Sum(surface => surface.IndexCount / 3 * 3 * Layers(surface)));
        var parts = new List<SurfacePart>();
        foreach (MeshSurface surface in surfaces)
        {
            int baseVertex = built.VertexCount, first = built.IndexCount, triangles = surface.IndexCount / 3 * 3, layers = Layers(surface);
            var indices = new uint[surface.IndexCount];
            surface.ReadIndices(indices);
            for (int layer = 0; layer < layers; layer++)
            {
                Add(built, surface, origin, layers == 1 ? null : layer / (layers - 1f));
                Span<uint> added = built.AddIndices(triangles);
                for (int i = 0; i < triangles; i++)
                    added[i] = indices[i] + (uint)(layer * surface.VertexCount);
            }
            int count = triangles * layers;
            WitnessMaterial material = materials[surface.Material].Material;
            ScenePasses passes = (material.Drawn ? ScenePasses.Main : 0) | (material.Casts ? ScenePasses.Shadow : 0);
            if (passes == 0)
                continue;
            (int used, Vector3 middle) = built.Used(first, count, baseVertex, surface.VertexCount * layers);
            parts.Add(new SurfacePart(surface.Material, (uint)first, (uint)count, baseVertex, middle, 0, surface.Lod - best, "", surface.Lod == best, used,
                DrawableScene.CountEdges(built.Indices(first, count)), passes));
        }
        if (mesh.HasSkeleton)
            diagnostics.Add("Skinned parts are shown in their authored pose.");
        foreach (WitnessSurface material in materials)
            foreach (string missing in material.MissingTextures)
                diagnostics.Add($"Texture not found: {missing}");
        return new DrawableScene
        {
            Box = box.IsEmpty ? new Aabb3(origin, origin) : box,
            Origin = origin,
            Vertices = built.Vertices(),
            Indices = built.AllIndices(),
            Parts = parts,
            Materials = materials,
            Models = [(Path.GetFileNameWithoutExtension(name), null)],
            Variants = [ModelVariant.Always],
            Diagnostics = diagnostics,
        };
    }

    // How far a hedge's first layer stands off its mesh, and its last off that, in metres.
    private const float LayersFrom = .015f, LayersReach = .03f;

    // With the layer of a hedge that's added, 0 for the first to 1 for the last: the game's hedge vertex shader.
    private static void Add(SceneGeometry built, MeshSurface surface, Vector3 origin, float? layer)
    {
        int count = surface.VertexCount;
        Vector4[]? Read(MeshAttribute attribute)
        {
            var values = new Vector4[count];
            return surface.TryRead(attribute, values) ? values : null;
        }

        Vector4[] positions = Read(MeshAttribute.Position)!;
        Vector4[]? uv = Read(MeshAttribute.TexCoord), lightmap = Read(MeshAttribute.LightmapTexCoord), normals = Read(MeshAttribute.Normal),
            tangents = Read(MeshAttribute.Tangent), colours = Read(MeshAttribute.Colour), colours1 = Read(MeshAttribute.Colour1);
        for (int v = 0; v < count; v++)
        {
            Vector4 position = positions[v];
            Vector3 normal = normals is null ? Vector3.UnitZ : Normalized(new(normals[v].X, normals[v].Y, normals[v].Z), Vector3.UnitZ);
            Vector4 tangent = new(1, 0, 0, 1);
            if (tangents is not null)
                tangent = new Vector4(Normalized(new(tangents[v].X, tangents[v].Y, tangents[v].Z), Vector3.UnitX), tangents[v].W < 0 ? -1 : 1);
            Vector3 place = new(position.X, position.Y, position.Z);
            uint colour = colours is null ? uint.MaxValue : SurfaceVertex.Pack(colours[v]);
            if (layer is { } height)
            {
                place += normal * (LayersFrom + LayersReach * height);
                float grown = colours is null ? 1 : colours[v].X;
                colour = SurfaceVertex.Pack(new Vector4(grown, height, 0, (1 + grown - height) / 2));
            }
            built.Add(new SurfaceVertex(place - origin, normal, tangent,
                uv is null ? Vector2.Zero : new(uv[v].X, uv[v].Y), lightmap is null ? Vector2.Zero : new(lightmap[v].X, lightmap[v].Y),
                colour, colours1 is null ? uint.MaxValue : SurfaceVertex.Pack(colours1[v])));
        }
    }

    private static Vector3 Normalized(Vector3 value, Vector3 fallback) =>
        value.LengthSquared() > 1e-8f ? Vector3.Normalize(value) : fallback;
}
