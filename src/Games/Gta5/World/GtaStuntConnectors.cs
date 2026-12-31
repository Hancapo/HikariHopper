using System.Numerics;
using HikariHopper.Rendering;
using HikariHopper.Rendering.World;

namespace HikariHopper.Games.Gta5.World;

/// <summary>Find the end caps of Cunning Stunts pieces in the drawable's own coordinates, once on the streaming worker.</summary>
internal static class GtaStuntConnectors
{
    private const string Stunt = "stt_prop_stunt_";
    private const string Track = "stt_prop_track_";

    public static bool MayConnect(string name) =>
        name.StartsWith(Track, StringComparison.OrdinalIgnoreCase) || name.StartsWith(Stunt, StringComparison.OrdinalIgnoreCase);

    public static WorldConnector[] Find(string name, DrawableScene scene)
    {
        bool track = name.StartsWith(Track, StringComparison.OrdinalIgnoreCase);
        if (!MayConnect(name))
            return [];
        string prefix = track ? Track : Stunt;
        string piece = name[prefix.Length..].ToLowerInvariant();
        bool tube = piece.StartsWith("tube_", StringComparison.Ordinal);
        if (!track && !tube && !piece.StartsWith("track_", StringComparison.Ordinal) && piece is not ("jump15" or "jump30" or "jump45"))
            return [];

        List<WorldConnector> ends = [];
        if (track)
            FindCaps(scene, ends, Profile.ThinRoad);
        else if (!tube)
            FindCaps(scene, ends, Profile.StuntRoad);
        if (tube)
        {
            FindCaps(scene, ends, Profile.Tube);
            // Track tubes join a road to a round mouth. Some have the deeper stunt deck.
            if (track && !ends.Any(end => end.Kind == ConnectorKind.Track))
                FindCaps(scene, ends, Profile.StuntRoad);
        }

        // Exclude inner jump lips, internal transition ends and the inner sleeve of a booster.
        return [.. ends.Where(e => !ends.Any(other => Vector3.Dot(other.Center - e.Center, e.Out) > .1f))
            .OrderBy(end => tube || track ? end.Out.X : end.Out.Y)
            .Select(end => end.Kind == ConnectorKind.Tube ? end : FollowRoad(scene, end))];
    }

    private enum Profile { Tube, ThinRoad, StuntRoad }

    private static void FindCaps(DrawableScene scene, List<WorldConnector> ends, Profile profile)
    {
        bool tube = profile == Profile.Tube;
        foreach (SurfacePart part in scene.Parts)
        {
            if (!part.Primary || !part.Shown)
                continue;
            Vector3 At(int i) => scene.Vertices[part.BaseVertex + scene.Indices[part.FirstIndex + i]].Position + scene.Origin;
            List<Cap> caps = [];
            for (int i = 0; i + 2 < part.IndexCount; i += 3)
            {
                Vector3 a = At(i), b = At(i + 1), c = At(i + 2);
                Vector3 normal = Vector3.Normalize(Vector3.Cross(b - a, c - a));
                if (!(MathF.Abs(normal.Z) < .025f))
                    continue;
                // The road has a thin vertical fascia below the driving surface. Exclude its kerb and
                // the skirt which, on some models, reaches a hundred metres below the road.
                float height = Math.Max(a.Z, Math.Max(b.Z, c.Z)) - Math.Min(a.Z, Math.Min(b.Z, c.Z));
                if (profile == Profile.ThinRoad && height is not (> .08f and < .12f) ||
                    profile == Profile.StuntRoad && height is not (> .45f and < .9f))
                    continue;
                Vector3 outward = Vector3.Normalize(normal with { Z = 0 });
                // A narrow triangle's quantised vertices can give a poor normal. Allow for the error
                // across the whole end, then recover the direction from its two furthest vertices.
                Cap? cap = caps.Find(face => Vector3.Dot(face.Out, outward) > .9999f
                    && Math.Abs(Vector3.Dot(a - face.Origin, face.Out)) < (tube ? .05f : .3f));
                if (cap is null)
                    caps.Add(cap = new Cap(a, outward));
                cap.Points.Add(a);
                cap.Points.Add(b);
                cap.Points.Add(c);
            }

            foreach (Cap cap in caps)
            {
                if (cap.Points.Count < 6)
                    continue;
                // The same rings run right through tubes. Only an outermost one can be a mouth.
                if (tube && caps.Any(other => Vector3.Dot(other.Origin - cap.Origin, cap.Out) > .12f))
                    continue;
                Vector3 across = Vector3.Cross(cap.Out, Vector3.UnitZ);
                float Along(Vector3 point) => Vector3.Dot(point, across);
                Vector3[] sorted = [.. cap.Points.OrderBy(Along)];
                // A U-turn has two openings facing the same way in the same plane.
                for (int start = 0, i = 1; i <= sorted.Length; i++)
                {
                    if (i < sorted.Length && Along(sorted[i]) - Along(sorted[i - 1]) < 18)
                        continue;
                    Vector3[] face = sorted[start..i];
                    start = i;
                    float width = Along(face[^1]) - Along(face[0]);
                    float top = face.Max(p => p.Z), bottom = face.Min(p => p.Z);
                    // The thin deck spans about 16.94 m between kerbs, or 14.65 m on the narrow
                    // side of a link. Keep that width for matching, excluding the blue shoulders.
                    bool matches = profile switch
                    {
                        Profile.ThinRoad => width is >= 14.5f and <= 17.1f && top - bottom < .13f && face.Count(p => p.Z > top - .02f) >= 5,
                        Profile.StuntRoad => width is >= 13 and <= 28 && top - bottom <= .85f && face.Count(p => p.Z > top - .08f) >= 8,
                        _ => width >= 22 && Math.Abs(width - (top - bottom)) < .1f,
                    };
                    if (!matches)
                        continue;
                    Vector3 outward = Vector3.Normalize(Vector3.Cross(Vector3.UnitZ, face[^1] - face[0]));
                    Vector3 centre = (face[0] + face[^1]) * .5f;
                    centre.Z = tube ? (top + bottom) * .5f : top;
                    if (!ends.Any(end => Vector3.DistanceSquared(end.Center, centre) < .01f))
                        ends.Add(new(tube ? ConnectorKind.Tube : ConnectorKind.Track, centre, outward, Vector3.UnitZ, width));
                }
            }
        }
    }

    // A ramp's end cap is vertical even where the road climbs. Use the driving surface at the
    // middle of the seam to recover its pitch, keeping the cross-track edge fixed.
    private static WorldConnector FollowRoad(DrawableScene scene, WorldConnector end)
    {
        Vector3 across = Vector3.Cross(end.Out, end.Up);
        foreach (SurfacePart part in scene.Parts)
        {
            if (!part.Primary || !part.Shown)
                continue;
            Vector3 Offset(int i) => scene.Vertices[part.BaseVertex + scene.Indices[part.FirstIndex + i]].Position + scene.Origin - end.Center;
            bool AtEnd(Vector3 p) => Math.Abs(p.Z) < .06f && Math.Abs(Vector3.Dot(p, end.Out)) < .06f;
            for (int i = 0; i + 2 < part.IndexCount; i += 3)
            {
                Vector3 a = Offset(i), b = Offset(i + 1), c = Offset(i + 2);
                if (!AtEnd(a))
                    (a, b, c) = (b, c, a);
                else if (!AtEnd(b))
                    (b, c) = (c, b);
                if (!AtEnd(a) || !AtEnd(b) || Vector3.Dot(a, across) * Vector3.Dot(b, across) > 0)
                    continue;
                float run = -Vector3.Dot(c - a, end.Out);
                if (run < .2f)
                    continue;
                float rise = a.Z - c.Z;
                if (Math.Abs(rise) < .002f * run)
                    return end;
                Vector3 along = Vector3.Normalize(end.Out * run + end.Up * rise);
                return end with { Out = along, Up = Vector3.Cross(across, along) };
            }
        }
        return end;
    }

    private sealed class Cap(Vector3 origin, Vector3 outward)
    {
        public Vector3 Origin => origin;
        public Vector3 Out => outward;
        public HashSet<Vector3> Points { get; } = [];
    }
}
