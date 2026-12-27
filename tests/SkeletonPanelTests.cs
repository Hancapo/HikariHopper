using System.Numerics;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using HikariHopper.Rendering;
using HikariHopper.Views;

namespace HikariHopper.Tests;

public sealed class SkeletonPanelTests
{
    private static SceneBone Bone(int index, int parent, string name, BoneFreedom rotates = default) =>
        new(index, parent, name, 100 + index, new Vector3(0, index * .5f, -.0001f), Quaternion.CreateFromAxisAngle(Vector3.UnitZ, MathF.PI / 2), Vector3.One, new Vector3(0, 0, index), rotates);

    // A root with a spine that has an arm and a neck, and a hip.
    private static SceneSkeleton Rig(string name = "rig") => new(name,
    [
        Bone(0, -1, "root"), Bone(1, 0, "spine"), Bone(2, 1, "arm", new BoneFreedom(BoneAxes.X | BoneAxes.Z, true, new Vector3(-10, 0, 0), new Vector3(20, 0, 5))),
        Bone(3, 1, "neck"), Bone(4, 0, "hip", new BoneFreedom(BoneAxes.Z, true, new Vector3(0, 0, -72), Vector3.Zero)),
    ]);

    private static (SkeletonPanel Panel, Avalonia.Controls.Window Window) Show(params SceneSkeleton[] skeletons)
    {
        var panel = new SkeletonPanel { Skeletons = skeletons };
        var window = new Avalonia.Controls.Window { Width = 264, Height = 700, Content = panel };
        window.Show();
        window.CaptureRenderedFrame();
        return (panel, window);
    }

    private static string[] Names(SkeletonPanel panel) => [.. panel.Lines.Select(panel.NameOf)];

    [AvaloniaFact]
    public void The_bones_are_listed_each_under_the_one_it_hangs_from()
    {
        (SkeletonPanel panel, _) = Show(Rig());
        Assert.Equal(["root", "spine", "arm", "neck", "hip"], Names(panel));
        Assert.Equal([0, 1, 2, 2, 1], panel.Lines.Select(line => line.Depth));
        Assert.Equal(["root", "spine", "arm", "neck", "hip"], panel.Rows.Select(row => row.Text));
        // The spine's level runs on past the arm and the neck to the hip.
        Assert.Equal([0ul, 1, 3, 1, 0], panel.Lines.Select(line => line.Runs));
        panel.Click(panel.Lines[1], chevron: true, twice: false);
        Assert.Equal(["root", "spine", "hip"], Names(panel));
        Assert.Null(panel.Picked);
        panel.ExpandAll(false);
        Assert.Equal(["root"], Names(panel));
        panel.ExpandAll(true);
        Assert.True(panel.AllExpanded);
    }

    [AvaloniaFact]
    public void The_filter_keeps_what_it_finds_and_what_that_hangs_from()
    {
        (SkeletonPanel panel, _) = Show(Rig());
        panel.Filter.Text = "NECK";
        Assert.Equal(["root", "spine", "neck"], Names(panel));
        Assert.Equal([false, false, true], panel.Lines.Select(line => line.Found));
        // A tag finds its bone.
        panel.Filter.Text = "104";
        Assert.Equal(["root", "hip"], Names(panel));
        panel.Filter.Text = "tail";
        Assert.Empty(panel.Lines);
        // One picked on the model is shown whatever the filter.
        panel.Pick(new BoneShapes.Pick(0, 2));
        Assert.Equal("", panel.Filter.Text);
        Assert.Equal("arm", panel.PickedBone!.Name);
    }

    [AvaloniaFact]
    public void The_picked_bones_properties_show_under_the_tree()
    {
        (SkeletonPanel panel, Avalonia.Controls.Window window) = Show(Rig());
        int told = 0;
        panel.PickChanged += () => told++;
        Assert.Null(panel.Properties.Bone);
        panel.Click(panel.Lines[2], chevron: false, twice: false);
        window.CaptureRenderedFrame();
        Assert.Equal(1, told);
        Assert.Equal("arm", Assert.Single(panel.Rows, row => row.Marked).Text);
        Assert.Equal("spine", panel.Properties.ParentText);
        Assert.Equal(["0", "1", "0"], panel.Properties.Placement[0]);
        Assert.Equal(["0", "0", "90"], panel.Properties.Placement[1]);
        Assert.Equal(["1", "1", "1"], panel.Properties.Placement[2]);
        Assert.Equal(["XZ −10° to 20°, 0° to 5°", "", ""], panel.Properties.Moves);
        panel.Properties.GoToParent();
        Assert.Equal("spine", panel.PickedBone!.Name);
        panel.Click(panel.Lines[4], chevron: false, twice: false);
        Assert.Equal("Z −72° to 0°", panel.Properties.Moves[0]);
        panel.Pick(new BoneShapes.Pick(0, 0));
        Assert.Equal("None", panel.Properties.ParentText);
    }

    [AvaloniaFact]
    public void The_keys_go_about_the_tree()
    {
        (SkeletonPanel panel, _) = Show(Rig());
        int framed = 0;
        panel.FrameRequested += () => framed++;
        Assert.True(panel.HandleKey(Key.Down, KeyModifiers.None));
        Assert.True(panel.HandleKey(Key.Down, KeyModifiers.None));
        Assert.Equal("spine", panel.PickedBone!.Name);
        panel.HandleKey(Key.Left, KeyModifiers.None);
        Assert.Equal(["root", "spine", "hip"], Names(panel));
        panel.HandleKey(Key.Right, KeyModifiers.None);
        panel.HandleKey(Key.Right, KeyModifiers.None);
        Assert.Equal("arm", panel.PickedBone!.Name);
        panel.HandleKey(Key.Left, KeyModifiers.None);
        Assert.Equal("spine", panel.PickedBone!.Name);
        panel.HandleKey(Key.Enter, KeyModifiers.None);
        Assert.Equal(1, framed);
        panel.HandleKey(Key.Escape, KeyModifiers.None);
        Assert.Null(panel.Picked);
        // With none picked it isn't the tree's: the viewer goes back to the folder.
        Assert.False(panel.HandleKey(Key.Escape, KeyModifiers.None));
    }

    [AvaloniaFact]
    public void The_same_bones_read_again_keep_what_is_picked_and_others_do_not()
    {
        (SkeletonPanel panel, _) = Show(Rig());
        panel.ExpandAll(false);
        panel.Pick(new BoneShapes.Pick(0, 4));
        panel.Skeletons = [Rig()];
        Assert.Equal("hip", panel.PickedBone!.Name);
        Assert.Equal(["root", "spine", "hip"], Names(panel));
        panel.Skeletons = [new SceneSkeleton("other", [Bone(0, -1, "base")])];
        Assert.Null(panel.Picked);
        Assert.Equal(["base"], Names(panel));
        panel.Skeletons = [];
        Assert.Empty(panel.Lines);
    }

    [AvaloniaFact]
    public void Several_skeletons_are_listed_under_their_names()
    {
        (SkeletonPanel panel, _) = Show(Rig("body"), new SceneSkeleton("trailer", [Bone(0, -1, "base")]));
        Assert.Equal(["body", "root", "spine", "arm", "neck", "hip", "trailer", "base"], Names(panel));
        // A name isn't a bone: a click opens and closes what's under it.
        panel.Click(panel.Lines[0], chevron: false, twice: false);
        Assert.Equal(["body", "trailer", "base"], Names(panel));
        panel.HandleKey(Key.Down, KeyModifiers.None);
        Assert.Equal(new BoneShapes.Pick(1, 0), panel.Picked);
    }

    [AvaloniaFact]
    public void A_big_skeleton_opens_at_its_first_levels_and_a_deep_one_is_set_in_less()
    {
        var chain = new SceneSkeleton("chain", [.. Enumerable.Range(0, 100).Select(i => Bone(i, i < 40 ? i - 1 : 0, $"bone{i}"))]);
        (SkeletonPanel panel, Avalonia.Controls.Window window) = Show(chain);
        Assert.Equal(3, panel.Lines.Max(line => line.Depth));
        Assert.Equal(14, panel.Step);
        panel.Pick(new BoneShapes.Pick(0, 39));
        window.CaptureRenderedFrame();
        Assert.Equal(39, panel.Lines.Max(line => line.Depth));
        Assert.Equal(6, panel.Step);
        Assert.Contains(panel.Rows, row => row.Marked);
    }

    [AvaloniaFact]
    public void The_line_over_the_properties_gives_them_more_room()
    {
        (SkeletonPanel panel, Avalonia.Controls.Window window) = Show(Rig());
        double before = panel.Properties.Height;
        try
        {
            panel.ResizeProperties(200);
            Assert.Equal(200, panel.Properties.Height);
            // The tree keeps some.
            panel.ResizeProperties(5000);
            Assert.Equal(window.Height - 150, panel.Properties.Height, 1.0);
        }
        finally
        {
            panel.ResizeProperties(before);
        }
    }
}
