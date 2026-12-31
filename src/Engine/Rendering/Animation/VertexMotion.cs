using System.Numerics;
using HikariHopper.Core;

namespace HikariHopper.Rendering.Animation;

/// <summary>A vertex an animation can move, whichever way the GPU has it.</summary>
internal interface IMovingVertex<T> where T : struct, IMovingVertex<T>
{
    Vector3 Position { get; }

    /// <summary>This one standing and facing where <paramref name="by"/> takes <paramref name="rest"/>, its textures as they are.</summary>
    T Placed(in T rest, in Matrix4x4 by);

    /// <summary>This one with the texture coordinates <paramref name="shift"/> takes <paramref name="rest"/>'s to, standing where it is.</summary>
    T Shifted(in T rest, in TextureShift shift);
}

/// <summary>
/// A model's vertices as an animation has them at a moment: those that follow its bones, and those of the materials whose
/// textures move. Only what a moment changes is worked out, for the renderer to write over what it draws.
/// </summary>
/// <param name="rest">The vertices as the model has them, from <paramref name="origin"/> in it.</param>
internal sealed class VertexMotion<T> where T : struct, IMovingVertex<T>
{
    // How many vertices a worker moves at a time.
    private const int Share = 8192;

    private readonly T[] rest;
    private readonly SceneAnimation animation;
    private readonly SceneRig? rig;
    private readonly RigPose? pose;
    private readonly Matrix4x4 to, from;
    private readonly Matrix4x4[] slots;
    private readonly bool[] slotMoved;
    private readonly TextureShift[] shifts;
    private readonly bool[] shifted;
    private readonly RigRun[] runs;

    // Runs of bones' vertices, then of each texture clip's, by its place in Run past the bones' runs.
    private readonly (int Run, int First, int Count)[] boneShares, textureShares;
    private readonly bool[] boneWritten, textureWritten;
    private float bonesAt = float.NaN;

    /// <param name="animation">What <see cref="SceneAnimation.For"/> says moves something of <paramref name="scene"/>.</param>
    public VertexMotion(DrawableScene scene, SceneAnimation animation, T[] rest, Vector3 origin)
    {
        (this.rest, this.animation) = (rest, animation);
        rig = animation.Bones is null ? null : scene.Rig?.Value;
        pose = rig is null ? null : new RigPose(rig.Bones);
        // The vertices are from the origin, the bones from the model's.
        (to, from) = (Matrix4x4.CreateTranslation(origin), Matrix4x4.CreateTranslation(-origin));
        slots = new Matrix4x4[rig?.Slots.Length ?? 0];
        slotMoved = new bool[slots.Length];
        shifts = new TextureShift[animation.Textures.Count];
        shifted = new bool[shifts.Length];
        runs = rig is null ? [] : [.. rig.Runs.SelectMany(run => ByBone(run, rig.Influences))];
        boneShares = [.. runs.SelectMany((run, index) => Shares(index, run.FirstVertex, run.Count))];
        textureShares = [.. animation.Textures.SelectMany((clip, index) => Drawn(scene, clip.Material).SelectMany(range => Shares(index, range.First, range.Count)))];
        (boneWritten, textureWritten) = (new bool[boneShares.Length], new bool[textureShares.Length]);
        Vertices = [.. rest];
        Forget();
    }

    private VertexMotion(VertexMotion<T> other)
    {
        (rest, animation, rig, to, from, runs, boneShares, textureShares) = (other.rest, other.animation, other.rig, other.to, other.from, other.runs, other.boneShares, other.textureShares);
        pose = rig is null ? null : new RigPose(rig.Bones);
        (slots, slotMoved) = (new Matrix4x4[other.slots.Length], new bool[other.slots.Length]);
        (shifts, shifted) = (new TextureShift[other.shifts.Length], new bool[other.shifts.Length]);
        (boneWritten, textureWritten) = (new bool[boneShares.Length], new bool[textureShares.Length]);
        Vertices = [.. rest];
        Forget();
    }

    /// <summary>One of the same model and animation, at rest, for another moment of it.</summary>
    public VertexMotion<T> Another() => new(this);

    // A run of skinned vertices in stretches: of those that follow one bone whole, as nearly all of a machine's do, moved
    // together and only as it moves, and of what's left between them.
    private static IEnumerable<RigRun> ByBone(RigRun run, RigInfluence[] influences)
    {
        if (run.Slot >= 0)
        {
            yield return run;
            yield break;
        }
        int mixed = 0;
        for (int at = 0, end; at < run.Count; at = end)
        {
            int slot = Only(influences[run.Influences + at]);
            end = at + 1;
            while (end < run.Count && Only(influences[run.Influences + end]) == slot)
                end++;
            if (slot < 0 || end - at < Stretch)
                continue;
            if (at > mixed)
                yield return Mixed(mixed, at);
            yield return new RigRun(run.FirstVertex + at, end - at, slot);
            mixed = end;
        }
        if (run.Count > mixed)
            yield return Mixed(mixed, run.Count);

        RigRun Mixed(int first, int end) => new(run.FirstVertex + first, end - first, -1, run.Influences + first);

        // The bone that alone moves a vertex; below nought when several do.
        static int Only(in RigInfluence by)
        {
            int slot = -1;
            foreach (var (own, weight) in (ReadOnlySpan<(int, float)>)[(by.A, by.Weights.X), (by.B, by.Weights.Y), (by.C, by.Weights.Z), (by.D, by.Weights.W)])
                if (weight > 0 && (slot = slot < 0 || slot == own ? own : int.MaxValue) == int.MaxValue)
                    return -1;
            return slot;
        }
    }

    // How many vertices in a row have to follow one bone to be moved by themselves.
    private const int Stretch = 32;

    private static IEnumerable<(int Run, int First, int Count)> Shares(int run, int first, int count)
    {
        for (int at = 0; at < count; at += Share)
            yield return (run, first + at, Math.Min(Share, count - at));
    }

    // The vertices of a material's surfaces: each one's from its first up to the next surface's.
    private static IEnumerable<(int First, int Count)> Drawn(DrawableScene scene, int material)
    {
        int[] firsts = [.. scene.Parts.Select(part => part.BaseVertex).Append(scene.Vertices.Length).Distinct().Order()];
        foreach (int first in scene.Parts.Where(part => part.Material == material).Select(part => part.BaseVertex).Distinct().Order())
            yield return (first, firsts[Array.BinarySearch(firsts, first) + 1] - first);
    }

    /// <summary>The vertices as they are now.</summary>
    public T[] Vertices { get; }

    /// <summary>Has the next <see cref="Pose"/> move everything that isn't where it rests, as what draws it begins from there.</summary>
    public void Forget()
    {
        bonesAt = float.NaN;
        Array.Fill(slots, Matrix4x4.Identity);
        Array.Fill(shifts, TextureShift.None);
        rest.CopyTo(Vertices, 0);
    }

    /// <summary>
    /// Moves the vertices to where a moment of each has them: of its bones' clip, and of its textures', each of which begins
    /// again at its own end. False when they are as they were.
    /// </summary>
    /// <param name="alone">Whether to do it all on this thread.</param>
    public bool Pose(float bones, double textures, bool alone = false)
    {
        bool placed = PoseBones(bones), mapped = ShiftTextures(textures);
        Array.Clear(boneWritten);
        Array.Clear(textureWritten);
        if (placed)
            Each(boneShares.Length, alone, share =>
            {
                var (index, first, count) = boneShares[share];
                RigRun run = runs[index];
                if (boneWritten[share] = run.Slot < 0 || slotMoved[run.Slot])
                    Place(run, first, count);
            });
        if (mapped)
            Each(textureShares.Length, alone, share =>
            {
                var (index, first, count) = textureShares[share];
                if (!(textureWritten[share] = shifted[index]))
                    return;
                TextureShift shift = shifts[index];
                for (int i = first; i < first + count; i++)
                    Vertices[i] = Vertices[i].Shifted(rest[i], shift);
            });
        return placed || mapped;
    }

    private static void Each(int count, bool alone, Action<int> body)
    {
        if (!alone)
            QuietWait.For(count, body);
        else
            for (int i = 0; i < count; i++)
                body(i);
    }

    private bool PoseBones(float seconds)
    {
        if (rig is null || pose is null || seconds == bonesAt)
            return false;
        bonesAt = seconds;
        pose.Rest();
        animation.Bones!.Sample(seconds, pose);
        pose.Place();
        bool any = false;
        for (int i = 0; i < slots.Length; i++)
        {
            Matrix4x4 now = to * rig.Slots[i].Inverse * pose.Placed[rig.Slots[i].Bone] * from;
            any |= slotMoved[i] = now != slots[i];
            slots[i] = now;
        }
        return any;
    }

    private bool ShiftTextures(double seconds)
    {
        bool any = false;
        for (int i = 0; i < shifts.Length; i++)
        {
            TextureClip clip = animation.Textures[i];
            TextureShift now = clip.Sample((float)(seconds % clip.Duration));
            any |= shifted[i] = now != shifts[i];
            shifts[i] = now;
        }
        return any;
    }

    private void Place(RigRun run, int first, int count)
    {
        if (run.Slot >= 0)
        {
            Matrix4x4 slot = slots[run.Slot];
            for (int i = first; i < first + count; i++)
                Vertices[i] = Vertices[i].Placed(rest[i], slot);
            return;
        }
        for (int i = first; i < first + count; i++)
        {
            ref readonly RigInfluence by = ref rig!.Influences[run.Influences + i - run.FirstVertex];
            Matrix4x4 slot = slots[by.A] * by.Weights.X;
            if (by.Weights.Y > 0)
                slot += slots[by.B] * by.Weights.Y;
            if (by.Weights.Z > 0)
                slot += slots[by.C] * by.Weights.Z;
            if (by.Weights.W > 0)
                slot += slots[by.D] * by.Weights.W;
            Vertices[i] = Vertices[i].Placed(rest[i], slot);
        }
    }

    /// <summary>The runs of vertices the last <see cref="Pose"/> changed: those of bones that stayed aren't among them.</summary>
    public IEnumerable<(int First, int Count)> Changed() => Changed(boneShares, boneWritten).Concat(Changed(textureShares, textureWritten));

    private static IEnumerable<(int First, int Count)> Changed((int Run, int First, int Count)[] shares, bool[] written)
    {
        for (int i = 0; i < shares.Length; i++)
        {
            if (!written[i])
                continue;
            var (_, first, count) = shares[i];
            // With those right after it, as one.
            while (i + 1 < shares.Length && written[i + 1] && shares[i + 1].First == first + count)
                count += shares[++i].Count;
            yield return (first, count);
        }
    }

    /// <summary>
    /// How much farther from <paramref name="center"/> its bones take its vertices than where they rest, at most, over its
    /// clip, and the box what moves stays in: worked out from a box round what each bone moves.
    /// </summary>
    public (float Spread, CommonFury.Numerics.Aabb3 Within) Reach(Vector3 center)
    {
        if (rig is null)
            return (0, CommonFury.Numerics.Aabb3.Empty);
        var boxes = new CommonFury.Numerics.Aabb3[slots.Length];
        Array.Fill(boxes, CommonFury.Numerics.Aabb3.Empty);
        foreach (RigRun run in runs)
            for (int i = 0; i < run.Count; i++)
            {
                Vector3 at = rest[run.FirstVertex + i].Position;
                var point = new CommonFury.Numerics.Aabb3(at, at);
                if (run.Slot >= 0)
                {
                    boxes[run.Slot] = boxes[run.Slot].Merge(point);
                    continue;
                }
                RigInfluence by = rig.Influences[run.Influences + i];
                foreach (var (slot, weight) in ((int, float)[])[(by.A, by.Weights.X), (by.B, by.Weights.Y), (by.C, by.Weights.Z), (by.D, by.Weights.W)])
                    if (weight > 0)
                        boxes[slot] = boxes[slot].Merge(point);
            }
        IEnumerable<Vector3> Corners(int slot) => Enumerable.Range(0, boxes[slot].IsEmpty ? 0 : 8).Select(corner => Vector3.Transform(boxes[slot].Corner(corner), slots[slot]));
        float Farthest() => Enumerable.Range(0, slots.Length).SelectMany(Corners).Select(corner => Vector3.Distance(center, corner)).DefaultIfEmpty().Max();
        Forget();
        float resting = Farthest(), farthest = resting;
        var went = new CommonFury.Numerics.Aabb3[slots.Length];
        Array.Fill(went, CommonFury.Numerics.Aabb3.Empty);
        var moves = new bool[slots.Length];
        for (int step = 0; step <= SpreadSteps; step++)
        {
            PoseBones(animation.Bones!.Duration * step / SpreadSteps);
            farthest = Math.Max(farthest, Farthest());
            for (int slot = 0; slot < slots.Length; slot++)
            {
                moves[slot] |= step > 0 && slotMoved[slot];
                foreach (Vector3 corner in Corners(slot))
                    went[slot] = went[slot].Merge(new CommonFury.Numerics.Aabb3(corner, corner));
            }
        }
        Forget();
        CommonFury.Numerics.Aabb3 within = went.Where((_, slot) => moves[slot]).Aggregate(CommonFury.Numerics.Aabb3.Empty, (all, box) => all.Merge(box));
        // A little more, for what it does between those moments.
        return (farthest - resting, within.IsEmpty ? within : new(within.Minimum - within.Size * .05f, within.Maximum + within.Size * .05f));
    }

    // How many moments of a clip its reach is worked out at.
    private const int SpreadSteps = 24;

    /// <summary>The scene's skeletons with the animated one's bones where they are now.</summary>
    public IReadOnlyList<SceneSkeleton> Posed(IReadOnlyList<SceneSkeleton> skeletons)
    {
        if (rig is null || pose is null || float.IsNaN(bonesAt))
            return skeletons;
        return [.. skeletons.Select(skeleton => skeleton.Name != rig.Name || skeleton.Bones.Count != rig.Bones.Length ? skeleton
            : new SceneSkeleton(skeleton.Name, [.. skeleton.Bones.Select((bone, i) => bone with { At = pose.Placed[i].Translation })]))];
    }
}
