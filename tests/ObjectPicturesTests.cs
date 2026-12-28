using System.Collections.Concurrent;
using System.Numerics;
using HikariHopper.Core;
using HikariHopper.Rendering;
using HikariHopper.Rendering.World;

namespace HikariHopper.Tests;

/// <summary>The objects' pictures: made as they're wanted, from the side that shows the object, and kept on disk.</summary>
public sealed class ObjectPicturesTests : IDisposable
{
    private readonly string scratch = Directory.CreateTempSubdirectory("hh-object-pictures-").FullName;

    private string Kept => Path.Combine(scratch, "kept", "pictures.bin");

    public void Dispose()
    {
        try
        {
            Directory.Delete(scratch, recursive: true);
        }
        catch (IOException)
        {
        }
    }

    // A sign of one side, two metres across, facing along the normal: nothing of it is seen from behind or edge on.
    private static DrawableScene Sign(Vector3 normal)
    {
        Vector3 across = Vector3.Cross(Vector3.UnitZ, normal);
        return Model([-across, across, across + 2 * Vector3.UnitZ, 2 * Vector3.UnitZ - across], [0, 1, 2, 0, 2, 3]);
    }

    private static DrawableScene Model(Vector3[] corners, int[] triangles)
    {
        var mesh = new FiveFury.Drawables.DrawableMeshInput([.. corners], [.. triangles], "sign");
        var builder = new FiveFury.Drawables.DrawableBuilder { Name = "sign" };
        builder.Materials.Add(new FiveFury.Drawables.DrawableMaterialInput { Name = "sign", Shader = "default" });
        var model = new FiveFury.Drawables.DrawableModelInput();
        model.Meshes.Add(mesh);
        builder.Models.Add(model);
        return ModelContent.Read("sign.ydr", new FiveFury.Ydr.Ydr(builder.Build(FiveFury.GameTarget.Legacy), FiveFury.GameTarget.Legacy).Write()).Surfaces!;
    }

    [Fact]
    public void The_camera_comes_as_close_as_shows_an_object_whole()
    {
        // Long and thin, and tall and thin, as well as square, small and large.
        foreach (Vector3 size in new Vector3[] { new(1, 1, 1), new(.2f, 7.5f, 1), new(7.5f, .2f, 1), new(.05f, .05f, 12), new(.02f, .03f, .01f), new(300, 200, 90) })
        {
            DrawableScene scene = Box(size);
            var camera = new OrbitCamera();
            Assert.True(ObjectPictureView.Aim(camera, scene));
            float furthest = 0;
            foreach (SurfaceVertex vertex in scene.Vertices)
            {
                Vector3 to = vertex.Position + scene.Origin - camera.Eye;
                float depth = Vector3.Dot(to, camera.Forward);
                Assert.True(depth > camera.Near, $"{size}: {depth}");
                furthest = Math.Max(furthest, Math.Max(Math.Abs(Vector3.Dot(to, camera.Right)), Math.Abs(Vector3.Dot(to, camera.Up))) / depth / OrbitCamera.UsualTanHalf);
            }
            Assert.InRange(furthest, .85f, .92f);
        }
    }

    private static DrawableScene Box(Vector3 size)
    {
        Vector3[] corners = [.. Enumerable.Range(0, 8).Select(i => new Vector3(i & 1, i >> 1 & 1, i >> 2) * size)];
        return Model(corners, [0, 2, 1, 1, 2, 3, 4, 5, 6, 5, 7, 6, 0, 1, 4, 1, 5, 4, 2, 6, 3, 3, 6, 7, 0, 4, 2, 2, 4, 6, 1, 3, 5, 3, 7, 5]);
    }

    // Its objects are signs facing the way their hash says; hash 0 can't be read.
    private sealed class Signs(string root, string fingerprint) : WorldIndex(root, 0, new WorldLodGraph([]))
    {
        internal readonly ConcurrentDictionary<WorldAssetKey, int> Reads = new();
        internal readonly ManualResetEventSlim Let = new(true);

        public override string Fingerprint => fingerprint;

        public override DrawableScene LoadScene(WorldAssetKey key)
        {
            Reads.AddOrUpdate(key, 1, (_, count) => count + 1);
            Let.Wait(TimeSpan.FromSeconds(20));
            if (key.Hash == 0)
                throw new FileNotFoundException("no such sign");
            DrawableScene sign = Sign(new Vector3(MathF.Cos(key.Hash), MathF.Sin(key.Hash), 0));
            sign.Facts = new ObjectFacts((int)key.Hash, key.Hash % 2 == 0);
            return sign;
        }

        public override WorldAsset LoadAsset(WorldAssetKey key) => throw new NotSupportedException();

        public override Func<WorldLodNode, CancellationToken, WorldLodNode>? CreateGrass() => null;

        public override WorldFile? Locate(uint hash, byte extension) => null;

        public override Rendering.World.WorldEnvironment CreateEnvironment() => Rendering.World.WorldEnvironment.None;

        public override string NameOf(uint hash) => hash.ToString("X8");
    }

    private static WorldAssetKey Key(uint hash) => new(hash, 2);

    /// <summary>A picture, waited for; null when the object can't have one.</summary>
    internal static ObjectPicture? Make(ObjectPictures pictures, WorldAssetKey key)
    {
        using var done = new ManualResetEventSlim();
        ObjectPicture? made = null;
        void Made(WorldAssetKey which, ObjectPicture? picture)
        {
            if (which != key)
                return;
            made = picture;
            done.Set();
        }
        pictures.Made += Made;
        pictures.Want([key]);
        Assert.True(done.Wait(TimeSpan.FromSeconds(30)), $"no picture of {key} in time");
        pictures.Made -= Made;
        return made;
    }

    /// <summary>How much of a picture isn't its background, which its corner is.</summary>
    internal static double Coverage(ObjectPicture picture)
    {
        byte[] p = picture.Pixels;
        Assert.Equal(ObjectPictures.Size * ObjectPictures.Size * 4, p.Length);
        int covered = 0;
        for (int i = 0; i < p.Length; i += 4)
            if (Math.Abs(p[i] - p[0]) + Math.Abs(p[i + 1] - p[1]) + Math.Abs(p[i + 2] - p[2]) > 12)
                covered++;
        return covered / (p.Length / 4.0);
    }

    [Fact]
    public void Its_picture_shows_an_object_whichever_way_it_faces()
    {
        TestGpu.Device();
        var index = new Signs(scratch, "");
        using var pictures = new ObjectPictures(index);
        foreach (uint hash in new uint[] { 1, 2, 3, 4, 5, 6 })
        {
            ObjectPicture picture = Assert.IsType<ObjectPicture>(Make(pictures, Key(hash)));
            Assert.InRange(Coverage(picture), .25, .95);
            Assert.Same(picture, pictures.Find(Key(hash)));
        }
        // Kept, so not made again.
        pictures.Want([Key(1)]);
        Assert.Null(Make(pictures, Key(0)));
        Assert.True(pictures.HasNone(Key(0)));
        Assert.Null(pictures.FactsOf(Key(0)));
        Assert.Equal(1, index.Reads[Key(1)]);
    }

    [Fact]
    public void Pictures_are_kept_on_disk_until_the_game_changes()
    {
        TestGpu.Device();
        byte[] Take(Signs index)
        {
            using var pictures = new ObjectPictures(index, path: Kept);
            ObjectPicture picture = Make(pictures, Key(2))!;
            // What its model carries is kept with it.
            Assert.Equal(new ObjectFacts(2, true), picture.Facts);
            Assert.Equal(picture.Facts, pictures.FactsOf(Key(2)));
            return picture.Pixels;
        }
        var first = new Signs(scratch, "game");
        byte[] made = Take(first);
        Assert.Equal(1, first.Reads[Key(2)]);
        // Written just after it's given.
        Assert.True(SpinWait.SpinUntil(() => new ObjectPictureStore(Kept, $"hh-object-pictures-2|{ObjectPictures.Size}|game").Read(Key(2)) is not null, 10_000));
        var second = new Signs(scratch, "game");
        byte[] read = Take(second);
        Assert.Empty(second.Reads);
        Assert.InRange(made.Zip(read, (a, b) => Math.Abs(a - b)).Average(), 0, 4);
        var changed = new Signs(scratch, "game, patched");
        Take(changed);
        Assert.Equal(1, changed.Reads[Key(2)]);
    }

    [Fact]
    public void Only_the_pictures_still_wanted_are_made_and_the_world_is_let_go_of_after()
    {
        TestGpu.Device();
        var index = new Signs(scratch, "");
        index.Let.Reset();
        var pictures = new ObjectPictures(index);
        var made = new ConcurrentBag<WorldAssetKey>();
        pictures.Made += (key, _) => made.Add(key);
        // Scrolled past: the few being read when others are wanted are made, the rest aren't.
        pictures.Want(Enumerable.Range(1, 500).Select(hash => Key((uint)hash)));
        Assert.True(SpinWait.SpinUntil(() => !index.Reads.IsEmpty, 10_000));
        pictures.Want([Key(1000)]);
        index.Let.Set();
        Assert.True(SpinWait.SpinUntil(() => made.Contains(Key(1000)), 30_000));
        Assert.InRange(index.Reads.Count, 2, 10);
        index.Retire();
        Assert.False(index.WhenClosed.IsCompleted);
        pictures.Dispose();
        Assert.True(index.WhenClosed.Wait(TimeSpan.FromSeconds(20), TestContext.Current.CancellationToken));
        // Of a world already closed, none.
        using var late = new ObjectPictures(index);
        late.Want([Key(1)]);
        Assert.Null(late.Find(Key(1)));
    }

    [Fact]
    public void The_file_goes_on_after_a_write_cut_short_and_after_it_is_deleted()
    {
        byte[] one = [1, 2, 3], two = [4, 5], three = [6, 7, 8, 9];
        var store = new ObjectPictureStore(Kept, "game");
        Assert.Null(store.Read(Key(1)));
        store.Write(Key(1), one);
        store.Write(new WorldAssetKey(1, 4, 7, 8), two);
        Assert.Equal(one, store.Read(Key(1)));
        Assert.Equal(two, store.Read(new WorldAssetKey(1, 4, 7, 8)));
        // The last picture's end missing.
        using (FileStream file = File.OpenWrite(Kept))
            file.SetLength(file.Length - 1);
        var again = new ObjectPictureStore(Kept, "game");
        Assert.Equal(one, again.Read(Key(1)));
        Assert.Null(again.Read(new WorldAssetKey(1, 4, 7, 8)));
        again.Write(Key(3), three);
        Assert.Equal(three, new ObjectPictureStore(Kept, "game").Read(Key(3)));
        Assert.Equal(one, new ObjectPictureStore(Kept, "game").Read(Key(1)));
        // Deleted under it, by the settings.
        File.Delete(Kept);
        Assert.Null(again.Read(Key(1)));
        again.Write(Key(1), two);
        Assert.Equal(two, again.Read(Key(1)));
        Assert.Null(again.Read(Key(3)));
        // Another game's, or this one's patched.
        var other = new ObjectPictureStore(Kept, "patched");
        Assert.Null(other.Read(Key(1)));
        other.Write(Key(3), three);
        Assert.Equal(three, other.Read(Key(3)));
        Assert.Null(new ObjectPictureStore(Kept, "game").Read(Key(1)));
    }
}
