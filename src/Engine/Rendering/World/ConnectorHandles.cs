using System.Numerics;
using HikariHopper.Rendering.World;
using static HikariHopper.Rendering.GizmoShapes;

namespace HikariHopper.Rendering;

/// <summary>Screen-space pick handles for the open ends of the pieces in view, including empty tube mouths.</summary>
internal sealed class ConnectorHandles
{
    private const float ReachPixels = 18;
    private readonly List<WorldConnector> visible = [];
    private readonly HashSet<int> occupied = [];
    internal readonly List<WorldConnector> Candidates = [];
    internal WorldConnector? Target { get; private set; }
    internal bool Shown => visible.Count > 0;

    public void Clear()
    {
        visible.Clear();
        Target = null;
    }

    public void Update(OrbitCamera camera, int width, int height, Vector2 pointer, WorldConnector[] ends, WorldConnector? follow)
    {
        Clear();
        bool following = follow.HasValue;
        // Paired ends disappear together. Sort along X so only neighbours need a distance test.
        occupied.Clear();
        Candidates.Sort(static (a, b) => a.Center.X.CompareTo(b.Center.X));
        for (int i = 0; i < Candidates.Count; i++)
        {
            WorldConnector a = Candidates[i];
            for (int j = i + 1; j < Candidates.Count && Candidates[j].Center.X - a.Center.X < .05f; j++)
            {
                WorldConnector b = Candidates[j];
                if (a.Meets(b))
                {
                    occupied.Add(i);
                    occupied.Add(j);
                }
            }
        }

        var project = Projector(camera, width, height);
        float nearest = ReachPixels * ReachPixels, depth = float.PositiveInfinity;
        for (int i = 0; i < Candidates.Count; i++)
        {
            var end = Candidates[i];
            // Don't extend a chain through an exit already joined to another piece.
            if (follow is { } exit && end.Meets(exit))
                follow = null;
            if (occupied.Contains(i) || !Fits(ends, end) || project(end.Center) is not { } at ||
                at.X < 0 || at.X > width || at.Y < 0 || at.Y > height)
                continue;
            // A distant opening smaller than the handle itself isn't useful for building.
            float pixel = LengthAt(end.Center, camera, height) / ScreenLength;
            if (end.Width < 12 * pixel)
                continue;
            visible.Add(end);
            float distance = Vector2.DistanceSquared(pointer, at);
            float away = Vector3.DistanceSquared(camera.Eye, end.Center);
            if (!following && (distance < nearest || distance == nearest && away < depth))
            {
                nearest = distance;
                depth = away;
                Target = end;
            }
        }
        // A new copy can be placed before the streamer has drawn the previous one.
        if (follow is { } next && Fits(ends, next))
        {
            Target = next;
            if (!visible.Contains(next))
                visible.Add(next);
        }
    }

    private static bool Fits(WorldConnector[] ends, WorldConnector other)
    {
        foreach (WorldConnector end in ends)
            if (end.Fits(other))
                return true;
        return false;
    }

    public void Triangles(List<ViewportVertex> solid, OrbitCamera camera, int height)
    {
        foreach (var end in visible)
        {
            bool active = Target == end;
            float pixel = LengthAt(end.Center, camera, height) / ScreenLength;
            Vector3 centre = end.Center - camera.Eye;
            float radius = (active ? 9 : 6) * pixel;
            uint edge = Flat(ViewportMesh.Pack(24, 25, 40));
            ViewRing(solid, centre, camera, radius - 1.5f * pixel, .5f * pixel, edge, 20);
            ViewRing(solid, centre, camera, radius, pixel, Flat(active ? YColour : RingColour), 20);
            ViewRing(solid, centre, camera, radius + 1.5f * pixel, .5f * pixel, edge, 20);
        }
    }
}
