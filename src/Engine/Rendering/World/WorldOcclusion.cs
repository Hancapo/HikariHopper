using System.Numerics;
using HikariHopper.Core;

namespace HikariHopper.Rendering.World;

/// <summary>Where a frame was drawn from, and how wide it sees (the tangents of half its angles).</summary>
internal readonly record struct OcclusionView(Vector3 Eye, Vector3 Forward, Vector3 Right, Vector3 Up, float TanX, float TanY);

/// <summary>
/// Which placements are hidden behind what a frame lately drawn shows: its depth in tiles, each its farthest pixel's,
/// carried over to where the camera is now. A placement is hidden when all the tiles its sphere covers are nearer than it.
/// What the frame didn't see (past its edges, or behind what the camera has since come around) hides nothing, so a
/// placement coming into sight is drawn at once, not a few frames later as its depth is read back.
/// </summary>
internal sealed class WorldOcclusion
{
    // The most cells a sphere is looked up in across, in the level of the tiles where it takes no more.
    private const int CellsAcross = 4;

    // A tile carried over covers a little more than its own size, or neighbouring ones would leave cracks between them.
    private const float Overlap = 1.05f;

    // How much nearer than a placement what hides it has to be.
    private const float Margin = 1.01f;

    // Past this the camera has gone somewhere else, and little of the frame is of use there.
    private const float Farthest = 20;

    // The frame's tiles, one over their farthest depth (nought for the sky), and where it was drawn from.
    private float[] tiles = [];
    private OcclusionView from;
    private bool taken;

    // The tiles as the camera has them now, then each level of a quarter as many, each the farthest of the four under it;
    // and the samples they're carried over through, two by two in each tile.
    private readonly List<(float[] Cells, int Width, int Height)> levels = [];
    private float[] samples = [];
    private int width, height;
    private OcclusionView view;
    private bool ready;

    private bool[] hidden = [];

    /// <summary>Whether it knows anything of what the camera sees (<see cref="Project"/>).</summary>
    internal bool Ready => ready;

    /// <summary>
    /// Takes a frame's tiles, row by row from the top: the farthest depth in each, as the depth buffer has it (reversed and
    /// infinite: the near plane's distance over its own).
    /// </summary>
    internal void Take(ReadOnlySpan<float> farthest, float near, int across, int down, in OcclusionView drawnFrom)
    {
        if (across != width || down != height)
        {
            (width, height) = (across, down);
            tiles = new float[across * down];
            samples = new float[across * down * 4];
            levels.Clear();
            for (int w = across, h = down; ; (w, h) = ((w + 1) / 2, (h + 1) / 2))
            {
                levels.Add((new float[w * h], w, h));
                if (w <= CellsAcross && h <= CellsAcross)
                    break;
            }
        }
        for (int i = 0; i < tiles.Length; i++)
            tiles[i] = farthest[i] / near;
        from = drawnFrom;
        taken = true;
    }

    /// <summary>Forgets the frame: another world, say.</summary>
    internal void Clear() => taken = ready = false;

    /// <summary>Carries the frame's tiles over to the camera as it is now.</summary>
    internal void Project(in OcclusionView now)
    {
        ready = taken && Vector3.DistanceSquared(from.Eye, now.Eye) < Farthest * Farthest;
        if (!ready)
            return;
        view = now;
        if (from == now)
            tiles.CopyTo(levels[0].Cells, 0);
        else
            Carry();
        for (int l = 1; l < levels.Count; l++)
        {
            var (fine, fineWidth, fineHeight) = levels[l - 1];
            var (coarse, coarseWidth, coarseHeight) = levels[l];
            for (int y = 0; y < coarseHeight; y++)
            {
                int top = y * 2 * fineWidth, bottom = Math.Min(y * 2 + 1, fineHeight - 1) * fineWidth;
                for (int x = 0; x < coarseWidth; x++)
                {
                    int left = x * 2, right = Math.Min(left + 1, fineWidth - 1);
                    coarse[y * coarseWidth + x] = Math.Min(Math.Min(fine[top + left], fine[top + right]), Math.Min(fine[bottom + left], fine[bottom + right]));
                }
            }
        }
    }

    // Each tile, a square facing the camera at its farthest depth, into the samples it covers as the camera sees it now,
    // the nearest one's kept; a tile is then the farthest of its four samples, those nothing covers hiding nothing.
    private void Carry()
    {
        Array.Clear(samples);
        int across = width * 2, down = height * 2;
        Vector3 moved = from.Eye - view.Eye;
        // The camera's axes as they were, in its axes as they are.
        var forward = new Vector3(Vector3.Dot(from.Forward, view.Right), Vector3.Dot(from.Forward, view.Up), Vector3.Dot(from.Forward, view.Forward));
        var right = new Vector3(Vector3.Dot(from.Right, view.Right), Vector3.Dot(from.Right, view.Up), Vector3.Dot(from.Right, view.Forward));
        var up = new Vector3(Vector3.Dot(from.Up, view.Right), Vector3.Dot(from.Up, view.Up), Vector3.Dot(from.Up, view.Forward));
        var offset = new Vector3(Vector3.Dot(moved, view.Right), Vector3.Dot(moved, view.Up), Vector3.Dot(moved, view.Forward));
        for (int y = 0; y < height; y++)
        {
            Vector3 row = forward + up * ((1 - (y + .5f) / height * 2) * from.TanY);
            for (int x = 0; x < width; x++)
            {
                float inverse = tiles[y * width + x];
                if (inverse <= 0)
                    continue;
                float depth = 1 / inverse;
                Vector3 at = (row + right * (((x + .5f) / width * 2 - 1) * from.TanX)) * depth + offset;
                if (at.Z <= .01f)
                    continue;
                float carried = 1 / at.Z;
                float half = depth * carried * Overlap;
                float cx = (at.X * carried / view.TanX * .5f + .5f) * across - .5f, cy = (.5f - at.Y * carried / view.TanY * .5f) * down - .5f;
                // The samples whose middles are in it.
                int x0 = Math.Max(0, (int)MathF.Ceiling(cx - half)), x1 = Math.Min(across - 1, (int)MathF.Floor(cx + half));
                int y0 = Math.Max(0, (int)MathF.Ceiling(cy - half)), y1 = Math.Min(down - 1, (int)MathF.Floor(cy + half));
                for (int sy = y0; sy <= y1; sy++)
                    for (int sx = x0; sx <= x1; sx++)
                        if (samples[sy * across + sx] < carried)
                            samples[sy * across + sx] = carried;
            }
        }
        float[] cells = levels[0].Cells;
        for (int y = 0; y < height; y++)
            for (int x = 0; x < width; x++)
            {
                int first = y * 2 * across + x * 2;
                cells[y * width + x] = Math.Min(Math.Min(samples[first], samples[first + 1]), Math.Min(samples[first + across], samples[first + across + 1]));
            }
    }

    /// <summary>Whether a sphere is behind what the camera sees, all of it.</summary>
    internal bool Hides(Vector3 center, float radius)
    {
        Vector3 to = center - view.Eye;
        float z = Vector3.Dot(to, view.Forward), near = z - radius, far = z + radius;
        // Around the camera, or as good as.
        if (near < .1f)
            return false;
        float nearest = Margin / near;
        float x = Vector3.Dot(to, view.Right), y = Vector3.Dot(to, view.Up);
        // The box around it as the camera sees it: each side by whichever of its near and far faces reaches further.
        float left = x - radius, right = x + radius, low = y - radius, high = y + radius;
        float x0 = (left / (left < 0 ? near : far) / view.TanX * .5f + .5f) * width, x1 = (right / (right > 0 ? near : far) / view.TanX * .5f + .5f) * width;
        float y0 = (.5f - high / (high > 0 ? near : far) / view.TanY * .5f) * height, y1 = (.5f - low / (low < 0 ? near : far) / view.TanY * .5f) * height;
        int cx0 = (int)Math.Clamp(x0, 0, width - 1), cx1 = (int)Math.Clamp(x1, 0, width - 1), cy0 = (int)Math.Clamp(y0, 0, height - 1), cy1 = (int)Math.Clamp(y1, 0, height - 1);
        int level = 0;
        while (level < levels.Count - 1 && Math.Max((cx1 >> level) - (cx0 >> level), (cy1 >> level) - (cy0 >> level)) >= CellsAcross)
            level++;
        var (cells, across, _) = levels[level];
        for (int cy = cy0 >> level; cy <= cy1 >> level; cy++)
            for (int cx = cx0 >> level; cx <= cx1 >> level; cx++)
                if (cells[cy * across + cx] <= nearest)
                    return false;
        return true;
    }

    /// <summary>Takes the entries hidden out of those the camera's frustum has, the rest left in their order.</summary>
    internal void Cull(WorldCullSet set, List<int> entries, float[]? spread = null)
    {
        if (!ready || entries.Count == 0)
            return;
        int count = entries.Count;
        if (hidden.Length < count)
            hidden = new bool[Math.Max(count, hidden.Length * 2)];
        const int Run = 1024;
        void Test(int run)
        {
            for (int i = run * Run, end = Math.Min(count, i + Run); i < end; i++)
            {
                int entry = entries[i];
                hidden[i] = Hides(new Vector3(set.X[entry], set.Y[entry], set.Z[entry]), set.R[entry] + (spread?[set.Node[entry]] ?? 0));
            }
        }
        int runs = (count + Run - 1) / Run;
        QuietWait.For(runs, Test);
        int kept = 0;
        for (int i = 0; i < count; i++)
            if (!hidden[i])
                entries[kept++] = entries[i];
        entries.RemoveRange(kept, count - kept);
    }
}
