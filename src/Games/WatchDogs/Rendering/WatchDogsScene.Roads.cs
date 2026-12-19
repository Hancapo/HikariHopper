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
            if (!profiles.TryGetValue(strip.Profile, out var profile))
                continue;
            float reach = profile.Origin(strip).Length() + 2;
            foreach (var point in strip.Knots.Span)
            {
                min = Vector3.Min(min, point.Position - new Vector3(reach));
                max = Vector3.Max(max, point.Position + new Vector3(reach));
            }
        }
        return (min, max);
    }

    /// <summary>Draws with local indices in the .hgfx buffers, including spline paint and curbs.</summary>
    public static DrawableScene ReadDetailedRoad(string name, HighResolutionRoadFile road, WatchDogsFiles files, WatchDogsShaderFiles shaders, string? path)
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
                Slot(draw.Material, false), 0, true, ScenePasses.Main, clockwise: true);

        var profiles = files.RoadProfiles;
        bool hasPaint = road.Splines.Any(s => profiles.TryGetValue(s.Profile, out var profile) && !profile.IsCurb);
        TriangleBvh? pavement = hasPaint ? Pavement(path, files) : null;
        foreach (var group in road.Splines.Where(s => profiles.ContainsKey(s.Profile)).GroupBy(s => (s.Material, profiles[s.Profile].IsCurb)))
        {
            int first = built.VertexCount, start = built.IndexCount;
            foreach (var strip in group)
                AddStrip(strip, profiles[strip.Profile], box.Center, built, first, pavement);
            if (built.IndexCount > start)
                FinishPart(built, parts, start, first, built.VertexCount - first, Slot(group.Key.Material, !group.Key.IsCurb), 0, true, ScenePasses.Main);
        }
        return Finished(name, box, box.Center, built, parts, materials, []);
    }

    // Project paint onto the same road bed used to fill the gaps between the explicit junction meshes.
    private static TriangleBvh? Pavement(string? path, WatchDogsFiles files)
    {
        if (path is null || files.Read(Path.ChangeExtension(path, ".lgfx")) is not { } bytes)
            return null;
        try
        {
            var road = LowResolutionRoadFile.Read(bytes);
            if (road.Indices.IsEmpty)
                return null;
            var indices = new int[road.Indices.Length];
            for (int i = 0; i < indices.Length; i++)
                indices[i] = road.Indices[i];
            return new TriangleBvh(road.ReadVertices().Positions, indices);
        }
        catch (InvalidDataException)
        {
            return null;
        }
    }

    // Sweep the cross-section along the spline. Follow the road's
    // control frames and accumulated distance so adjacent pieces keep the same dash phase.
    private static void AddStrip(RoadSpline strip, RoadProfile profile, Vector3 origin, SceneGeometry built, int first, TriangleBvh? pavement)
    {
        var knots = strip.Knots.Span;
        Vector2 offset = profile.Origin(strip);
        float sign = profile.Mirror ? -1 : 1;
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
            if (oriented && profile.IsCurb)
            {
                // A tight corner can turn through 90 degrees in less than two metres.
                float turn = 2 * MathF.Acos(Math.Min(1, Math.Abs(Quaternion.Dot(start, end))));
                steps = Math.Max(steps, (int)MathF.Ceiling(turn * (to - from) / (MathF.PI / 18)));
            }
            for (int j = previous < 0 ? 0 : 1; j <= steps; j++)
            {
                float t = float.Lerp(from, to, (float)j / steps);
                Vector3 center = Vector3.Lerp(a.Position, b.Position, t);
                Vector3 normal = Vector3.UnitZ, right = Normalized(Vector3.Cross(delta, normal), Vector3.UnitX);
                if (oriented)
                {
                    Quaternion rotation = Quaternion.Slerp(start, end, t);
                    right = Vector3.Transform(Vector3.UnitX, rotation);
                    normal = Vector3.Transform(Vector3.UnitZ, rotation);
                    Vector3 t0 = length * Vector3.Transform(Vector3.UnitY, start);
                    Vector3 t1 = length * Vector3.Transform(Vector3.UnitY, end);
                    center += t * (1 - t) * ((1 - t) * (t0 - delta) - t * (t1 - delta));
                }
                float distance = float.Lerp(a.Distance, b.Distance, t);
                int current = built.VertexCount - first;
                foreach (var point in profile.Section)
                {
                    Vector3 position = center + right * (offset.X + sign * point.Position.X) + normal * (offset.Y + point.Position.Y);
                    Vector3 face = normal, tangent = right;
                    float handedness = sign;
                    if (profile.IsCurb)
                    {
                        face = Normalized(right * (sign * point.Normal.X) + normal * point.Normal.Y, normal);
                        // On most curb shapes U decreases along the road.
                        float direction = point.UvRate.X < 0 ? -1 : 1;
                        tangent = direction * Vector3.Cross(normal, right);
                        handedness *= direction;
                        position += face * .004f;
                    }
                    else
                    {
                        // Only project paint. Flattening curbs here would erase the raised lip.
                        if (pavement is not null && pavement.Raycast(position + Vector3.UnitZ * .5f, -Vector3.UnitZ, 1, out var hit))
                            position.Z += .5f - hit.Distance;
                        position += normal * .012f;
                    }
                    built.Add(new SurfaceVertex(position - origin, face, new Vector4(tangent, handedness), point.Uv + distance * point.UvRate,
                        Vector2.Zero, uint.MaxValue, uint.MaxValue));
                }
                if (previous >= 0)
                {
                    Span<uint> indices = built.AddIndices(6 * profile.Edges.Length);
                    foreach (var edge in profile.Edges)
                    {
                        var (edgeStart, edgeEnd) = profile.Mirror ? (edge.B, edge.A) : (edge.A, edge.B);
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
