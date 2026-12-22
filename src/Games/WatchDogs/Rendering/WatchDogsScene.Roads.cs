using System.Numerics;
using CommonFury.Geometry;
using CommonFury.Numerics;
using DogsFury.Worlds;
using HikariHopper.Rendering;

namespace HikariHopper.Games.WatchDogs;

internal static partial class WatchDogsScene
{
    internal static (Vector3 Min, Vector3 Max) RoadBounds(HighResolutionRoadFile road, IReadOnlyDictionary<uint, RoadProfile> profiles)
    {
        Vector3 min = road.Draws.Count > 0 ? road.BoundsMin : new(float.PositiveInfinity);
        Vector3 max = road.Draws.Count > 0 ? road.BoundsMax : new(float.NegativeInfinity);
        foreach (var strip in road.Splines)
        {
            if (!profiles.TryGetValue(strip.Profile, out var profile) || profile.IsOverlay)
                continue;
            float width = 0;
            foreach (var vertex in profile.Section)
                width = Math.Max(width, vertex.Position.LengthSquared());
            float reach = profile.Origin(strip).Length() + MathF.Sqrt(width) + 2;
            foreach (var point in strip.Knots.Span[(int)strip.Start..((int)MathF.Ceiling(strip.End) + 1)])
            {
                min = Vector3.Min(min, point.Position - new Vector3(reach));
                max = Vector3.Max(max, point.Position + new Vector3(reach));
            }
        }
        return (min, max);
    }

    /// <summary>Explicit junctions and swept road surfaces, with the markings laid over them.</summary>
    public static DrawableScene ReadDetailedRoad(string name, HighResolutionRoadFile road, WatchDogsFiles files, WatchDogsShaderFiles shaders)
    {
        var (min, max) = RoadBounds(road, files.RoadProfiles);
        var box = new Aabb3(min, max);
        var vertices = road.Vertices;
        var built = new SceneGeometry(vertices.Positions.Length, road.Indices.Length);
        for (int i = 0; i < vertices.Positions.Length; i++)
            built.Add(new SurfaceVertex(vertices.Positions[i] - box.Center, Normalized(vertices.Normals[i], Vector3.UnitZ),
                new Vector4(Normalized(road.Tangents[i], Vector3.UnitX), 1), vertices.TexCoords[i], Vector2.Zero, uint.MaxValue, uint.MaxValue));

        var plain = new HashSet<string>();
        var materials = new List<WatchDogsSurface>();
        var slots = new Dictionary<(uint Hash, bool Paint), int>();
        int Slot(uint hash, bool paint)
        {
            if (!slots.TryGetValue((hash, paint), out int slot))
            {
                slots[(hash, paint)] = slot = materials.Count;
                materials.Add(ReadMaterial($"{hash:X8}", files.Read(hash), shaders, plain, (min, max), ported: true, decal: paint));
            }
            return slot;
        }

        var parts = new List<SurfacePart>();
        foreach (RoadMeshDraw draw in road.Draws)
            AddPart(built, parts, road.Indices.AsSpan(draw.FirstIndex, draw.IndexCount), draw.FirstVertex, draw.VertexCount,
                Slot(draw.Material, false), 0, true, ScenePasses.Main | ScenePasses.Shadow, clockwise: true);

        var profiles = files.RoadProfiles;
        TriangleBvh? pavement = null;
        foreach (var group in road.Splines.Where(s => profiles.TryGetValue(s.Profile, out var profile) && !profile.IsOverlay)
            .GroupBy(s => (s.Material, profiles[s.Profile].IsMarking)).OrderBy(g => g.Key.IsMarking))
        {
            if (group.Key.IsMarking)
                pavement ??= Pavement(built, parts, box.Center);
            int first = built.VertexCount, start = built.IndexCount;
            foreach (var strip in group)
                AddStrip(strip, profiles[strip.Profile], box.Center, built, first, pavement);
            if (built.IndexCount > start)
                FinishPart(built, parts, start, first, built.VertexCount - first, Slot(group.Key.Material, group.Key.IsMarking), 0, true,
                    group.Key.IsMarking ? ScenePasses.Main : ScenePasses.Main | ScenePasses.Shadow);
        }
        return Finished(name, box, box.Center, built, parts, materials, []);
    }

    // Project onto the geometry being drawn. A coarse road can cut across a bend by several metres.
    private static TriangleBvh Pavement(SceneGeometry built, List<SurfacePart> parts, Vector3 origin)
    {
        var positions = new Vector3[built.VertexCount];
        for (int i = 0; i < positions.Length; i++)
            positions[i] = built[i].Position + origin;
        var indices = new int[built.IndexCount];
        foreach (var part in parts)
        {
            int first = (int)part.FirstIndex;
            var local = built.Indices(first, (int)part.IndexCount);
            for (int i = 0; i < local.Length; i++)
                indices[first + i] = part.BaseVertex + (int)local[i];
        }
        return new TriangleBvh(positions, indices);
    }

    // A plaza corner stores the outgoing and incoming headings. Intersect the two
    // offset edges so neighbouring strips share an endpoint even at right angles.
    private static Vector3 Miter(Vector4 frame, Vector3 right)
    {
        var outgoing = new Vector3(MathF.Cos(frame.Y), MathF.Sin(frame.Y), 0);
        var incoming = new Vector3(MathF.Cos(frame.W), MathF.Sin(frame.W), 0);
        float scale = 1 + Vector3.Dot(incoming, outgoing);
        if (scale < .125f || Math.Max(Vector3.Dot(outgoing, right), Vector3.Dot(incoming, right)) < .99f)
            return right;
        return (incoming + outgoing) / scale;
    }

    // A sidewalk wider than the bend would fold back over itself. Intersect its
    // two back edges and extend the curb tangents until they meet that section.
    private static (float Before, float After, Vector3 Back, float Width) SidewalkCorner(RoadProfile profile,
        Vector3 origin, Vector3 delta, Quaternion first, Quaternion last)
    {
        Vector3 start = Vector3.Transform(Vector3.UnitX, first), end = Vector3.Transform(Vector3.UnitX, last);
        float turn = Vector3.Cross(start, end).Z;
        if (turn < .25f)
            return default;
        float width = -profile.Section.Min(p => p.Position.X);
        if (width <= 0)
            return default;
        var span = delta + width * (start - end);
        float before = -Vector3.Dot(span, end) / turn;
        float after = Vector3.Dot(span, start) / turn;
        if (before <= 0 || after <= 0 || Math.Max(before, after) >= 2 * width)
            return default;
        var back = origin - before * Vector3.Transform(Vector3.UnitY, first) - width * start;
        return (before, after, back, width);
    }

    // Sweep the cross-section along the spline. Follow the road's
    // control frames and accumulated distance so adjacent pieces keep the same dash phase.
    private static void AddStrip(RoadSpline strip, RoadProfile profile, Vector3 origin, SceneGeometry built, int first, TriangleBvh? pavement)
    {
        var knots = strip.Knots.Span;
        Vector2 offset = profile.Origin(strip);
        bool mirror = profile.Mirror != strip.Reversed;
        float sign = mirror ? -1 : 1;
        int previous = -1;
        for (int i = (int)strip.Start; i < strip.End; i++)
        {
            var a = knots[i];
            var b = knots[i + 1];
            Vector3 delta = b.Position - a.Position;
            float length = delta.Length();
            if (length < .001f)
                continue;
            float from = Math.Max(0, strip.Start - i), to = Math.Min(1, strip.End - i);
            int steps = Math.Clamp((int)MathF.Ceiling(length * (to - from) / 2), 1, 64);
            bool oriented = Math.Abs(a.Frame.LengthSquared() - 1) < .01f && Math.Abs(b.Frame.LengthSquared() - 1) < .01f;
            var start = new Quaternion(a.Frame.X, a.Frame.Y, a.Frame.Z, a.Frame.W);
            var end = new Quaternion(b.Frame.X, b.Frame.Y, b.Frame.Z, b.Frame.W);
            var lateral = Normalized(Vector3.Cross(delta, Vector3.UnitZ), Vector3.UnitX);
            var startOffset = oriented ? lateral : Miter(a.Frame, lateral);
            var endOffset = oriented ? lateral : Miter(b.Frame, lateral);
            if (oriented)
            {
                // A tight corner can turn through 90 degrees in less than two metres.
                float turn = 2 * MathF.Acos(Math.Min(1, Math.Abs(Quaternion.Dot(start, end))));
                steps = Math.Max(steps, (int)MathF.Ceiling(turn * (to - from) / (MathF.PI / 18)));
            }
            var corner = strip.IsConnector && oriented && !profile.IsCurb && !profile.IsMarking && !mirror && from == 0 && to == 1
                ? SidewalkCorner(profile, a.Position, delta, start, end)
                : default;
            int extraSteps = corner.Width > 0 ? 1 : 0;
            for (int j = previous >= 0 ? 1 : -extraSteps; j <= steps + extraSteps; j++)
            {
                float t = float.Lerp(from, to, Math.Clamp((float)j / steps, 0, 1));
                Vector3 center = Vector3.Lerp(a.Position, b.Position, t);
                Vector3 normal = Vector3.UnitZ, right = lateral;
                if (oriented)
                {
                    Quaternion rotation = Quaternion.Slerp(start, end, t);
                    right = Vector3.Transform(Vector3.UnitX, rotation);
                    normal = Vector3.Transform(Vector3.UnitZ, rotation);
                    Vector3 t0 = (a.Outgoing > 0 ? a.Outgoing : length) * Vector3.Transform(Vector3.UnitY, start);
                    Vector3 t1 = (b.Incoming > 0 ? b.Incoming : length) * Vector3.Transform(Vector3.UnitY, end);
                    center += t * (1 - t) * ((1 - t) * (t0 - delta) - t * (t1 - delta));
                }
                float distance = float.Lerp(a.Distance, b.Distance, t);
                var across = oriented ? right : Vector3.Lerp(startOffset, endOffset, t);
                if (corner.Width > 0)
                {
                    float extra = j < 0 ? -corner.Before : j > steps ? corner.After : 0;
                    center += extra * Vector3.Cross(normal, right);
                    distance += extra;
                    across = (center - corner.Back) / corner.Width;
                }
                int current = built.VertexCount - first;
                foreach (var point in profile.Section)
                {
                    Vector2 rate = profile.IsSidewalk ? profile.Tiling : point.UvRate;
                    Vector3 position = center + across * (offset.X + sign * point.Position.X) + normal * (offset.Y + point.Position.Y);
                    Vector3 face = normal, tangent = right;
                    float handedness = sign;
                    if (!profile.IsMarking)
                    {
                        face = Normalized(right * (sign * point.Normal.X) + normal * point.Normal.Y, normal);
                        Vector3 along = Vector3.Cross(normal, right);
                        if (Math.Abs(rate.X) > Math.Abs(rate.Y))
                        {
                            float direction = rate.X < 0 ? -1 : 1;
                            tangent = direction * along;
                            handedness *= direction;
                        }
                        else
                            tangent = sign * Vector3.Cross(along, face);
                        if (profile.IsCurb)
                            position += face * .004f;
                    }
                    else
                    {
                        // Only project paint. Flattening curbs here would erase the raised lip.
                        if (pavement is not null && pavement.Raycast(position + Vector3.UnitZ * .5f, -Vector3.UnitZ, 1, out var hit))
                            position.Z += .5f - hit.Distance;
                        position += normal * .012f;
                    }
                    // Sidewalks tile from the spline origin. Keep the coordinate across
                    // the strip fixed so the paving joints stay aligned on both edges.
                    Vector2 uv = distance * rate;
                    if (!profile.IsSidewalk)
                        uv += point.Uv;
                    else if (rate.X != 0)
                        uv.Y = point.Uv.Y;
                    else
                        uv.X = point.Uv.X;
                    built.Add(new SurfaceVertex(position - origin, face, new Vector4(tangent, handedness), uv,
                        Vector2.Zero, uint.MaxValue, uint.MaxValue));
                }
                if (previous >= 0)
                {
                    Span<uint> indices = built.AddIndices(6 * profile.Edges.Length);
                    foreach (var edge in profile.Edges)
                    {
                        var (edgeStart, edgeEnd) = mirror ? (edge.B, edge.A) : (edge.A, edge.B);
                        indices[0] = (uint)(previous + edgeStart);
                        indices[1] = indices[4] = (uint)(previous + edgeEnd);
                        indices[2] = indices[3] = (uint)(current + edgeStart);
                        indices[5] = (uint)(current + edgeEnd);
                        indices = indices[6..];
                    }
                }
                previous = current;
            }
        }
    }
}
