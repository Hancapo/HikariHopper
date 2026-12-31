namespace HikariHopper.Rendering.Animation;

/// <summary>
/// The model shown as its animation moves it: when in it it is, whether it plays, and where its vertices are. The renderer
/// advances it by each frame and writes the vertices where the model's were.
/// </summary>
internal sealed class ModelMotion
{
    private readonly VertexMotion<SurfaceVertex> motion;
    private float time;

    // The textures' own clock: theirs that aren't as long as the bones' clip go on as it begins again.
    private double textures;

    private ModelMotion(DrawableScene scene, SceneAnimation animation) =>
        (Duration, motion) = (animation.Duration, new VertexMotion<SurfaceVertex>(scene, animation, scene.Vertices, scene.Origin));

    /// <summary>A scene's motion in an animation; none for one that moves nothing of it, or is only a moment.</summary>
    public static ModelMotion? Of(DrawableScene scene, SceneAnimation animation) => animation.For(scene) is { } own ? new ModelMotion(scene, own) : null;

    /// <summary>How long it is, in seconds.</summary>
    public float Duration { get; }

    public bool Playing { get; set; } = true;

    /// <summary>Whether it begins again at its end; else it stops there.</summary>
    public bool Loops { get; set; } = true;

    /// <summary>How fast it plays, one for as the game does.</summary>
    public float Speed { get; set; } = 1;

    /// <summary>When in it it is, in seconds.</summary>
    public float Time
    {
        get => time;
        set => textures = time = Math.Clamp(value, 0, Duration);
    }

    /// <summary>The scene's vertices as they are now, from its origin.</summary>
    public SurfaceVertex[] Vertices => motion.Vertices;

    /// <summary>As <paramref name="before"/>, the motion of the same model read before, had it.</summary>
    public void Carry(ModelMotion before) =>
        (Playing, Loops, Speed, Time) = (before.Playing, before.Loops, before.Speed, before.Time);

    /// <summary>Plays it, from its start when it's at its end.</summary>
    public void Play()
    {
        if (!Loops && time >= Duration)
            Time = 0;
        Playing = true;
    }

    /// <inheritdoc cref="VertexMotion{T}.Forget"/>
    public void Forget() => motion.Forget();

    /// <summary>Moves it on by a frame, and the vertices with it; false when they are as they were.</summary>
    public bool Advance(float seconds)
    {
        if (Playing && seconds > 0)
        {
            time += seconds * Speed;
            textures += seconds * Speed;
            if (time >= Duration)
            {
                Playing = Loops;
                time = Loops ? time % Duration : Duration;
            }
        }
        return motion.Pose(time, textures);
    }

    /// <inheritdoc cref="VertexMotion{T}.Changed"/>
    public IEnumerable<(int First, int Count)> Moved() => motion.Changed();

    /// <inheritdoc cref="VertexMotion{T}.Posed"/>
    public IReadOnlyList<SceneSkeleton> Posed(IReadOnlyList<SceneSkeleton> skeletons) => motion.Posed(skeletons);
}
