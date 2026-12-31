using HikariHopper.Rendering.Animation;

namespace HikariHopper.Rendering;

// The model viewer's model as its clip moves it (Animation/ModelMotion.cs): its vertices written each frame where the
// model's are, so every pass draws it as it stands.
internal sealed unsafe partial class ViewportRenderer
{
    private ModelMotion? modelMotion;

    /// <summary>Moves the drawable shown as <paramref name="motion"/>, one of it, has it; it goes as another is shown.</summary>
    internal void Animate(ModelMotion? motion)
    {
        // Its vertices are the model's again until it's moved.
        motion?.Forget();
        modelMotion = motion;
    }

    private void MoveModel()
    {
        if (modelMotion is not { } motion || surfaceVertices is null || !motion.Advance(FrameSeconds))
            return;
        foreach (var (first, count) in motion.Moved())
            queue.WriteBuffer(surfaceVertices, (ulong)first * SurfaceVertex.Size, (ReadOnlySpan<SurfaceVertex>)motion.Vertices.AsSpan(first, count));
    }
}
