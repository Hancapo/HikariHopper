using System.Numerics;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Runtime.Intrinsics;
using System.Runtime.Intrinsics.X86;

namespace HikariHopper.Rendering.World;

/// <summary>Where a frame was drawn from, and how wide it sees (the tangents of half its angles).</summary>
internal readonly record struct OcclusionView(Vector3 Eye, Vector3 Forward, Vector3 Right, Vector3 Up, float TanX, float TanY);

/// <summary>
/// Which placements are hidden behind what a frame lately drawn shows: its depth in tiles, each its farthest pixel's,
/// carried over to where the camera is now. A placement is hidden when all the tiles its sphere covers are nearer than it.
/// What the frame didn't see (past its edges, or behind what the camera has since come around) hides nothing, so a
/// placement coming into sight is drawn at once, not a few frames later as its depth is read back.
/// </summary>
internal sealed unsafe class WorldOcclusion
{
    private const int Lanes = 8;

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
    // and the samples they're carried over through, two by two in each tile. All the levels are in one array, which doesn't
    // move, each from its start on: a vector's eight are looked up in eight levels at once, the most there are.
    private readonly List<(int Start, int Width, int Height)> levels = [];
    private float[] cells = [], samples = [];
    private readonly int[] starts = new int[Lanes], widths = new int[Lanes];
    private int width, height;
    private OcclusionView view;
    private bool ready;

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
            // Past the end there's room for the rest of a vector.
            tiles = new float[across * down + Lanes];
            samples = new float[across * down * 4];
            levels.Clear();
            int end = 0;
            for (int w = across, h = down; ; (w, h) = ((w + 1) / 2, (h + 1) / 2))
            {
                (starts[levels.Count], widths[levels.Count]) = (end, w);
                levels.Add((end, w, h));
                end += w * h;
                if (w <= CellsAcross && h <= CellsAcross || levels.Count == Lanes)
                    break;
            }
            cells = GC.AllocateArray<float>(end, pinned: true);
        }
        int i = 0, count = across * down;
        ReadOnlySpan<float> given = farthest[..count];
        var nearest = Vector256.Create(near);
        for (; i <= count - Lanes; i += Lanes)
            (Vector256.Create(given[i..]) / nearest).StoreUnsafe(ref tiles[i]);
        for (; i < count; i++)
            tiles[i] = given[i] / near;
        from = drawnFrom;
        taken = true;
    }

    /// <summary>Forgets the frame: another world, say.</summary>
    internal void Clear() => taken = ready = false;

    /// <summary>Carries the frame's tiles over to the camera as it is now.</summary>
    internal void Project(in OcclusionView now)
    {
        if (Begin(now))
            Carry(0, 1);
        Finish();
    }

    /// <summary>As <see cref="Project"/>, in steps: whether there are tiles to carry over (<see cref="Carry"/>) before <see cref="Finish"/>.</summary>
    internal bool Begin(in OcclusionView now)
    {
        ready = taken && Vector3.DistanceSquared(from.Eye, now.Eye) < Farthest * Farthest;
        if (!ready)
            return false;
        view = now;
        if (from != now)
            return true;
        tiles.AsSpan(0, width * height).CopyTo(cells);
        return false;
    }

    /// <summary>The coarser levels, once every band is carried over.</summary>
    internal void Finish()
    {
        if (!ready)
            return;
        for (int l = 1; l < levels.Count; l++)
        {
            var (fine, fineWidth, fineHeight) = levels[l - 1];
            Halve(cells.AsSpan(fine, fineWidth * fineHeight), fineWidth, fineHeight, cells.AsSpan(levels[l].Start), levels[l].Width, levels[l].Height);
        }
    }

    /// <summary>
    /// Carries over what falls in one of so many bands of the camera's view, each of which can be another thread's: each
    /// tile, a square facing the camera at its farthest depth, goes into the samples it covers as the camera sees it now,
    /// the nearest one's kept. A tile is then the farthest of its four samples, those nothing covers hiding nothing.
    /// </summary>
    internal void Carry(int band, int bands)
    {
        int firstRow = height * band / bands, endRow = height * (band + 1) / bands;
        int across = width * 2, down = height * 2;
        Span<float> mine = samples.AsSpan(firstRow * 2 * across, (endRow - firstRow) * 2 * across);
        mine.Clear();
        Vector3 moved = from.Eye - view.Eye;
        // The camera's axes as they were, in its axes as they are.
        var forward = new Vector3(Vector3.Dot(from.Forward, view.Right), Vector3.Dot(from.Forward, view.Up), Vector3.Dot(from.Forward, view.Forward));
        var right = new Vector3(Vector3.Dot(from.Right, view.Right), Vector3.Dot(from.Right, view.Up), Vector3.Dot(from.Right, view.Forward));
        var up = new Vector3(Vector3.Dot(from.Up, view.Right), Vector3.Dot(from.Up, view.Up), Vector3.Dot(from.Up, view.Forward));
        var offset = new Vector3(Vector3.Dot(moved, view.Right), Vector3.Dot(moved, view.Up), Vector3.Dot(moved, view.Forward));
        float scaleX = across * .5f / view.TanX, scaleY = down * .5f / view.TanY, middleX = across * .5f - .5f, middleY = down * .5f - .5f;
        float step = 2 * from.TanX / width, start = (1f / width - 1) * from.TanX;
        Vector256<float> half = Vector256.Create(.5f * Overlap), last = Vector256.Create(across - 1f), highest = Vector256.Create(firstRow * 2f), lowest = Vector256.Create(endRow * 2 - 1f);
        Vector256<float> inFront = Vector256.Create(.01f), none = Vector256.Create(-1f);
        ref float tile = ref MemoryMarshal.GetArrayDataReference(tiles);
        ref float sample = ref MemoryMarshal.GetArrayDataReference(samples);
        int* lefts = stackalloc int[Lanes], rights = stackalloc int[Lanes], tops = stackalloc int[Lanes], bottoms = stackalloc int[Lanes];
        float* depths = stackalloc float[Lanes];
        for (int y = 0; y < height; y++)
        {
            Vector3 row = forward + up * ((1 - (y + .5f) / height * 2) * from.TanY);
            for (int x = 0; x < width; x += Lanes)
            {
                // One over their depths, nought past the row's end.
                Vector256<float> inverse = Vector256.LoadUnsafe(ref tile, (nuint)(y * width + x));
                if (width - x < Lanes)
                    inverse &= First(width - x);
                Vector256<float> seen = Vector256.GreaterThan(inverse, Vector256<float>.Zero);
                if (seen == Vector256<float>.Zero)
                    continue;
                Vector256<float> depth = Vector256<float>.One / inverse;
                Vector256<float> along = (Vector256.Create((float)x) + Counting) * step + Vector256.Create(start);
                Vector256<float> z = (along * right.Z + Vector256.Create(row.Z)) * depth + Vector256.Create(offset.Z);
                seen &= Vector256.GreaterThan(z, inFront);
                Vector256<float> carried = Vector256<float>.One / z;
                Vector256<float> reach = depth * carried * half * 2;
                Vector256<float> cx = ((along * right.X + Vector256.Create(row.X)) * depth + Vector256.Create(offset.X)) * carried * scaleX + Vector256.Create(middleX);
                Vector256<float> cy = Vector256.Create(middleY) - ((along * right.Y + Vector256.Create(row.Y)) * depth + Vector256.Create(offset.Y)) * carried * scaleY;
                // The samples whose middles are in it.
                Vector256<float> x0 = Vector256.MaxNative(Vector256.Ceiling(cx - reach), Vector256<float>.Zero), x1 = Vector256.MinNative(Vector256.Floor(cx + reach), last);
                Vector256<float> y0 = Vector256.MaxNative(Vector256.Ceiling(cy - reach), highest), y1 = Vector256.MinNative(Vector256.Floor(cy + reach), lowest);
                seen &= Vector256.LessThanOrEqual(x0, x1) & Vector256.LessThanOrEqual(y0, y1);
                uint bits = seen.ExtractMostSignificantBits();
                if (bits == 0)
                    continue;
                Vector256.ConvertToInt32Native(x0).Store(lefts);
                Vector256.ConvertToInt32Native(x1).Store(rights);
                Vector256.ConvertToInt32Native(y0).Store(tops);
                Vector256.ConvertToInt32Native(y1).Store(bottoms);
                carried.Store(depths);
                for (; bits != 0; bits &= bits - 1)
                {
                    int lane = BitOperations.TrailingZeroCount(bits);
                    float nearer = depths[lane];
                    int count = rights[lane] - lefts[lane];
                    for (int sy = tops[lane]; sy <= bottoms[lane]; sy++)
                    {
                        ref float at = ref Unsafe.Add(ref sample, sy * across + lefts[lane]);
                        for (int sx = 0; sx <= count; sx++)
                            Unsafe.Add(ref at, sx) = float.MaxNative(Unsafe.Add(ref at, sx), nearer);
                    }
                }
            }
        }
        Halve(mine, across, (endRow - firstRow) * 2, cells.AsSpan(firstRow * width), width, endRow - firstRow);
    }

    private static readonly Vector256<float> Counting = Vector256.Create(0f, 1, 2, 3, 4, 5, 6, 7);

    // A vector's first lanes, these many.
    private static Vector256<float> First(int lanes) => Vector256.LessThan(Counting, Vector256.Create((float)lanes));

    // A level of a quarter as many cells, each the farthest of the four of the finer one it covers: of two, or one, at an
    // odd edge.
    private static void Halve(ReadOnlySpan<float> fine, int fineWidth, int fineHeight, Span<float> coarse, int coarseWidth, int coarseHeight)
    {
        for (int y = 0; y < coarseHeight; y++)
        {
            ReadOnlySpan<float> top = fine.Slice(y * 2 * fineWidth, fineWidth), bottom = fine.Slice(Math.Min(y * 2 + 1, fineHeight - 1) * fineWidth, fineWidth);
            Span<float> to = coarse.Slice(y * coarseWidth, coarseWidth);
            int x = 0;
            for (; (x + Lanes) * 2 <= fineWidth; x += Lanes)
            {
                Vector256<float> a = Vector256.MinNative(Vector256.Create(top[(x * 2)..]), Vector256.Create(bottom[(x * 2)..]));
                Vector256<float> b = Vector256.MinNative(Vector256.Create(top[(x * 2 + Lanes)..]), Vector256.Create(bottom[(x * 2 + Lanes)..]));
                // Each pair's least, the two vectors' halves then put in order.
                Vector256<float> least = Vector256.MinNative(Avx.Shuffle(a, b, 0b10_00_10_00), Avx.Shuffle(a, b, 0b11_01_11_01));
                Avx2.Permute4x64(least.AsDouble(), 0b11_01_10_00).AsSingle().CopyTo(to[x..]);
            }
            for (; x < coarseWidth; x++)
            {
                int left = x * 2, right = Math.Min(left + 1, fineWidth - 1);
                to[x] = Math.Min(Math.Min(top[left], top[right]), Math.Min(bottom[left], bottom[right]));
            }
        }
    }

    /// <summary>Whether a sphere is behind what the camera sees, all of it.</summary>
    internal bool Hides(Vector3 center, float radius)
    {
        Vector3 to = center - view.Eye;
        return Hides(Vector256.CreateScalar(to.X), Vector256.CreateScalar(to.Y), Vector256.CreateScalar(to.Z), Vector256.CreateScalar(radius),
            First(1)).ExtractMostSignificantBits() != 0;
    }

    /// <summary>
    /// Which of eight spheres are behind what the camera sees, all of them, of those asked about in <paramref name="asked"/>
    /// (a lane's bits all set). Their centres are from the camera.
    /// </summary>
    internal Vector256<float> Hides(Vector256<float> dx, Vector256<float> dy, Vector256<float> dz, Vector256<float> radius, Vector256<float> asked)
    {
        if (!ready)
            return default;
        Vector256<float> z = dx * view.Forward.X + dy * view.Forward.Y + dz * view.Forward.Z;
        Vector256<float> near = z - radius;
        // Those around the camera, or as good as, aren't.
        Vector256<float> hidden = asked & Vector256.GreaterThanOrEqual(near, Vector256.Create(.1f));
        if (hidden == Vector256<float>.Zero)
            return hidden;
        Vector256<float> nearby = Vector256<float>.One / near, distant = Vector256<float>.One / (z + radius), nearest = nearby * Margin;
        Vector256<float> x = dx * view.Right.X + dy * view.Right.Y + dz * view.Right.Z, y = dx * view.Up.X + dy * view.Up.Y + dz * view.Up.Z;
        // The box around each as the camera sees it: each side by whichever of its near and far faces reaches further.
        Vector256<float> left = x - radius, right = x + radius, low = y - radius, high = y + radius;
        float halfWidth = width * .5f, halfHeight = height * .5f;
        float scaleX = halfWidth / view.TanX, scaleY = halfHeight / view.TanY;
        // A lane's sign bit picks.
        Vector256<int> x0 = Cell(left * Avx.BlendVariable(distant, nearby, left) * scaleX + Vector256.Create(halfWidth), width);
        Vector256<int> x1 = Cell(right * Avx.BlendVariable(nearby, distant, right) * scaleX + Vector256.Create(halfWidth), width);
        Vector256<int> y0 = Cell(Vector256.Create(halfHeight) - high * Avx.BlendVariable(nearby, distant, high) * scaleY, height);
        Vector256<int> y1 = Cell(Vector256.Create(halfHeight) - low * Avx.BlendVariable(distant, nearby, low) * scaleY, height);
        // Each in the level where it takes no more cells than that across.
        Vector256<int> level = Vector256<int>.Zero, top = Vector256.Create(levels.Count - 1), most = Vector256.Create(CellsAcross - 1);
        while (true)
        {
            Vector256<int> wide = Vector256.GreaterThan(Vector256.Max(x1 - x0, y1 - y0), most) & Vector256.GreaterThan(top, level);
            if (wide == Vector256<int>.Zero)
                break;
            level -= wide;
            Vector256<uint> by = (-wide).AsUInt32();
            (x0, x1) = (Avx2.ShiftRightLogicalVariable(x0, by), Avx2.ShiftRightLogicalVariable(x1, by));
            (y0, y1) = (Avx2.ShiftRightLogicalVariable(y0, by), Avx2.ShiftRightLogicalVariable(y1, by));
        }
        Vector256<int> across = Avx2.PermuteVar8x32(Vector256.Create(widths), level);
        Vector256<int> row = Avx2.PermuteVar8x32(Vector256.Create(starts), level) + y0 * across + x0;
        Vector256<int> columns = x1 - x0, rows = y1 - y0;
        float* cell = (float*)Unsafe.AsPointer(ref MemoryMarshal.GetArrayDataReference(cells));
        for (Vector256<int> cy = Vector256<int>.Zero; ; cy += Vector256<int>.One, row += across)
        {
            Vector256<float> inRow = hidden & Vector256.LessThanOrEqual(cy, rows).AsSingle();
            if (inRow == Vector256<float>.Zero)
                return hidden;
            for (Vector256<int> cx = Vector256<int>.Zero; ; cx += Vector256<int>.One)
            {
                Vector256<float> looked = inRow & hidden & Vector256.LessThanOrEqual(cx, columns).AsSingle();
                if (looked == Vector256<float>.Zero)
                    break;
                // What a cell no nearer than the sphere leaves in sight isn't hidden.
                Vector256<float> farthest = Avx2.GatherMaskVector256(Vector256<float>.Zero, cell, row + cx, looked, sizeof(float));
                hidden = Vector256.AndNot(hidden, looked & Vector256.LessThanOrEqual(farthest, nearest));
            }
        }

        static Vector256<int> Cell(Vector256<float> at, int count) =>
            Vector256.ConvertToInt32Native(Vector256.MinNative(Vector256.MaxNative(at, Vector256<float>.Zero), Vector256.Create(count - 1f)));
    }
}
