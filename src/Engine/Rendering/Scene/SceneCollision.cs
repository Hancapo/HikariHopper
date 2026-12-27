using System.Numerics;
using CommonFury.Numerics;

namespace HikariHopper.Rendering;

/// <summary>What a collision's shape is; a group is several that move as one, with none of its own.</summary>
internal enum ShapeKind { Group, Mesh, Box, Sphere, Capsule, Cylinder, Disc, Other }

/// <summary>A material some of a shape is of, and how many of its faces wear it: none for a shape without.</summary>
internal sealed record SceneSurface(string Name, int Faces);

/// <summary>One of the shapes a model collides with, as its file has it, and how it's drawn.</summary>
/// <param name="Parent">The shape or group it hangs from, by its place; -1 for none.</param>
internal sealed record SceneShape(int Parent, string Name, ShapeKind Kind)
{
    /// <summary>What it is, for a person: "Mesh, 20 triangles".</summary>
    public string Says { get; init; } = "";

    /// <summary>Whether it's one of a group's shapes, not a piece of its own that hangs from it.</summary>
    public bool Piece { get; init; }

    /// <summary>Whether it stands in for others when they're far, or while they aren't simulated: it covers them, so it's left out at first.</summary>
    public bool StandIn { get; init; }

    public Vector3 Position { get; init; }

    public Quaternion Rotation { get; init; } = Quaternion.Identity;

    public Vector3 Size { get; init; }

    /// <summary>In kilograms; none where the file has none.</summary>
    public float? Mass { get; init; }

    /// <summary>The tag and the name of the bone it moves with.</summary>
    public (int Tag, string Name)? Bone { get; init; }

    public IReadOnlyList<SceneSurface> Surfaces { get; init; } = [];

    /// <summary>Which it is of its file's shapes, for <see cref="CollisionEditing"/>; -1 for a group.</summary>
    public int Slot { get; init; } = -1;

    /// <summary>Whether the file has it on its own, with nowhere to say where it is.</summary>
    public bool Alone { get; init; }

    /// <summary>Which of <see cref="Surfaces"/> each of its triangles wears; empty when they're all of one.</summary>
    public int[] Worn { get; init; } = [];

    /// <summary>Its faces and its edges in its materials' colours, relative to the scene's origin.</summary>
    public ViewportVertex[] Faces { get; init; } = [];

    public ViewportSegment[] Edges { get; init; } = [];

    /// <summary>A mesh by what its faces are, the most first: "Mesh, 120 triangles, 2 boxes".</summary>
    public static string Mesh(IEnumerable<string> faces) => string.Join(", ", faces.GroupBy(face => face).OrderByDescending(same => same.Count()).Select(same =>
    {
        (string word, int count) = (same.Key.ToLowerInvariant(), same.Count());
        return string.Create(System.Globalization.CultureInfo.InvariantCulture, $"{count:N0} {word}{(count == 1 ? "" : word.EndsWith('x') ? "es" : "s")}");
    }).Prepend("Mesh"));

    /// <summary>It moved, turned or stretched by <paramref name="by"/>, relative to the scene's origin, without it being drawn again from its file.</summary>
    public SceneShape Moved(Matrix4x4 by)
    {
        Matrix4x4.Invert(by, out Matrix4x4 back);
        Matrix4x4 facing = Matrix4x4.Transpose(back);
        return this with
        {
            Faces = Array.ConvertAll(Faces, corner => corner with { Position = Vector3.Transform(corner.Position, by), Normal = Vector3.Normalize(Vector3.TransformNormal(corner.Normal, facing)) }),
            Edges = Array.ConvertAll(Edges, line => line with { A = Vector3.Transform(line.A, by), B = Vector3.Transform(line.B, by) }),
        };
    }

    /// <summary>It as <paramref name="mesh"/> draws it, in a scene drawn from <paramref name="origin"/>.</summary>
    public SceneShape Drawn(ViewportMesh mesh, Vector3 origin)
    {
        Vector3 move = mesh.Origin - origin;
        var places = new Dictionary<string, int>(StringComparer.Ordinal);
        for (int i = 0; i < Surfaces.Count; i++)
            places.TryAdd(Surfaces[i].Name, i);
        return this with
        {
            Worn = Surfaces.Count < 2 ? [] : [.. Enumerable.Range(0, mesh.TriangleCount).Select(face => mesh.MarkOf(face) is { } name && places.TryGetValue(name, out int at) ? at : -1)],
            Faces = [.. mesh.Vertices.Select(corner => corner with { Position = corner.Position + move })],
            Edges = [.. CollisionLines.Of(mesh).Select(line => line with { A = line.A + move, B = line.B + move })],
        };
    }
}

/// <summary>A fragment's group of shapes, which break off and swing as one: a car's door.</summary>
/// <param name="Parent">The group it hangs from, by its place; -1 for none.</param>
internal sealed record ShapeGroup(string Name, int Parent, float? Mass, (int Tag, string Name)? Bone);

/// <summary>What a drawable or a fragment collides with: its shapes, and which hang from which.</summary>
internal sealed class SceneCollision(string name, IReadOnlyList<SceneShape> shapes, Vector3 origin) : SceneTree(name, [.. shapes.Select(shape => shape.Parent)])
{
    public IReadOnlyList<SceneShape> Shapes { get; } = shapes;

    /// <summary>What changes it in its file; none for one that can only be looked at.</summary>
    public CollisionEditing? Editing { get; set; }

    /// <summary>Shapes that hang from nothing, as a drawable's do, named for what they are.</summary>
    public static SceneCollision Loose(string name, IReadOnlyList<SceneShape> shapes, Vector3 origin) => new(name, Named(shapes), origin);

    /// <summary>
    /// A fragment's shapes, each in its group: one alone in its group is the group, with its name, and those of a group
    /// with several are under it, named for what they are.
    /// </summary>
    public static SceneCollision Grouped(string name, IReadOnlyList<ShapeGroup> groups, IReadOnlyList<(int Group, SceneShape Shape)> pieces, Vector3 origin)
    {
        SceneShape[][] own = [.. groups.Select((_, g) => pieces.Where(piece => piece.Group == g).Select(piece => piece.Shape).ToArray())];
        // Where each group is in the list: after those before it, and their shapes.
        var places = new int[groups.Count];
        for (int g = 1; g < places.Length; g++)
            places[g] = places[g - 1] + 1 + (own[g - 1].Length > 1 ? own[g - 1].Length : 0);
        var shapes = new List<SceneShape>();
        for (int g = 0; g < groups.Count; g++)
        {
            ShapeGroup group = groups[g];
            int parent = group.Parent >= 0 && group.Parent < places.Length ? places[group.Parent] : -1;
            if (own[g].Length == 1)
            {
                shapes.Add(own[g][0] with { Parent = parent, Name = group.Name, Bone = own[g][0].Bone ?? group.Bone });
                continue;
            }
            shapes.Add(new SceneShape(parent, group.Name, ShapeKind.Group)
            {
                Says = own[g].Length == 0 ? "No shapes" : $"{own[g].Length} shapes", Mass = group.Mass, Bone = group.Bone,
                Surfaces = [.. own[g].SelectMany(shape => shape.Surfaces).GroupBy(surface => surface.Name)
                    .Select(same => new SceneSurface(same.Key, same.Sum(surface => surface.Faces)))],
            });
            shapes.AddRange(Named(own[g]).Select(shape => shape with { Parent = places[g], Piece = true }));
        }
        // Those in no group there is.
        shapes.AddRange(Named([.. pieces.Where(piece => piece.Group < 0 || piece.Group >= groups.Count).Select(piece => piece.Shape)]));
        return new SceneCollision(name, shapes, origin);
    }

    // By kind, numbered where there are several of one.
    private static SceneShape[] Named(IReadOnlyList<SceneShape> shapes)
    {
        var seen = new Dictionary<ShapeKind, int>();
        return [.. shapes.Select(shape =>
        {
            int number = seen[shape.Kind] = seen.GetValueOrDefault(shape.Kind) + 1;
            string kind = shape.Kind == ShapeKind.Other ? "Shape" : shape.Kind.ToString();
            return shape with { Name = shapes.Count(each => each.Kind == shape.Kind) > 1 ? $"{kind} {number}" : kind };
        })];
    }

    public override string NameOf(int item) => Shapes[item].Name;

    // Whatever shapes they are now: one made into another kind is still the same one.
    public override bool Same(SceneTree other) => other is SceneCollision collision && (Name, Count) == (other.Name, other.Count)
        && Shapes.Zip(collision.Shapes).All(pair => (pair.First.Parent, pair.First.Slot) == (pair.Second.Parent, pair.Second.Slot));

    /// <summary>What's drawn for one: itself, or for a group its shapes.</summary>
    public IEnumerable<int> Drawn(int item) => Shapes[item].Kind == ShapeKind.Group ? Under(item).Where(each => Shapes[each].Piece) : [item];

    public override Aabb3 BoxOf(int item)
    {
        Vector3 least = new(float.MaxValue), most = new(float.MinValue);
        foreach (ViewportVertex corner in Drawn(item).SelectMany(each => Shapes[each].Faces))
        {
            least = Vector3.Min(least, corner.Position);
            most = Vector3.Max(most, corner.Position);
        }
        if (least.X > most.X)
            return new Aabb3(origin + Shapes[item].Position - Vector3.One, origin + Shapes[item].Position + Vector3.One);
        var room = new Vector3(Math.Max(.05f, (most - least).Length() * .05f));
        return new Aabb3(origin + least - room, origin + most + room);
    }
}
