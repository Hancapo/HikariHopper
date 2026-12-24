using System.Numerics;
using CommonFury.Numerics;
using DogsFury.Hashing;
using DogsFury.Materials;
using DogsFury.Models;
using DogsFury.Worlds;
using HikariHopper.Rendering;
using HikariHopper.Rendering.World;
using Texture = HikariHopper.Textures.DictionaryTexture;

namespace HikariHopper.Games.WatchDogs;

/// <summary>
/// A Watch Dogs model (.xbg) as a scene, read through DogsFury: up to four levels of detail,
/// the detailed ones from its .xbgmip when <c>files</c> finds it, each mesh drawn with its material.
/// </summary>
internal static partial class WatchDogsScene
{
    /// <summary>The first four bytes of an .xbg, read as a little-endian number ("MOEG").</summary>
    public const uint Magic = 0x47454F4D;

    public static bool IsXbg(ReadOnlySpan<byte> data) =>
        data.Length >= 4 && System.Buffers.Binary.BinaryPrimitives.ReadUInt32LittleEndian(data) == Magic;

    /// <param name="files">Reads another file of the game by its path (its .xbgmip, its materials), or null when it isn't there.</param>
    /// <param name="lodDistances">Switch distances starting at the first level with geometry.</param>
    /// <param name="shaders">What the scene reads from the shaders archive and its textures with; a new one when null.</param>
    /// <param name="palette">The shared palette for merged walls or roofs.</param>
    /// <param name="overrides">Material slots replaced for this instance group.</param>
    /// <param name="byHash">Resolves overrides without requiring names for the material files.</param>
    /// <param name="walls">Use the merged building vertex layout and atlas.</param>
    /// <param name="facade">Prepare the end offsets of a detailed building section for instanced drawing.</param>
    /// <param name="modelHash">Archive path hash for identifying decal meshes without a file list.</param>
    /// <exception cref="InvalidDataException">The file isn't an .xbg DogsFury reads.</exception>
    public static DrawableScene Read(string name, ReadOnlySpan<byte> data, Func<string, byte[]?>? files,
        out float[] lodDistances, WatchDogsShaderFiles? shaders = null, uint? modelHash = null, bool walls = false,
        BuildingPalette[]? palette = null, BatchMaterial[]? overrides = null, Func<uint, byte[]?>? byHash = null, bool facade = false)
    {
        XbgFile model = XbgFile.Read(data.ToArray());
        // Road dirt and leaf litter use diffuse alpha even when the material omits BlendingType.
        bool decal = modelHash is { } asset && InFolder(model, asset, @"graphics\objects\_decal");
        var diagnostics = new List<string>();

        // The detailed levels are streamed from the model's .xbgmip.
        foreach (XbgMipReference mip in model.MipFiles)
        {
            if (files?.Invoke(mip.Path) is not { } bytes)
            {
                diagnostics.Add($"Detail levels not found: {mip.Path}");
                continue;
            }
            try
            {
                model.AttachMip(XbgMipFile.Read(bytes));
            }
            catch (Exception error) when (error is InvalidDataException or ArgumentException)
            {
                diagnostics.Add($"Detail levels couldn't be read from {mip.Path}: {error.Message}");
            }
        }

        shaders ??= new WatchDogsShaderFiles(files);
        var plainTypes = new SortedSet<string>(StringComparer.Ordinal);
        var replacements = new Dictionary<int, uint>();
        foreach (var binding in overrides ?? [])
            if (model.MaterialSlots.TryGetValue(binding.Slot, out int index))
                replacements[index] = binding.FileHash;
        var surfaces = new List<WatchDogsSurface>();
        foreach (string path in model.Materials)
        {
            byte[]? bytes = replacements.TryGetValue(surfaces.Count, out uint hash) ? byHash?.Invoke(hash) : null;
            surfaces.Add(ReadMaterial(path, bytes ?? files?.Invoke(path), shaders, plainTypes, (model.BoundsMin, model.BoundsMax), !walls, decal));
        }
        IReadOnlyList<WatchDogsSurface> materials = surfaces;
        if (plainTypes.Count > 0)
            diagnostics.Add($"Drawn with the plain program until their shaders are ported: {string.Join(", ", plainTypes)}");
        if (model.Materials.Count == 0)
            materials = [WatchDogsSurface.PlainSurface(name)];

        if (shaders.Environment is { } environment)
            foreach (var surface in materials)
                surface.Environment = environment;

        var meshes = new List<(XbgMesh Mesh, int Lod, XbgVertices Vertices, ushort[] Indices)>();
        bool breakable = model.NodeNames.Any(name => FragmentRoot(name) > 0);
        int best = -1;
        for (int lod = 0; lod < model.Lods.Count; lod++)
        {
            // Each draw slot represents a single level. Some props supply a fifth, coarser mesh.
            if (best >= 0 && lod - best >= WorldAsset.Lods)
                break;
            XbgLod level = model.Lods[lod];
            if (!level.HasGeometry)
                continue;
            if (best < 0)
                best = lod;
            // A broken piece can have its own material or share one with the intact prop.
            // Only hide it when this level actually includes the intact node.
            var nodes = breakable ? level.Meshes.SelectMany(m => m.Subsets).Where(s => s.IndexCount > 0 && FragmentRoot(s.Node) < 0)
                .Select(s => s.Node).ToHashSet(StringComparer.OrdinalIgnoreCase) : null;
            foreach (XbgMesh mesh in level.Meshes)
            {
                try
                {
                    if (nodes != null && mesh.Subsets.Any(s => IsFragment(s.Node, nodes)))
                    {
                        foreach (var subset in mesh.Subsets)
                        {
                            if (subset.IndexCount == 0 || IsFragment(subset.Node, nodes))
                                continue;
                            var (vertices, indices) = level.ReadSubset(mesh, subset);
                            meshes.Add((mesh, lod, vertices, indices));
                        }
                        continue;
                    }
                    meshes.Add((mesh, lod, walls ? level.ReadBuildingWalls(mesh) : level.ReadVertices(mesh), level.ReadIndices(mesh)));
                }
                catch (Exception error) when (error is InvalidDataException or NotSupportedException or InvalidOperationException)
                {
                    diagnostics.Add($"A mesh of level {lod} couldn't be read: {error.Message}");
                }
            }
        }
        lodDistances = [.. model.Lods.Skip(Math.Max(0, best)).Take(WorldAsset.Lods).Select(level => level.Distance)];
        Aabb3 box = Aabb3.Empty;
        foreach (var item in meshes.Where(item => item.Lod == best))
            foreach (Vector3 position in item.Vertices.Positions)
                box = box.Merge(new Aabb3(position, position));
        if (box.IsEmpty)
            box = new Aabb3(model.BoundsMin, model.BoundsMax);
        Vector3 origin = box.Center;

        var built = new SceneGeometry(meshes.Sum(item => item.Vertices.Positions.Length), meshes.Sum(item => item.Indices.Length / 3 * 3));
        var parts = new List<SurfacePart>();
        foreach (var (mesh, lod, vertices, indices) in meshes)
        {
            int corners = vertices.Positions.Length;
            if (indices.Length < 3 || corners == 0)
                continue;
            int baseVertex = built.VertexCount;
            int material = mesh.MaterialIndex >= 0 && mesh.MaterialIndex < materials.Count ? mesh.MaterialIndex : 0;
            bool windows = walls && materials[material].Material?.Type == "WindowLight";
            bool cornersMove = facade && vertices.Colors != null && materials[material].Material?.Type is "DriverBuilding" or "DriverGeneric";
            for (int v = 0; v < corners; v++)
            {
                var vertex = Vertex(vertices, v, origin);
                if (cornersMove)
                {
                    // Green and blue mark the left and right ends. Each end extends with its depth
                    // times the placement's half-angle tangent. Overlap the seams slightly for rounding.
                    Vector3 local = vertices.Positions[v];
                    var ends = new Vector2(-vertices.Colors![4 * v + 1], vertices.Colors[4 * v + 2]) / 255;
                    local.X += .001f * (ends.X + ends.Y);
                    local.Z *= 1.0001f;
                    vertex = vertex with { Position = local - origin, Uv2 = ends * local.Y };
                }
                if (palette is { Length: > 0 })
                {
                    int row = model.Lods[lod].BuildingPaletteIndex(mesh, v);
                    if (row > 0 && row < palette.Length)
                    {
                        // Linear palette colours reach 2. Both UNORM channels keep half the value.
                        var colors = palette[row];
                        Vector4 light = colors.Windows;
                        Vector3 primary = windows ? new Vector3(light.X, light.Y, light.Z) : colors.Primary;
                        uint secondary = windows ? SurfaceVertex.Pack(new Vector4(1, 1, 1, light.W))
                            : SurfaceVertex.Pack(new(colors.Secondary * .5f, 1));
                        vertex = vertex with
                        {
                            Colour0 = SurfaceVertex.Pack(new(primary * .5f, 1)),
                            Colour1 = walls ? secondary : vertex.Colour1,
                            Uv2 = new Vector2(1, 0),
                        };
                    }
                }
                built.Add(vertex);
            }
            // A shape built in the vertex stage (a wire from its template) casts no shadow: the shadow draws the mesh as stored.
            ScenePasses passes = materials[material].Material is { ShapedInVertexStage: true } or { Additive: true }
                ? ScenePasses.Main : ScenePasses.Main | ScenePasses.Shadow;
            AddPart(built, parts, indices, baseVertex, corners, material, lod - best, lod == best, passes, clockwise: true);
        }
        if (meshes.Any(item => (item.Mesh.VertexFormat & XbgVertexFormat.Skinning) != 0))
            diagnostics.Add("Skinned parts are shown in their authored pose.");
        if (materials.Any(material => material.Diffuse is null))
            diagnostics.Add("Some materials are drawn without their textures.");
        return new DrawableScene
        {
            Box = box,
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

    // Each damage stage appends another _frag_NN to the intact node's name.
    private static int FragmentRoot(string name)
    {
        const string suffix = "_frag_";
        int marker = name.IndexOf(suffix, StringComparison.OrdinalIgnoreCase);
        return marker > 0 && marker + suffix.Length < name.Length && char.IsAsciiDigit(name[marker + suffix.Length]) ? marker : -1;
    }

    private static bool IsFragment(string name, HashSet<string> nodes)
    {
        int marker = FragmentRoot(name);
        return marker > 0 && nodes.GetAlternateLookup<ReadOnlySpan<char>>().Contains(name.AsSpan(0, marker));
    }

    /// <summary>
    /// A road's low-resolution mesh (.lgfx) as a scene in world space: its vertices once, a part per material over the
    /// draws that cover the whole mesh (DogsFury's MaterialDraws). Nothing is drawn when the file has no such draws.
    /// </summary>
    public static DrawableScene ReadRoad(string name, LowResolutionRoadFile road, WatchDogsFiles files, WatchDogsShaderFiles shaders)
    {
        var diagnostics = new List<string>();
        var plain = new HashSet<string>(StringComparer.Ordinal);
        List<WatchDogsSurface> materials = [.. road.Materials.Select(hash =>
            ReadMaterial($"{hash:X8}", files.Read(hash), shaders, plain, (road.BoundsMin, road.BoundsMax), ported: true))];
        if (materials.Count == 0)
            materials.Add(WatchDogsSurface.PlainSurface(name));
        RoadVertices vertices = road.ReadVertices();
        Aabb3 box = Aabb3.Empty;
        foreach (Vector3 position in vertices.Positions)
            box = box.Merge(new Aabb3(position, position));
        Vector3 origin = box.IsEmpty ? Vector3.Zero : box.Center;
        int corners = vertices.Positions.Length;
        var built = new SceneGeometry(corners, road.Indices.Length);
        for (int v = 0; v < corners; v++)
            built.Add(new SurfaceVertex(vertices.Positions[v] - origin, Normalized(vertices.Normals[v], Vector3.UnitZ), new Vector4(1, 0, 0, 1),
                vertices.TexCoords[v], Vector2.Zero, 0xFFFFFFFF, 0xFFFFFFFF));
        var parts = new List<SurfacePart>();
        if (road.MaterialDraws() is { } draws)
        {
            foreach (RoadDraw draw in draws)
                AddPart(built, parts, road.Indices.Slice(draw.FirstIndex, draw.IndexCount), 0, corners, draw.Material, 0, true, (ScenePasses.Main | ScenePasses.Shadow),
                    clockwise: true);
        }
        else if (corners > 0)
        {
            diagnostics.Add("No list of draws covers the whole mesh, one per material; nothing is drawn.");
        }
        return Finished(name, box, origin, built, parts, materials, diagnostics);
    }

    /// <summary>Terrain in world space. Each patch has its own paint, with atlas rows along +Y.</summary>
    public static DrawableScene ReadTerrain(string name, TerrainSector sector, Vector2 corner, WatchDogsSurface[] surfaces, bool detailed)
    {
        int step = detailed ? 1 : 2;
        var materials = new List<WatchDogsSurface>();
        int side = 64 / step + 1, patches = sector.Patches.Count(patch => patch is not null);
        var positions = new Vector3[patches * side * side];
        var normals = new Vector3[positions.Length];
        Aabb3 box = Aabb3.Empty;
        int at = 0;
        for (int k = 0; k < TerrainSector.PatchCount; k++)
        {
            if (sector.Patches[k] is not { } patch)
                continue;
            // Sample across internal patch edges so the shared vertices get the same normal on both sides.
            float H(int x, int y)
            {
                if (x < 0 && k % 4 > 0 && sector.Patches[k - 1] is { } left) return left.HeightAt(63, y);
                if (x > 64 && k % 4 < 3 && sector.Patches[k + 1] is { } right) return right.HeightAt(1, y);
                if (y < 0 && k >= 4 && sector.Patches[k - 4] is { } below) return below.HeightAt(x, 63);
                if (y > 64 && k < 12 && sector.Patches[k + 4] is { } above) return above.HeightAt(x, 1);
                return patch.HeightAt(Math.Clamp(x, 0, 64), Math.Clamp(y, 0, 64));
            }
            Vector2 patchCorner = corner + new Vector2(k % 4, k / 4) * 64;
            for (int j = 0; j < side; j++)
                for (int i = 0; i < side; i++)
                {
                    int x = i * step, y = j * step;
                    float height = H(x, y);
                    // An adjacent sector may still be coarse. Keep odd boundary samples on its two-metre edges.
                    if ((x & 1) != 0 && k / 4 * 64 + y is 0 or 256)
                        height = (H(x - 1, y) + H(x + 1, y)) / 2;
                    if ((y & 1) != 0 && k % 4 * 64 + x is 0 or 256)
                        height = (H(x, y - 1) + H(x, y + 1)) / 2;
                    Vector3 position = new(patchCorner.X + x, patchCorner.Y + y, height);
                    positions[at] = position;
                    normals[at++] = Vector3.Normalize(new Vector3((H(x - 1, y) - H(x + 1, y)) / 2, (H(x, y - 1) - H(x, y + 1)) / 2, 1));
                    box = box.Merge(new Aabb3(position, position));
                }
        }
        Vector3 origin = box.IsEmpty ? Vector3.Zero : box.Center;
        var built = new SceneGeometry(positions.Length, patches * (side - 1) * (side - 1) * 6);
        at = 0;
        var parts = new List<SurfacePart>();
        for (int k = 0; k < sector.Patches.Length; k++)
        {
            if (sector.Patches[k] is not { } patch)
                continue;
            int first = built.IndexCount, start = built.VertexCount;
            int end = at + side * side;
            for (; at < end; at++)
                built.Add(new SurfaceVertex(positions[at] - origin, normals[at], new Vector4(1, 0, 0, 1),
                    (new Vector2(positions[at].X, positions[at].Y) - corner) / 256, Vector2.Zero, uint.MaxValue, uint.MaxValue));
            TerrainCells(built, patch, start, side, step);
            if (built.IndexCount == first)
                continue;
            int material = materials.IndexOf(surfaces[k]);
            if (material < 0)
            {
                material = materials.Count;
                materials.Add(surfaces[k]);
            }
            FinishPart(built, parts, first, start, built.VertexCount - start, material, 0, true, ScenePasses.Main | ScenePasses.Shadow);
        }
        return Finished(name, box, origin, built, parts, materials, []);
    }

    private static void TerrainCells(SceneGeometry built, TerrainPatch patch, int start, int side, int step)
    {
        void Quad(uint a, uint b, uint c, uint d)
        {
            var indices = built.AddIndices(6);
            (indices[0], indices[1], indices[2], indices[3], indices[4], indices[5]) = (a, b, c, a, c, d);
        }

        uint Midpoint(uint a, uint b)
        {
            var left = built[start + (int)a];
            var right = built[start + (int)b];
            uint index = (uint)(built.VertexCount - start);
            built.Add(left with
            {
                Position = (left.Position + right.Position) * .5f,
                Normal = Vector3.Normalize(left.Normal + right.Normal),
                Uv0 = (left.Uv0 + right.Uv0) * .5f,
            });
            return index;
        }

        for (int j = 0; j < side - 1; j++)
            for (int i = 0; i < side - 1; i++)
            {
                int x = i * step, y = j * step;
                uint a = (uint)(j * side + i), b = a + 1, d = a + (uint)side, c = d + 1;
                bool sw = patch.IsHole(x, y);
                if (step == 1)
                {
                    if (!sw) Quad(a, b, c, d);
                    continue;
                }
                bool se = patch.IsHole(x + 1, y), ne = patch.IsHole(x + 1, y + 1), nw = patch.IsHole(x, y + 1);
                if (sw && se && ne && nw)
                    continue;
                if (!sw && !se && !ne && !nw)
                {
                    Quad(a, b, c, d);
                    continue;
                }

                // Split only coarse cells straddling a cutout. Stay on the original
                // triangles so the new edge vertices meet unsplit neighbours.
                uint south = Midpoint(a, b), east = Midpoint(b, c), north = Midpoint(d, c), west = Midpoint(a, d);
                uint middle = Midpoint(a, c);
                if (!sw) Quad(a, south, middle, west);
                if (!se) Quad(south, b, east, middle);
                if (!ne) Quad(middle, east, c, north);
                if (!nw) Quad(west, middle, north, d);
            }
    }

    // Adds a part of triangles whose indexes count from baseVertex, over the corners vertices from there. Watch Dogs'
    // triangles face the way they turn clockwise (their normals point along cross(c - a, b - a)): turned to the viewer's
    // counter-clockwise ones when clockwise. Mirroring an axis instead reads text backwards.
    private static void AddPart(SceneGeometry built, List<SurfacePart> parts, ReadOnlySpan<ushort> indices, int baseVertex, int corners, int material,
        int lod, bool primary, ScenePasses passes, bool clockwise)
    {
        int count = indices.Length / 3 * 3;
        if (count == 0 || corners == 0)
            return;
        int first = built.IndexCount;
        Span<uint> target = built.AddIndices(count);
        for (int i = 0; i < count; i++)
            target[i] = indices[i] < corners ? indices[i] : 0u;
        if (clockwise)
            for (int i = 0; i < count; i += 3)
                (target[i + 1], target[i + 2]) = (target[i + 2], target[i + 1]);
        FinishPart(built, parts, first, baseVertex, corners, material, lod, primary, passes);
    }

    private static void FinishPart(SceneGeometry built, List<SurfacePart> parts, int first, int baseVertex, int corners, int material,
        int lod, bool primary, ScenePasses passes)
    {
        int count = built.IndexCount - first;
        (int used, Vector3 middle) = built.Used(first, count, baseVertex, corners);
        parts.Add(new SurfacePart(material, (uint)first, (uint)count, baseVertex, middle, 0, lod, "", primary, used,
            DrawableScene.CountEdges(built.Indices(first, count)), passes));
    }

    private static DrawableScene Finished(string name, Aabb3 box, Vector3 origin, SceneGeometry built, List<SurfacePart> parts,
        IReadOnlyList<WatchDogsSurface> materials, List<string> diagnostics)
    {
        if (materials.Any(material => material.Diffuse is null))
            diagnostics.Add("Some materials are drawn without their textures.");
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

    // A node name alone is ambiguous. Verify the entire candidate path against the FAT entry.
    internal static bool InFolder(XbgFile model, uint hash, string folder) =>
        model.NodeNames.Any(node => node.All(char.IsAscii) && FileHash.Compute($@"{folder}\{node}.xbg") == hash);

    // The plain program takes only DiffuseTexture1. The normal maps store X in alpha and Y in green,
    // which only the ported shaders unpack.
    private static WatchDogsSurface ReadMaterial(string path, byte[]? bytes, WatchDogsShaderFiles shaders, ISet<string> plainTypes,
        (Vector3 Min, Vector3 Max) bounds, bool ported, bool decal = false)
    {
        if (bytes is null)
            return WatchDogsSurface.PlainSurface(path);
        MaterialFile file;
        try
        {
            file = MaterialFile.Read(bytes);
        }
        catch (InvalidDataException)
        {
            return WatchDogsSurface.PlainSurface(path);
        }
        if (ported || file.Type == "WindowLight")
        {
            if (WatchDogsMaterial.From(file, shaders.Descriptor(file.Type), shaders.Texture, bounds, decal) is { } shaded)
                return WatchDogsSurface.Shaded(shaded);
            plainTypes.Add(file.Type);
        }
        // What's added over a surface (a window's light, a lamp's halo), which the plain program would draw opaque, isn't
        // drawn with it: its texture is a mask.
        if (!ported && AddedTypes.Contains(file.Type))
            return WatchDogsSurface.PlainSurface(path, added: true);
        var missing = new List<string>();
        Texture? diffuse = null;
        if (file.Find("DiffuseTexture1") is { Kind: MaterialValueKind.Texture } named && named.Text.Length > 0)
        {
            diffuse = shaders.Texture(named.Text)?.Texture;
            if (diffuse is null)
                missing.Add(named.Text);
        }
        return WatchDogsSurface.PlainSurface(path, diffuse, missing);
    }

    // The types whose surfaces are added over others' (WindowLight.cs, Dots.cs, VehicleLightHalo.cs set them so), and
    // the puddles decal over a road, which has no diffuse texture to draw opaque.
    private static readonly HashSet<string> AddedTypes = new(StringComparer.Ordinal) { "WindowLight", "Dots", "VehicleLightHalo", "DriverWaterDecal" };

    private static SurfaceVertex Vertex(XbgVertices vertices, int v, Vector3 origin)
    {
        Vector3 normal = vertices.Normals is { } normals ? Normalized(normals[v], Vector3.UnitZ) : Vector3.UnitZ;
        Vector4 tangent = new(1, 0, 0, 1);
        if (vertices.Tangents is { } tangents)
        {
            Vector3 t = Normalized(tangents[v], Vector3.UnitX);
            // The binormal's side of the tangent and normal: surface.wgsl rebuilds it as cross(T, N) · W.
            float w = vertices.Binormals is { } binormals && Vector3.Dot(Vector3.Cross(t, normal), binormals[v]) < 0 ? -1 : 1;
            tangent = new Vector4(t, w);
        }
        uint colour = vertices.Colors is { } colors
            ? colors[4 * v] | (uint)colors[4 * v + 1] << 8 | (uint)colors[4 * v + 2] << 16 | (uint)colors[4 * v + 3] << 24
            : 0xFFFFFFFF;
        return new SurfaceVertex(vertices.Positions[v] - origin, normal, tangent,
            vertices.TexCoords0?[v] ?? Vector2.Zero, vertices.TexCoords1?[v] ?? Vector2.Zero, 0xFFFFFFFF, colour);
    }

    private static Vector3 Normalized(Vector3 value, Vector3 fallback) =>
        value.LengthSquared() > 1e-8f ? Vector3.Normalize(value) : fallback;
}
