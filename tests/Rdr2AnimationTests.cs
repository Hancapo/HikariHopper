using System.Numerics;
using HikariHopper.Core;
using HikariHopper.Rendering;
using HikariHopper.Rendering.Animation;
using HikariHopper.Rendering.World;
using RedFury.Animations;
using RedFury.Textures;
using Jenkins = RedFury.Hashing.Jenkins;

namespace HikariHopper.Tests;

/// <summary>Red Dead Redemption 2's objects as their clips move them.</summary>
public sealed class Rdr2AnimationTests
{
    // Eleven frames in a third of a second: a bone that goes a metre up at each, and turns; and a texture that goes a tenth down.
    private static RedFury.Ycd.Ycd Clips()
    {
        float[] steps = [.. Enumerable.Range(0, 11).Select(frame => (float)frame)];
        static SequenceTrack Track(params AnimationChannel[] channels)
        {
            var track = new SequenceTrack();
            track.Channels.AddRange(channels);
            return track;
        }
        static RedFury.Animations.Animation Of(AnimationTrackInfo[] tracks, SequenceTrack[] channels)
        {
            var animation = new RedFury.Animations.Animation { FrameCount = 11, FramesPerChunk = 64, Duration = 10 / 30f };
            animation.Tracks.AddRange(tracks);
            var sequence = new AnimationSequence(11);
            sequence.Tracks.AddRange(channels);
            animation.Sequences.Add(sequence);
            animation.RecalculateSignature();
            return animation;
        }
        var clips = new RedFury.Ycd.Ycd { Name = "props" };
        clips.AddClip("wheel", Of([new(77, AnimationTrackId.BoneTranslation, AnimationTrackFormat.Vector3), new(77, AnimationTrackId.BoneRotation, AnimationTrackFormat.Quaternion)],
            [Track(new StaticFloatChannel(0, 0), new StaticFloatChannel(0, 1), new RawFloatChannel(steps, 2)), Track(new StaticQuaternionChannel(new Vector3(0, 0, MathF.Sqrt(.5f))))]));
        clips.AddClip("fall", Of([new(0, AnimationTrackId.ShaderSlideV, AnimationTrackFormat.Float)], [Track(new RawFloatChannel([.. steps.Select(step => step / 10)]))]));
        return RedFury.Ycd.Ycd.Read(clips.Write());
    }

    [Fact]
    public void An_objects_clip_moves_its_bones_or_scrolls_its_texture()
    {
        RedFury.Ycd.Ycd clips = Clips();
        SceneAnimation wheel = Assert.IsType<SceneAnimation>(Rdr2Animation.Read(clips, Jenkins.Hash("wheel")));
        Assert.Empty(wheel.Textures);
        Assert.True(wheel.Bones!.Moves(77));
        Assert.False(wheel.Bones.Moves(0));
        var pose = new RigPose([new RigBone(-1, 0, Vector3.One, Quaternion.Identity, Vector3.One), new RigBone(0, 77, default, Quaternion.Identity, new Vector3(2))]);
        // Between two frames, between both.
        wheel.Bones.Sample(2.5f / 30, pose);
        Assert.Equal(Vector3.One, pose.Bones[0].Position);
        Assert.True(Vector3.Distance(new Vector3(0, 0, 2.5f), pose.Bones[1].Position) < 1e-4f);
        Assert.True(MathF.Abs(pose.Bones[1].Rotation.Z - MathF.Sqrt(.5f)) < 1e-4f);
        Assert.Equal(new Vector3(2), pose.Bones[1].Scale);

        SceneAnimation fall = Assert.IsType<SceneAnimation>(Rdr2Animation.Read(clips, Jenkins.Hash("fall")));
        Assert.Null(fall.Bones);
        TextureClip water = Assert.Single(fall.Textures);
        Assert.Equal((0, 10 / 30f), (water.Material, water.Duration));
        // By whole frames, down it alone.
        Vector2 at = water.Sample(2.6f / 30).Of(new Vector2(.25f, .5f));
        Assert.True(Vector2.Distance(new Vector2(.25f, .7f), at) < 1e-4f, $"{at}");
        Assert.Null(Rdr2Animation.Read(clips, Jenkins.Hash("another")));
    }

    [Fact]
    public void A_dictionary_opened_by_itself_animates_the_models_beside_it()
    {
        byte[] file = Clips().Write();
        AnimationContents contents = Rdr2Animation.Contents(file, ["wheel.yft", "wheel.ydr", $"0x{Jenkins.Hash("fall"):X8}.ydr", "another.ydr"]);
        // One a name, the first; a model without a name is known by its hash.
        Assert.Equal([$"0x{Jenkins.Hash("fall"):X8}.ydr", "wheel.yft"], contents.Objects.Select(item => item.File));
        Assert.Equal((false, 1), (contents.Objects[0].Animation.Bones is not null, contents.Objects[0].Animation.Textures.Count));
        Assert.True(contents.Objects[1].Animation.Bones is not null);
        Assert.Equal(["fall", "wheel"], contents.Clips.Select(clip => clip.Name));
    }

    /// <summary>What the game animates by itself, over the installed game: each moves, no farther than it's large, and stays whole.</summary>
    [Fact]
    [Trait("Category", "Integration")]
    public async Task Every_object_the_game_animates_by_itself_moves()
    {
        string game = TestGames.Rdr2();
        RedFury.Rpf.Rdr2Crypto crypto = Rdr2Keys.Bundled.Crypto;
        RpfTextureCatalog catalog = RedFury.World.WorldGameSource.ForGame(game, crypto).CreateBaseCatalog();
        catalog.Scan(TestContext.Current.CancellationToken);
        using var reads = new Rdr2WorldReads(catalog, crypto);
        var index = new Rdr2TextureIndex(game, crypto);
        int bones = 0, textures = 0;
        foreach (string name in new[] { "s_strwaterwheel", "p_fanceiling01x", "p_windmill_med_02b", "p_enginefactory01x", "a_water_01_vfx_sb_037", "l_14_cavepoison_scroll" })
        {
            uint hash = Jenkins.Hash(name);
            byte extension = catalog.Find(hash, 3).Count > 0 ? (byte)3 : (byte)2;
            // The viewer's way to its clips, which the game's archetypes say.
            Assert.True(await index.ClipsFor(hash) is { } clips && clips.Name == hash, name);
            var key = new WorldAssetKey(hash, extension);
            WorldAsset asset = Rdr2WorldAssets.Load(key, reads, new WorldMovingObject(hash, Jenkins.Hash(name[0] == 'a' ? "a_water_01_vfx" : name[0] == 'l' ? "l_14_cave_int" : Dictionary(name)), true, true));
            Assert.True(asset.Animation is not null, name);
            VertexMotion<WorldVertex> motion = asset.Motion()!;
            WorldVertex[] rest = asset.Layout.Vertices;
            float size = rest.Max(vertex => Vector3.Distance(vertex.Position, asset.Scene.Origin));
            Assert.True(motion.Pose((asset.Animation!.Bones?.Duration ?? 0) * .3f, .5f), name);
            Assert.NotEmpty(motion.Changed());
            float farthest = rest.Zip(motion.Vertices, (was, now) => Vector3.Distance(was.Position, now.Position)).Max(), shifted = rest.Zip(motion.Vertices, (was, now) => Vector2.Distance(was.Uv0, now.Uv0)).Max();
            Assert.True(float.IsFinite(farthest) && farthest <= 2.5f * size, $"{name}: {farthest} of {size}");
            Assert.True(farthest > .01f || shifted > .01f, $"{name}: {farthest}, {shifted}");
            bones += asset.Animation.Bones is null ? 0 : 1;
            textures += asset.Animation.Textures.Count;
        }
        Assert.Equal((4, 2), (bones, textures));

        static string Dictionary(string name) => name switch { "s_strwaterwheel" => "s_set_pieces", "p_fanceiling01x" => "p_office", "p_windmill_med_02b" => "p_watertower", _ => "s_lev_des_skin" };
    }
}
