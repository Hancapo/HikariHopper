using System.Numerics;
using HikariHopper.Core;

namespace HikariHopper.Rendering.Animation;

/// <summary>
/// A model as a clip moves it: when in the clip it is, whether it plays, and where the vertices that follow its bones are.
/// The renderer advances it by each frame and writes the vertices where the model's were.
/// </summary>
internal sealed class ModelMotion
{
    // How many vertices a worker moves at a time.
    private const int Share = 8192;

    private readonly DrawableScene scene;
    private readonly SceneRig rig;
    private readonly RigPose pose;
    private readonly Matrix4x4[] slots;
    private readonly bool[] moved;
    private readonly (int Run, int From, int Count)[] shares;
    private readonly bool[] written;
    private float shown = float.NaN;
    private float time;

    private ModelMotion(DrawableScene scene, SceneRig rig, SceneClip clip)
    {
        (this.scene, this.rig, Clip) = (scene, rig, clip);
        pose = new RigPose(rig.Bones);
        slots = new Matrix4x4[rig.Slots.Length];
        moved = new bool[rig.Slots.Length];
        Array.Fill(slots, Matrix4x4.Identity);
        shares = [.. rig.Runs.SelectMany((run, index) => Enumerable.Range(0, (run.Count + Share - 1) / Share)
            .Select(share => (index, share * Share, Math.Min(Share, run.Count - share * Share))))];
        written = new bool[shares.Length];
        Vertices = [.. scene.Vertices];
    }

    /// <summary>A scene's motion in a clip; none for one without bones the clip moves, or a clip that is only a moment.</summary>
    public static ModelMotion? Of(DrawableScene scene, SceneClip clip) =>
        clip.Duration > 0 && scene.Rig?.Value is { } rig && rig.Runs.Length > 0 && rig.Bones.Any(bone => clip.Moves(bone.Tag))
            ? new ModelMotion(scene, rig, clip) : null;

    public SceneClip Clip { get; }

    public bool Playing { get; set; } = true;

    /// <summary>Whether it begins again at its end; else it stops there.</summary>
    public bool Loops { get; set; } = true;

    /// <summary>How fast it plays, one for as the game does.</summary>
    public float Speed { get; set; } = 1;

    /// <summary>When in the clip it is, in seconds.</summary>
    public float Time
    {
        get => time;
        set => time = Math.Clamp(value, 0, Clip.Duration);
    }

    /// <summary>The scene's vertices as they are now, from its origin.</summary>
    public SurfaceVertex[] Vertices { get; }

    /// <summary>As <paramref name="before"/>, the motion of the same model read before, had it.</summary>
    public void Carry(ModelMotion before) =>
        (Playing, Loops, Speed, Time) = (before.Playing, before.Loops, before.Speed, before.Time);

    /// <summary>Plays it, from its start when it's at its end.</summary>
    public void Play()
    {
        if (!Loops && time >= Clip.Duration)
            time = 0;
        Playing = true;
    }

    /// <summary>Has the next <see cref="Advance"/> move everything that isn't where it rests, as what draws it begins from there.</summary>
    public void Forget()
    {
        shown = float.NaN;
        Array.Fill(slots, Matrix4x4.Identity);
    }

    /// <summary>Moves it on by a frame, and the vertices with it; false when they are as they were.</summary>
    public bool Advance(float seconds)
    {
        if (Playing && seconds > 0)
        {
            time += seconds * Speed;
            if (time >= Clip.Duration)
            {
                Playing = Loops;
                time = Loops ? time % Clip.Duration : Clip.Duration;
            }
        }
        if (time == shown)
            return false;
        shown = time;
        pose.Rest();
        Clip.Sample(time, pose);
        pose.Place();
        ReadOnlySpan<Matrix4x4> placed = pose.Placed;
        // The vertices are from the scene's origin, the bones from the model's.
        Matrix4x4 to = Matrix4x4.CreateTranslation(scene.Origin), from = Matrix4x4.CreateTranslation(-scene.Origin);
        bool any = false;
        for (int i = 0; i < slots.Length; i++)
        {
            Matrix4x4 now = to * rig.Slots[i].Inverse * placed[rig.Slots[i].Bone] * from;
            any |= moved[i] = now != slots[i];
            slots[i] = now;
        }
        if (!any)
            return false;
        QuietWait.For(shares.Length, share =>
        {
            var (index, first, count) = shares[share];
            RigRun run = rig.Runs[index];
            if (written[share] = run.Slot < 0 || moved[run.Slot])
                Move(run, first, count);
        });
        return true;
    }

    /// <summary>The runs of vertices the last <see cref="Advance"/> moved: those of bones that stayed aren't among them.</summary>
    public IEnumerable<(int First, int Count)> Moved()
    {
        for (int i = 0; i < shares.Length; i++)
        {
            if (!written[i])
                continue;
            int first = rig.Runs[shares[i].Run].FirstVertex + shares[i].From, end = first + shares[i].Count;
            // With those right after it, as one.
            while (i + 1 < shares.Length && written[i + 1] && rig.Runs[shares[i + 1].Run].FirstVertex + shares[i + 1].From == end)
                end += shares[++i].Count;
            yield return (first, end - first);
        }
    }

    private void Move(RigRun run, int from, int count)
    {
        ReadOnlySpan<SurfaceVertex> rest = scene.Vertices.AsSpan(run.FirstVertex + from, count);
        Span<SurfaceVertex> now = Vertices.AsSpan(run.FirstVertex + from, count);
        if (run.Slot >= 0)
        {
            Matrix4x4 slot = slots[run.Slot];
            for (int i = 0; i < count; i++)
                now[i] = Moved(rest[i], slot);
            return;
        }
        ReadOnlySpan<RigInfluence> influences = rig.Influences.AsSpan(run.Influences + from, count);
        for (int i = 0; i < count; i++)
        {
            ref readonly RigInfluence by = ref influences[i];
            Matrix4x4 slot = slots[by.A] * by.Weights.X;
            if (by.Weights.Y > 0)
                slot += slots[by.B] * by.Weights.Y;
            if (by.Weights.Z > 0)
                slot += slots[by.C] * by.Weights.Z;
            if (by.Weights.W > 0)
                slot += slots[by.D] * by.Weights.W;
            now[i] = Moved(rest[i], slot);
        }
    }

    private static SurfaceVertex Moved(in SurfaceVertex vertex, in Matrix4x4 by) => vertex with
    {
        Position = Vector3.Transform(vertex.Position, by),
        Normal = Vector3.TransformNormal(vertex.Normal, by),
        Tangent = new Vector4(Vector3.TransformNormal(vertex.Tangent.AsVector3(), by), vertex.Tangent.W),
    };

    /// <summary>The scene's skeletons with this one's bones where they are now.</summary>
    public IReadOnlyList<SceneSkeleton> Posed(IReadOnlyList<SceneSkeleton> skeletons)
    {
        if (float.IsNaN(shown))
            return skeletons;
        return [.. skeletons.Select(skeleton => skeleton.Name != rig.Name || skeleton.Bones.Count != rig.Bones.Length ? skeleton
            : new SceneSkeleton(skeleton.Name, [.. skeleton.Bones.Select((bone, i) => bone with { At = pose.Placed[i].Translation })]))];
    }
}
