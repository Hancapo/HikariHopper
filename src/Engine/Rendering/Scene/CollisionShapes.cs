using System.Numerics;

namespace HikariHopper.Rendering;

/// <summary>
/// A model's collisions as they're drawn over it: lines in their materials' colours, with the one picked in the
/// selection's colour, its faces filled.
/// </summary>
internal sealed class CollisionShapes(IReadOnlyList<SceneCollision> collisions, Vector3 origin)
{
    private const float PickedWidth = 2;

    /// <summary>The lines of all but those <paramref name="hidden"/>, and the picked one's faces. One picked shows though it's hidden.</summary>
    public (ViewportVertex[] Faces, ViewportSegment[] Lines) Build(IReadOnlySet<ScenePick> hidden, ScenePick? pick = null)
    {
        HashSet<int> picked = pick is { } one && one.Tree < collisions.Count ? [.. collisions[one.Tree].Drawn(one.Item)] : [];
        var lines = new List<ViewportSegment>();
        var lit = new List<ViewportSegment>();
        for (int c = 0; c < collisions.Count; c++)
            for (int i = 0; i < collisions[c].Count; i++)
                if (c == pick?.Tree && picked.Contains(i))
                    lit.AddRange(collisions[c].Shapes[i].Edges.Select(line => line with { Colour = BoneShapes.Picked, Width = PickedWidth }));
                else if (!hidden.Contains(new ScenePick(c, i)))
                    lines.AddRange(collisions[c].Shapes[i].Edges);
        // The fill has no edges of its own: the lines are over it.
        return ([.. picked.Order().SelectMany(i => collisions[pick!.Value.Tree].Shapes[i].Faces).Select(corner => corner with { Colour = BoneShapes.Picked & 0x00FFFFFF })],
            [.. lines, .. lit]);
    }

    /// <summary>The shape a ray from the scene meets first, of those that show.</summary>
    public ScenePick? At(Vector3 from, Vector3 direction, IReadOnlySet<ScenePick> hidden)
    {
        from -= origin;
        ScenePick? found = null;
        float best = float.MaxValue;
        for (int c = 0; c < collisions.Count; c++)
            for (int i = 0; i < collisions[c].Count; i++)
            {
                if (hidden.Contains(new ScenePick(c, i)))
                    continue;
                ViewportVertex[] faces = collisions[c].Shapes[i].Faces;
                for (int at = 0; at + 2 < faces.Length; at += 3)
                    if (PartVisibility.Hit(from, direction, faces[at].Position, faces[at + 1].Position, faces[at + 2].Position) is { } far && far < best)
                        (best, found) = (far, new ScenePick(c, i));
            }
        return found;
    }
}
