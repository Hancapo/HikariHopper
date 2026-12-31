using System.Numerics;
using Avalonia.Headless.XUnit;
using CommonFury.Animations;
using CommonFury.Hashing;
using CommonFury.Vertices;
using FiveFury;
using FiveFury.Animations;
using FiveFury.Drawables;
using FiveFury.Ycd;
using FiveFury.Yft;
using HikariHopper.Gpu;
using HikariHopper.Rendering;
using HikariHopper.Rendering.Animation;
using HikariHopper.ViewModels;

namespace HikariHopper.Tests;

/// <summary>Models as their game's animation moves them, and the bar they're played from.</summary>
public sealed class ModelAnimationTests
{
    // A post with an arm a metre up it, and a hand a metre along the arm.
    private static Skeleton Bones()
    {
        var skeleton = new Skeleton();
        skeleton.Bones.Add(new Bone { Name = "post", Tag = 0, Index = 0, ParentIndex = -1 });
        skeleton.Bones.Add(new Bone { Name = "arm", Tag = 77, Index = 1, ParentIndex = 0, Translation = Vector3.UnitZ });
        skeleton.Bones.Add(new Bone { Name = "hand", Tag = 78, Index = 2, ParentIndex = 1, Translation = Vector3.UnitX });
        return skeleton;
    }

    // A triangle bound whole to each bone; or, skinned, one whose corners follow the post, the arm and both.
    private static Drawable Post(bool skinned = false)
    {
        var builder = new DrawableBuilder { Name = "post", Skeleton = Bones() };
        builder.Materials.Add(new DrawableMaterialInput { Name = "surface", Shader = "default" });
        for (int i = 0; i < (skinned ? 1 : 3); i++)
        {
            var mesh = new DrawableMeshInput([new(0, 0, 0), new(1, 0, 0), new(0, 1, 0)], [0, 1, 2], "surface");
            var model = new DrawableModelInput { SkeletonBinding = new SkeletonBinding(0, (byte)(skinned ? 1 : 0), 0, (byte)i) };
            if (skinned)
            {
                mesh.SetChannel(VertexSemantic.BlendIndices, [new(0, 0, 0, 0), new(1, 0, 0, 0), new(0, 1, 0, 0)]);
                mesh.SetChannel(VertexSemantic.BlendWeights, [Vector4.UnitX, Vector4.UnitX, new(.5f, .5f, 0, 0)]);
            }
            model.Meshes.Add(mesh);
            builder.Models.Add(model);
        }
        return builder.Build(GameTarget.Legacy);
    }

    // The arm slides two metres along X in two seconds.
    private static byte[] Slide(string name = "post")
    {
        var animation = new Animation { FrameCount = 3, FramesPerChunk = 64, Duration = 2 };
        animation.Tracks.Add(new(77, AnimationTrackId.BoneTranslation, AnimationTrackFormat.Vector3));
        var track = new SequenceTrack();
        track.Channels.Add(new RawFloatChannel([0, 1, 2]));
        track.Channels.Add(new StaticFloatChannel(0, 1));
        track.Channels.Add(new StaticFloatChannel(1, 2));
        var sequence = new AnimationSequence(3);
        sequence.Tracks.Add(track);
        animation.Sequences.Add(sequence);
        var dictionary = new Ycd(GameTarget.Legacy);
        dictionary.AddClip(name, animation);
        return dictionary.Write();
    }

    private static SceneClip Clip() => Assert.IsAssignableFrom<SceneClip>(GtaClip.Read(Slide(), GameTarget.Legacy, "post"));

    [Fact]
    public void An_objects_clip_is_the_one_of_its_name()
    {
        SceneClip clip = Clip();
        Assert.Equal(("post", 2f), (clip.Name, clip.Duration));
        Assert.True(clip.Moves(77));
        Assert.False(clip.Moves(78));
        Assert.Null(GtaClip.Read(Slide(), GameTarget.Legacy, "another"));
    }

    [Fact]
    public void What_is_bound_to_a_bone_goes_with_it_and_with_those_above_it()
    {
        DrawableScene scene = GtaScene.Build(Post(), []);
        ModelMotion motion = Assert.IsType<ModelMotion>(ModelMotion.Of(scene, Clip()));
        // At its start it's as it rests: nothing to write.
        Assert.False(motion.Advance(0));
        Assert.True(motion.Advance(.5f));
        Assert.Equal([(3, 6)], motion.Moved());
        for (int i = 0; i < scene.Vertices.Length; i++)
            Assert.True(Vector3.Distance(scene.Vertices[i].Position + (i < 3 ? default : new Vector3(.5f, 0, 0)), motion.Vertices[i].Position) < 1e-4f, $"{i}: {motion.Vertices[i].Position}");
        // Its skeleton, as drawn over it, is where its bones are.
        SceneSkeleton posed = Assert.Single(motion.Posed(scene.Overlays.Skeletons));
        Assert.True(Vector3.Distance(new Vector3(1.5f, 0, 1), posed.Bones[2].At) < 1e-4f);
        Assert.Equal(new Vector3(1, 0, 1), scene.Overlays.Skeletons[0].Bones[2].At);
    }

    [Fact]
    public void A_skinned_vertex_goes_with_its_bones_by_how_much_it_follows_each()
    {
        DrawableScene scene = GtaScene.Build(Post(skinned: true), []);
        ModelMotion motion = Assert.IsType<ModelMotion>(ModelMotion.Of(scene, Clip()));
        Assert.True(motion.Advance(1));
        Assert.Equal([0f, 1f, .5f], scene.Vertices.Zip(motion.Vertices, (rest, now) => MathF.Round(now.Position.X - rest.Position.X, 3)));
    }

    [Fact]
    public void A_fragments_pieces_go_with_the_bone_theyre_at_but_not_what_it_leaves_broken()
    {
        var fragment = new Yft { MainDrawable = new FragmentDrawable(Post()) };
        var physics = new PhysicsLod();
        physics.Children.Add(new PhysicsChild { BoneId = 77, UndamagedDrawable = new FragmentDrawable(Post()), DamagedDrawable = new FragmentDrawable(Post()) });
        fragment.PhysicsLods[0] = physics;
        DrawableScene scene = GtaScene.Build(FragmentModels.Of(fragment, "post"), TextureLookup.None);
        ModelMotion motion = Assert.IsType<ModelMotion>(ModelMotion.Of(scene, Clip()));
        motion.Advance(1);
        // Of the main one, what's bound to the arm and the hand; the piece at the arm, whole; not the broken one.
        Assert.Equal([0f, 1f, 1f, 1f, 1f, 1f, 0f, 0f, 0f],
            Enumerable.Range(0, 9).Select(triangle => MathF.Round(motion.Vertices[triangle * 3].Position.X - scene.Vertices[triangle * 3].Position.X, 3)));
    }

    [Fact]
    public void It_begins_again_at_its_end_or_stops_there()
    {
        ModelMotion motion = ModelMotion.Of(GtaScene.Build(Post(), []), Clip())!;
        motion.Speed = 2;
        motion.Advance(.75f);
        Assert.Equal(1.5f, motion.Time);
        motion.Advance(.5f);
        Assert.Equal(.5f, motion.Time);
        motion.Loops = false;
        motion.Advance(1);
        Assert.Equal((2f, false), (motion.Time, motion.Playing));
        // Played again, from its start; paused in the middle, from there.
        motion.Play();
        Assert.Equal((0f, true), (motion.Time, motion.Playing));
        motion.Advance(.25f);
        motion.Playing = false;
        Assert.True(!motion.Advance(1) || motion.Time == .5f);
        motion.Play();
        Assert.Equal(.5f, motion.Time);
    }

    [Fact]
    public void A_model_whose_bones_the_clip_doesnt_know_stays_still()
    {
        var other = new Skeleton();
        other.Bones.Add(new Bone { Name = "post", Tag = 0, Index = 0, ParentIndex = -1 });
        Assert.Null(ModelMotion.Of(GtaScene.Build(FiveFury.Ydr.Ydr.Read(TestDrawables.Triangle(skeleton: other)).Drawable, []), Clip()));
        Assert.Null(ModelMotion.Of(GtaScene.Build(FiveFury.Ydr.Ydr.Read(TestDrawables.Triangle()).Drawable, []), Clip()));
    }

    [Fact]
    public void Bones_are_placed_whatever_their_order_and_one_hung_from_itself_ends()
    {
        var pose = new RigPose(
        [
            new RigBone(1, 1, Vector3.UnitX, Quaternion.Identity, Vector3.One),
            new RigBone(-1, 2, Vector3.UnitY, Quaternion.Identity, new Vector3(2)),
            new RigBone(3, 3, Vector3.UnitZ, Quaternion.Identity, Vector3.One),
            new RigBone(2, 4, Vector3.UnitZ, Quaternion.Identity, Vector3.One),
        ]);
        pose.Place();
        Assert.Equal(new Vector3(2, 1, 0), pose.Placed[0].Translation);
        Assert.True(float.IsFinite(pose.Placed[3].Translation.Length()));
    }

    [Fact]
    public void In_the_viewer_the_model_is_drawn_and_picked_where_its_clip_has_it()
    {
        GpuDevice gpu = TestGpu.Device();
        lock (gpu.Gate)
        {
            using var renderer = new ViewportRenderer(gpu);
            renderer.Resize(64, 64);
            DrawableScene scene = GtaScene.Build(Post(), []);
            renderer.Show(scene);
            Assert.False(renderer.ModelMoves);
            ModelMotion motion = ModelMotion.Of(scene, Clip())!;
            renderer.Animate(motion);
            Texture target = gpu.Device.CreateTexture(new TextureDescriptor
            {
                Usage = TextureUsage.RenderAttachment,
                Dimension = TextureDimension.D2,
                Size = new Extent3D(64, 64, 1),
                Format = renderer.PresentFormat,
                MipLevelCount = 1,
                SampleCount = 1,
            });
            TextureView view = target.CreateView();
            renderer.FrameSeconds = 1.5f;
            renderer.RenderTo(view);
            Assert.Equal(1.5f, motion.Time);
            // The arm's triangle, a metre up, is a metre and a half along: over nothing where it rested.
            var visibility = new PartVisibility(scene);
            Vector3 over = new(1.6f, .2f, 1.5f);
            Assert.True(renderer.ModelMoves);
            Assert.Equal("arm", scene.Parts[visibility.PartAt(over, -Vector3.UnitZ, renderer.ModelVertex)!.Value].Group);
            Assert.NotEqual("arm", visibility.PartAt(over, -Vector3.UnitZ) is { } rested ? scene.Parts[rested].Group : "");
            // Another model shown is its own.
            renderer.Show(scene);
            Assert.False(renderer.ModelMoves);
            target.Destroy();
        }
    }

    [AvaloniaFact]
    public void A_model_with_an_animation_has_the_bar_to_play_it_and_one_without_doesnt()
    {
        byte[] ydr = new FiveFury.Ydr.Ydr(Post(), GameTarget.Legacy).Write();
        var asked = new TaskCompletionSource<SceneClip?>();
        var viewer = new Views.ModelViewer(new ModelFile("post.ydr", ydr) { GameClip = asked.Task });
        Wait(() => viewer.Reading.IsCompleted);
        Assert.False(viewer.PlaybackOverlay.IsWanted);
        // The game's tables can come later than the model.
        asked.SetResult(Clip());
        Wait(() => viewer.AnimationAdded.IsCompleted);
        Assert.True(viewer.PlaybackOverlay.IsWanted);
        ModelMotion motion = viewer.Motion!;
        Assert.True(motion is { Playing: true, Loops: true, Speed: 1 });
        Assert.Equal(("0.0 / 2.0 s", "pause"), (viewer.Playback.TimeText, viewer.Playback.PlayButton.IconKind));

        // Space pauses it, and plays it again.
        Assert.True(viewer.Shortcut(' '));
        Assert.Equal((false, "play"), (motion.Playing, viewer.Playback.PlayButton.IconKind));
        Assert.True(viewer.Shortcut(' '));
        // Held by its track it stays where the pointer has it, and goes on from there.
        viewer.Playback.Track.Arrange(new Avalonia.Rect(0, 0, 200, 24));
        viewer.Playback.Track.Hold(true);
        viewer.Playback.Track.MoveTo(viewer.Playback.Track.Bounds.Width * .75);
        Assert.Equal((1.5f, false, "pause"), (motion.Time, motion.Playing, viewer.Playback.PlayButton.IconKind));
        Assert.Equal("1.5 / 2.0 s", viewer.Playback.TimeText);
        viewer.Playback.Track.MoveTo(900);
        Assert.Equal(2, motion.Time);
        viewer.Playback.Track.Hold(false);
        Assert.True(motion.Playing);
        viewer.Playback.SetSpeed(.5f);
        Assert.Equal(.5f, motion.Speed);

        var still = new Views.ModelViewer(new ModelFile("post.ydr", ydr) { GameClip = Task.FromResult<SceneClip?>(null) });
        Wait(() => still.Reading.IsCompleted && still.AnimationAdded.IsCompleted);
        Assert.False(still.PlaybackOverlay.IsWanted);
        Assert.False(still.Shortcut(' '));
    }

    [AvaloniaFact]
    public void Shown_again_with_more_textures_it_goes_on_from_where_it_was()
    {
        byte[] ydr = new FiveFury.Ydr.Ydr(Post(), GameTarget.Legacy).Write();
        var viewer = new Views.ModelViewer(new ModelFile("post.ydr", ydr) { GameClip = Task.FromResult<SceneClip?>(Clip()) });
        Wait(() => viewer.Reading.IsCompleted && viewer.AnimationAdded.IsCompleted);
        ModelMotion before = viewer.Motion!;
        (before.Time, before.Playing, before.Speed) = (1.25f, false, 2);
        viewer.ShaderEdits.Split(((GtaSceneEditing)viewer.Surfaces!.Editing!).Geometries[0], ((GtaSceneEditing)viewer.Surfaces.Editing).SourceLists[0], ((GtaSceneEditing)viewer.Surfaces.Editing).Sources[0]);
        viewer.Undo();
        Assert.NotSame(before, viewer.Motion);
        Assert.Equal((1.25f, false, 2f), (viewer.Motion!.Time, viewer.Motion.Playing, viewer.Motion.Speed));
        Assert.Same(viewer.Motion, viewer.Playback.Motion);
    }

    [Theory]
    [InlineData(2, 200, 1)]
    [InlineData(13.2f, 900, 1)]
    [InlineData(47, 200, 2)]
    [InlineData(47, 100, 5)]
    [InlineData(4000, 400, 300)]
    public void Its_ticks_never_run_together(float duration, double width, int step) => Assert.Equal(step, Views.PlaybackTrack.Step(duration, width));

    private static void Wait(Func<bool> done)
    {
        var clock = System.Diagnostics.Stopwatch.StartNew();
        while (!done() && clock.ElapsedMilliseconds < 10_000)
            TestWait.Pump(10);
        Assert.True(done());
    }
}
