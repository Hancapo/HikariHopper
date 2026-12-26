using System.Numerics;
using FiveFury;
using FiveFury.Assets;
using FiveFury.Cryptography;
using HikariHopper.Core;
using HikariHopper.Rendering;
using HikariHopper.Rendering.World;

namespace HikariHopper.Tests;

public sealed class ConnectorTests
{
    [Fact]
    public void Stunt_piece_ends_follow_the_mesh_including_the_road_above_the_pivot_and_each_branch()
    {
        string root = TestGames.Legacy();
        var target = File.Exists(Path.Combine(root, "GTA5.exe")) ? GameTarget.Legacy : GameTarget.Enhanced;
        var keys = new Rpf7Keys(GameKeys.Load(Path.Combine(root, target == GameTarget.Legacy ? "GTA5.exe" : "GTA5_Enhanced.exe")));
        using var game = GameInstallation.Open(root, target, keys.Crypto,
            new GameInstallationOptions { DlcLevel = DlcLevel.All, DlcPacks = ["mpstunt"] });
        WorldConnector[] Ends(string piece, int count = 2) => ReadEnds("stt_prop_stunt_" + piece, count);
        WorldConnector[] Track(string piece, int count = 2) => ReadEnds("stt_prop_track_" + piece, count);
        WorldConnector[] ReadEnds(string name, int count)
        {
            var file = game.FileSystem.Resolve(new CommonFury.Hashing.Hash32(name), GameFileType.Ydr).Value!;
            var drawable = FiveFury.Ydr.Ydr.Read(file.ReadStandalone()).Drawable;
            var ends = GtaStuntConnectors.Find(name, GtaScene.Build(drawable, []));
            Assert.Equal(count, ends.Length);
            foreach (var end in ends)
            {
                Assert.Equal(1, end.Out.Length(), 4);
                Assert.Equal(1, end.Up.Length(), 4);
                Assert.Equal(0, Vector3.Dot(end.Out, end.Up), 4);
            }
            return ends;
        }

        var tube = Ends("tube_s");
        Assert.Equal(24, tube[0].Width, 2);
        Assert.True(tube[0].Center.X < -44 && tube[1].Center.X > 44);
        var bend = Ends("tube_crn");
        Assert.Equal(0, Vector3.Dot(bend[0].Out, bend[1].Out), 3);
        Ends("tube_fork", 3);
        Ends("tube_cross", 4);
        Ends("tube_speed");
        var road = Ends("track_straight");
        Assert.Equal(50, road[0].Center.Z, 2);
        Assert.False(road[0].Fits(tube[0]));
        Assert.False(road[0].Fits(Ends("track_dwshort")[0]));
        var link = Ends("track_dwlink");
        Assert.True(link[0].Fits(road[0]));
        Assert.False(link[1].Fits(road[0]));
        Ends("track_fork", 3);
        Ends("track_turn");
        Ends("track_dwturn");
        var uturn = Ends("track_uturn");
        Assert.True(Vector3.Dot(uturn[0].Out, uturn[1].Out) > .999f);
        Assert.True(Vector3.Distance(uturn[0].Center, uturn[1].Center) > 80);
        var slope = Ends("track_slope30");
        Assert.True(slope[1].Center.Z - slope[0].Center.Z > 50);
        Assert.Contains(Ends("jump45"), end => end.Out.Z > .5f);

        // The other Cunning Stunts road family has a thinner deck and separate blue shoulders.
        var cross = Track("cross", 4);
        var curve = Track("bend_l");
        var chicane = Track("chicane_r");
        Track("fork", 3);
        Track("cross_bar", 4);
        Track("bend_180d");
        Assert.All(cross, arm => Assert.True(arm.Fits(curve[0]) && arm.Fits(chicane[1])));
        Assert.Equal(16.94f, cross[0].Width, 2);
        Assert.Equal(.199f, cross[0].Center.Z, 2);
        var north = cross.MaxBy(end => end.Out.Y);
        var joined = curve[0].Transformed(curve[0].Join(north, 0));
        Assert.True(joined.Meets(north));
        Assert.True(Vector3.Distance(joined.Up, north.Up) < .001f);
        var transition = Track("tube_01");
        Assert.True(transition[0].Fits(cross[0]));
        Assert.True(transition[1].Fits(tube[0]));
        var deep = Track("tube_02");
        Assert.True(deep[0].Fits(road[0]));
        Assert.True(deep[1].Fits(tube[0]));
        var adapter = Track("link");
        Assert.True(adapter[0].Fits(road[0]));
        Assert.True(adapter[1].Fits(cross[0]));
        Track("jump_01b", 0);
        Track("speedup", 0);
    }

    [Fact]
    public void A_join_matches_banked_frames_and_twists_without_moving_the_seam()
    {
        WorldConnector source = new(ConnectorKind.Track, new(0, -45, 50), -Vector3.UnitY, Vector3.UnitZ, 15);
        var target = source.Transformed(Matrix4x4.CreateFromYawPitchRoll(.7f, .4f, .3f) * Matrix4x4.CreateTranslation(50, 10, 4));
        WorldConnector placed = source.Transformed(source.Join(target, 0));
        Assert.True(Vector3.Distance(target.Center, placed.Center) < .001f);
        Assert.True(Vector3.Distance(-target.Out, placed.Out) < .001f);
        Assert.True(Vector3.Distance(target.Up, placed.Up) < .001f);
        var rolled = source.Transformed(source.Join(target, MathF.PI / 2));
        Assert.True(Vector3.Distance(target.Center, rolled.Center) < .001f);
        Assert.Equal(0, Vector3.Dot(target.Up, rolled.Up), 4);
    }

    [Fact]
    public void Handles_pick_air_in_the_opening_but_skip_seams_incompatible_widths_and_points_behind_the_eye()
    {
        var camera = new OrbitCamera();
        camera.Place(new(0, -10, 0), -MathF.PI / 2, 0);
        WorldConnector end = new(ConnectorKind.Tube, Vector3.Zero, Vector3.UnitX, Vector3.UnitZ, 24);
        var handles = new ConnectorHandles();
        handles.Candidates.AddRange([end, end with { Center = new(0, -15, 0) }, end with { Width = 12 }]);
        void Hover(float x) => handles.Update(camera, 800, 600, new(x, 300), [end], null);
        Hover(440);
        Assert.True(handles.Shown);
        Assert.Null(handles.Target);
        Hover(406);
        Assert.Equal(end, handles.Target);
        handles.Candidates.Add(end with { Out = -end.Out });
        Hover(400);
        Assert.False(handles.Shown);
        Assert.Null(handles.Target);
        handles.Update(camera, 800, 600, new(400, 300), [end], end);
        Assert.Null(handles.Target);
    }
}
