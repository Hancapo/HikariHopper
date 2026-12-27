using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using HikariHopper.Rendering;
using HikariHopper.Views;

namespace HikariHopper.Tests;

public sealed class CollisionPanelTests
{
    private static (CollisionPanel Panel, Avalonia.Controls.Window Window) Show()
    {
        var panel = new CollisionPanel { Collisions = [CollisionShapesTests.CarShapes()] };
        var window = new Avalonia.Controls.Window { Width = 264, Height = 700, Content = panel };
        window.Show();
        window.CaptureRenderedFrame();
        return (panel, window);
    }

    private static TreeLine Line(CollisionPanel panel, string name) => panel.Lines.First(line => panel.NameOf(line) == name);

    [AvaloniaFact]
    public void The_shapes_are_listed_with_their_colours_and_the_stand_in_hidden()
    {
        (CollisionPanel panel, _) = Show();
        Assert.Equal(6, panel.Count);
        Assert.Equal(["chassis", "door", "Box 1", "Box 2", "window", "wheel", "chassis_dummy"], panel.Rows.Select(row => row.Text));
        Assert.All(panel.Rows, row => Assert.Equal(1, row.Colours));
        Assert.Equal([null, null, null, null, null, null, "eye-off"], panel.Rows.Select(row => row.Eye));
        Assert.Equal([new ScenePick(0, 6)], panel.Hidden);
    }

    [AvaloniaFact]
    public void An_eye_hides_a_shape_or_a_groups_shapes_or_all_but_them()
    {
        (CollisionPanel panel, _) = Show();
        int changed = 0;
        panel.HiddenChanged += () => changed++;
        panel.ClickEye(Line(panel, "door"), alone: false);
        // Its two boxes, not the window that hangs from it.
        Assert.Equal([2, 3, 6], panel.Hidden.Select(each => each.Item).Order());
        Assert.False(panel.ShownOf(Line(panel, "door")));
        Assert.True(panel.ShownOf(Line(panel, "window")));
        panel.ClickEye(Line(panel, "door"), alone: false);
        Assert.Equal([6], panel.Hidden.Select(each => each.Item));
        panel.ClickEye(Line(panel, "wheel"), alone: true);
        Assert.Equal(["wheel"], panel.Lines.Where(line => panel.ShownOf(line) == true).Select(panel.NameOf));
        // Space does the picked one's.
        panel.Pick(new ScenePick(0, 0));
        Assert.True(panel.HandleKey(Key.Space, KeyModifiers.None));
        Assert.True(panel.ShownOf(Line(panel, "chassis")));
        Assert.Equal(4, changed);
        // Read again it keeps them; another model starts afresh.
        panel.Collisions = [CollisionShapesTests.CarShapes()];
        Assert.True(panel.ShownOf(Line(panel, "chassis")));
        Assert.False(panel.ShownOf(Line(panel, "window")));
        panel.Collisions = [SceneCollision.Loose("other", [new SceneShape(-1, "", ShapeKind.Sphere)], default)];
        Assert.Empty(panel.Hidden);
    }

    [AvaloniaFact]
    public void The_picked_shapes_properties_are_under_the_tree()
    {
        (CollisionPanel panel, _) = Show();
        panel.Pick(new ScenePick(0, 3));
        Assert.Equal(("Box", "5 kg", "door_bone"), panel.Properties.Said);
        Assert.Equal([["3", "0", "1"], ["0", "0", "0"], ["1", "1", "1"]], panel.Properties.Placement);
        int? bone = null;
        panel.BoneRequested += tag => bone = tag;
        panel.Properties.GoToBone();
        Assert.Equal(10, bone);
        // A group has no place of its own.
        panel.Pick(new ScenePick(0, 1));
        Assert.Equal(("2 shapes", "15 kg", "door_bone"), panel.Properties.Said);
        Assert.Empty(panel.Properties.Placement);
        panel.Pick(new ScenePick(0, 0));
        Assert.Equal("1,000 kg", panel.Properties.Said.Mass);
    }

    [AvaloniaFact]
    public void The_filter_finds_shapes_by_name_and_by_material()
    {
        (CollisionPanel panel, _) = Show();
        panel.Filter.Text = "wind";
        Assert.Equal(["chassis", "door", "window"], panel.Lines.Select(panel.NameOf));
        // The wheel is of another material.
        panel.Filter.Text = "tarmac";
        Assert.DoesNotContain("wheel", panel.Lines.Select(panel.NameOf));
        Assert.Contains("Box 2", panel.Lines.Select(panel.NameOf));
    }
}
