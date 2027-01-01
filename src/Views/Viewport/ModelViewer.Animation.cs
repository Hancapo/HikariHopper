using Hikari;
using HikariHopper.Rendering;
using HikariHopper.Rendering.Animation;

namespace HikariHopper.Views;

// A model's animation: it plays as the model opens, with the bar to play it along the view's foot.
public partial class ModelViewer
{
    private readonly ViewportOverlay playback;
    private SceneAnimation? animation;
    private ModelMotion? motion;
    private float bonesAt = float.NaN;

    /// <summary>The bar the model's animation is played from.</summary>
    internal PlaybackBar Playback { get; } = new();

    /// <summary>The bar's window over the view.</summary>
    internal ViewportOverlay PlaybackOverlay => playback;

    /// <summary>The model as its animation has it now; none for one without.</summary>
    internal ModelMotion? Motion => motion;

    /// <summary>Done once the model moves, or has no animation.</summary>
    internal Task AnimationAdded { get; private set; } = Task.CompletedTask;

    private async Task AddAnimation(Task<SceneAnimation?> asked)
    {
        SceneAnimation? found;
        try
        {
            found = await asked;
        }
        catch (Exception error) when (Core.OperationErrors.IsExpected(error))
        {
            return;
        }
        if (found is null || closed || surfaces is not { } scene)
            return;
        // What follows which bone is worked out here, the first time.
        await Task.Run(() => scene.Rig?.Value);
        if (closed || surfaces is not { } shown)
            return;
        animation = found;
        Animate(shown);
    }

    // The model shown moves as its animation has it, from where it was if it's shown again.
    private void Animate(DrawableScene scene)
    {
        if (animation is null)
            return;
        ModelMotion? before = motion;
        motion = ModelMotion.Of(scene, animation);
        if (motion is not null && before is not null)
            motion.Carry(before);
        Viewport.Animate(motion);
        bonesAt = float.NaN;
        Playback.Motion = motion;
        SizePlayback();
        playback.IsWanted = motion is not null;
        ShowMotion();
    }

    // Each frame: the bar says when it is, and the skeleton drawn over the model goes with it.
    private void ShowMotion()
    {
        if (motion is null)
            return;
        Playback.Refresh();
        if (skeletonShown && motion.Time != bonesAt && surfaces is { } scene)
        {
            bonesAt = motion.Time;
            bones = new BoneShapes(motion.Posed(overlays.Skeletons), scene.Box, scene.Origin);
            DrawOverlays();
        }
    }

    private void SizePlayback()
    {
        double width = Math.Max(0, Viewport.Bounds.Width - 2 * PlaybackBar.Inset);
        if (Playback.Width != width)
            Playback.Width = width;
    }
}
