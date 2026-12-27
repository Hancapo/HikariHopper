using System.Numerics;
using CommonFury.Numerics;

namespace HikariHopper.Rendering;

/// <summary>
/// Skeletons as solid shapes, drawn over the model: a bone is a long faceted diamond from its joint to the next, wide
/// where it starts, so it shows which way it goes. One that ends there, as a fingertip or a car's light does, is a small
/// gem. The bone picked is in the selection's colour, and those below it in a softer one, with lines to what it hangs
/// from and what hangs from it.
/// </summary>
internal sealed class BoneShapes
{
    /// <summary>A bone of one of the skeletons.</summary>
    public readonly record struct Pick(int Skeleton, int Bone);

    internal static readonly uint Colour = ViewportMesh.Pack(122, 172, 240), Picked = ViewportMesh.Pack(209, 240, 170), Below = ViewportMesh.Pack(150, 184, 122);
    private static readonly uint Link = ViewportMesh.Pack(56, 68, 100);

    // A bone with more than these under it is a hub, as a car's chassis or a face: solid shapes to them all would hide
    // the model.
    private const int Hub = 16;

    // Shorter than this, two joints are in the same place.
    private const float Shortest = .004f;

    private const float LinkWidth = 1;

    private readonly IReadOnlyList<SceneSkeleton> skeletons;
    private readonly Vector3 origin;
    private readonly Aabb3 around;
    private readonly float size;

    /// <param name="box">The model: a bone's shape doesn't go to joints outside it, where files put helpers far away.</param>
    /// <param name="origin">What the shapes are drawn relative to: the scene's origin.</param>
    public BoneShapes(IReadOnlyList<SceneSkeleton> skeletons, Aabb3 box, Vector3 origin)
    {
        (this.skeletons, this.origin) = (skeletons, origin);
        if (box.IsEmpty)
            foreach (SceneBone bone in skeletons.SelectMany(each => each.Bones))
                box = box.IsEmpty ? new Aabb3(bone.At, bone.At) : new Aabb3(Vector3.Min(box.Minimum, bone.At), Vector3.Max(box.Maximum, bone.At));
        float radius = Math.Max(box.IsEmpty ? 0 : box.Size.Length() / 2, .1f);
        size = Math.Min(radius, 3);
        around = box.IsEmpty ? box : new Aabb3(box.Minimum - new Vector3(radius * .15f), box.Maximum + new Vector3(radius * .15f));
    }

    // A gem's size: less where bones are close, as in a hand, where they would hide one another.
    private float Gem(SceneSkeleton skeleton, int bone)
    {
        float most = size * .0095f, far = skeleton.Above(bone) is >= 0 and var above ? Vector3.Distance(skeleton.Bones[above].At, skeleton.Bones[bone].At) : 0;
        return far > Shortest ? Math.Min(most, far * .16f) : most;
    }

    /// <summary>The bones a bone's shapes go to: those that go on, or the furthest if it ends at them all.</summary>
    internal IReadOnlyList<int> Reaches(SceneSkeleton skeleton, int bone, bool picked = false)
    {
        IReadOnlyList<int> under = skeleton.Under(bone);
        if (under.Count is 0 or > Hub || skeleton.Above(bone) < 0 && under.Count > 1)
            return [];
        Vector3 from = skeleton.Bones[bone].At;
        int[] near = [.. under.Where(each => Vector3.Distance(from, skeleton.Bones[each].At) > Shortest && Inside(skeleton.Bones[each].At))];
        int[] onward = [.. near.Where(each => skeleton.Under(each).Count > 0)];
        return onward.Length > 0 || near.Length == 0 ? onward
            : picked ? near : [near.MaxBy(each => Vector3.Distance(from, skeleton.Bones[each].At))];
    }

    private bool Inside(Vector3 at) => around.IsEmpty
        || Vector3.Max(around.Minimum, at) == at && Vector3.Min(around.Maximum, at) == at;

    /// <summary>The shapes, as triangles, and the lines between the joints no shape goes between.</summary>
    public (ViewportVertex[] Shapes, ViewportSegment[] Links) Build(Pick? pick = null)
    {
        var shapes = new List<ViewportVertex>();
        var links = new List<ViewportSegment>();
        for (int s = 0; s < skeletons.Count; s++)
        {
            SceneSkeleton skeleton = skeletons[s];
            int picked = pick is { } which && which.Skeleton == s && which.Bone < skeleton.Bones.Count ? which.Bone : -1;
            HashSet<int> below = picked >= 0 ? [.. skeleton.Below(picked)] : [];
            for (int i = 0; i < skeleton.Bones.Count; i++)
            {
                Vector3 at = skeleton.Bones[i].At;
                if (!Inside(at) && i != picked)
                    continue;
                uint colour = i == picked ? Picked : below.Contains(i) ? Below : Colour;
                IReadOnlyList<int> reaches = Reaches(skeleton, i, i == picked);
                foreach (int to in reaches)
                    Diamond(shapes, at - origin, skeleton.Bones[to].At - origin, colour, i == picked ? 1.35f : 1);
                if (reaches.Count == 0)
                    Octahedron(shapes, at - origin, Gem(skeleton, i) * (i == picked ? 1.8f : 1), colour);
                foreach (int to in skeleton.Under(i))
                    if (!reaches.Contains(to) && Inside(skeleton.Bones[to].At) && Vector3.Distance(at, skeleton.Bones[to].At) > Shortest)
                        links.Add(new ViewportSegment(at - origin, skeleton.Bones[to].At - origin, i == picked || to == picked ? Below : Link, LinkWidth));
            }
        }
        return ([.. shapes], [.. links]);
    }

    /// <summary>
    /// The bone a ray from the scene meets, or passes within a few pixels of: shapes are thin from afar. The one it
    /// passes nearest to.
    /// </summary>
    public Pick? At(Vector3 from, Vector3 direction)
    {
        direction = Vector3.Normalize(direction);
        Pick? found = null;
        float best = 1;
        for (int s = 0; s < skeletons.Count; s++)
        {
            SceneSkeleton skeleton = skeletons[s];
            for (int i = 0; i < skeleton.Bones.Count; i++)
            {
                Vector3 at = skeleton.Bones[i].At;
                if (!Inside(at))
                    continue;
                IReadOnlyList<int> reaches = Reaches(skeleton, i);
                if (reaches.Count == 0)
                    Try(at, at, Gem(skeleton, i));
                foreach (int to in reaches)
                    Try(at, skeleton.Bones[to].At, Width(Vector3.Distance(at, skeleton.Bones[to].At)));

                void Try(Vector3 a, Vector3 b, float width)
                {
                    (float off, float along) = Miss(from, direction, a, b);
                    // How far off, against how far is still a click on it.
                    float share = off / Math.Max(width, along * .009f);
                    if (along > 0 && share < best)
                        (best, found) = (share, new Pick(s, i));
                }
            }
        }
        return found;
    }

    private float Width(float length) => Math.Clamp(length * .095f, size * .0055f, Math.Min(size, 1.2f) * .025f);

    // How near a ray passes to a line between two points, and how far along the ray that is.
    private static (float Off, float Along) Miss(Vector3 from, Vector3 direction, Vector3 a, Vector3 b)
    {
        Vector3 side = b - a, back = a - from;
        float length = side.LengthSquared(), slant = Vector3.Dot(side, direction), square = length - slant * slant;
        float t = length < 1e-12f ? 0 : square < 1e-9f * length ? 0
            : Math.Clamp((slant * Vector3.Dot(back, direction) - Vector3.Dot(back, side)) / square, 0, 1);
        Vector3 at = a + side * t - from;
        float along = Vector3.Dot(at, direction);
        return ((at - direction * along).Length(), along);
    }

    private void Diamond(List<ViewportVertex> into, Vector3 from, Vector3 to, uint colour, float wide)
    {
        Vector3 along = to - from;
        float length = along.Length(), width = Width(length) * wide;
        along /= length;
        Vector3 side = Vector3.Normalize(Vector3.Cross(along, MathF.Abs(along.Z) < .9f ? Vector3.UnitZ : Vector3.UnitX)), up = Vector3.Cross(along, side);
        Vector3 middle = from + along * Math.Min(length * .18f, width * 1.6f);
        Eight(into, from, to, [middle + side * width, middle + up * width, middle - side * width, middle - up * width], colour);
    }

    private static void Octahedron(List<ViewportVertex> into, Vector3 at, float size, uint colour) =>
        Eight(into, at - Vector3.UnitZ * size, at + Vector3.UnitZ * size,
            [at + Vector3.UnitX * size, at + Vector3.UnitY * size, at - Vector3.UnitX * size, at - Vector3.UnitY * size], colour);

    // The eight faces between two ends and the ring round them, each facing out.
    private static void Eight(List<ViewportVertex> into, Vector3 start, Vector3 end, ReadOnlySpan<Vector3> ring, uint colour)
    {
        Vector3 middle = (ring[0] + ring[2]) / 2;
        for (int i = 0; i < 4; i++)
        {
            Face(start, ring[i], ring[(i + 1) % 4]);
            Face(end, ring[(i + 1) % 4], ring[i]);
        }

        void Face(Vector3 a, Vector3 b, Vector3 c)
        {
            Vector3 normal = Vector3.Normalize(Vector3.Cross(b - a, c - a));
            if (Vector3.Dot(normal, (a + b + c) / 3 - middle) < 0)
                (normal, b, c) = (-normal, c, b);
            into.Add(new ViewportVertex(a, normal, colour));
            into.Add(new ViewportVertex(b, normal, colour));
            into.Add(new ViewportVertex(c, normal, colour));
        }
    }
}
