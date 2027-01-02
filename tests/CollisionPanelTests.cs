using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.VisualTree;
using Avalonia;
using Hikari;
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
    public void The_shapes_are_listed_and_the_stand_in_is_hidden()
    {
        (CollisionPanel panel, _) = Show();
        Assert.Equal(6, panel.Count);
        Assert.Equal(["chassis", "door", "Box 1", "Box 2", "window", "wheel", "chassis_dummy"], panel.Rows.Select(row => row.Text));
        Assert.Equal([null, null, null, null, null, null, "eye-off"], panel.Rows.Select(row => row.Eye));
        Assert.Equal([new ScenePick(0, 6)], panel.Hidden);
    }

    [AvaloniaFact]
    public void The_picked_shapes_name_has_what_it_is_in_an_eye_and_a_button_that_goes_to_it()
    {
        (CollisionPanel panel, _) = Show();
        int framed = 0;
        panel.FrameRequested += () => framed++;
        panel.Pick(Line(panel, "Box 1").Pick);
        InspectorSheet sheet = panel.Properties.Sheet;
        Assert.Equal(("Box 1", "in door"), (sheet.Title, sheet.Where));
        ChromeToolButton[] tools = [.. sheet.GetVisualDescendants().OfType<ChromeToolButton>()];
        string[] Names() => [.. tools.Select(tool => Avalonia.Automation.AutomationProperties.GetName(tool)!)];
        Assert.Equal(["Go to it", "Hide"], Names());
        tools[0].RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Avalonia.Controls.Button.ClickEvent));
        Assert.Equal(1, framed);
        tools[1].RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Avalonia.Controls.Button.ClickEvent));
        Assert.False(panel.ShownOf(Line(panel, "Box 1")));
        Assert.Equal("Show", Names()[1]);
        // The tree's own eye tells it too.
        panel.ClickEye(Line(panel, "Box 1"), alone: false);
        Assert.Equal("Hide", Names()[1]);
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

    private static (CollisionPanel Panel, List<(ScenePick Pick, ShapeEdit Edit, DragStep Drag)> Asked) ShowEditable()
    {
        var panel = new CollisionPanel { Collisions = [new GtaCollisionEditing("car", CollisionShapesTests.Car(), null, FiveFury.GameTarget.Legacy, default).Read()] };
        var window = new Avalonia.Controls.Window { Width = 288, Height = 700, Content = panel };
        window.Show();
        window.CaptureRenderedFrame();
        var asked = new List<(ScenePick, ShapeEdit, DragStep)>();
        panel.EditRequested += (pick, edit, drag) =>
        {
            asked.Add((pick, edit, drag));
            panel.ShowPicked();
        };
        return (panel, asked);
    }

    [AvaloniaFact]
    public void A_shapes_properties_ask_for_it_to_be_changed()
    {
        var (panel, asked) = ShowEditable();
        panel.Pick(new ScenePick(0, 3));
        panel.UpdateLayout();
        ShapeProperties properties = panel.Properties;
        Assert.Equal(["Box", "Sphere", "Capsule", "Cylinder", "Disc"], properties.KindField.Options.Select(option => option.Text));
        properties.KindField.Open();
        properties.KindField.List!.Pick(properties.KindField.Options[3]);
        Assert.False(properties.KindField.IsOpen);
        Assert.Equal((new ScenePick(0, 3), new ShapeEdit.Kind(ShapeKind.Cylinder), DragStep.None), asked[^1]);

        // The materials are searched, those that start with what's typed first; its row is pointed at while its list is open.
        PickerField material = Assert.Single(properties.MaterialFields);
        Assert.Null(panel.Pointed);
        material.Open();
        Assert.Equal("Tarmac", panel.Pointed);
        material.List!.Search!.Text = "glass";
        Assert.StartsWith("Glass", material.List.Shown[0].Text);
        PickerOption glass = material.List.Shown[0];
        material.List.Pick(glass);
        Assert.Equal(new ShapeEdit.Material(0, material.Options.ToList().IndexOf(glass)), asked[^1].Edit);
        Assert.Null(panel.Pointed);

        // With the pointer on its row too.
        var window = (Avalonia.Controls.Window)Avalonia.Controls.TopLevel.GetTopLevel(panel)!;
        window.MouseMove(material.TranslatePoint(new Avalonia.Point(-40, 10), window)!.Value);
        Assert.Equal("Tarmac", panel.Pointed);
        window.MouseMove(new Avalonia.Point(5, 5));
        Assert.Null(panel.Pointed);

        // A number typed and one dragged. Nothing changed it here, so it's as it was.
        ScrubField height = properties.Numbers.Position[2];
        height.StartTyping();
        height.Editor!.Text = "2.5";
        height.FinishTyping(keep: true);
        Assert.Equal(new ShapeEdit.Position(2, 2.5f), asked[^1].Edit);
        Assert.Equal("1", height.Text);
        height.BeginDrag();
        height.Drag(10, fine: false, continuing: true);
        Assert.Equal((new ShapeEdit.Position(2, 1.1f), DragStep.Next), (asked[^1].Edit, asked[^1].Drag));

        // With the pointer, a drag has its first step, and those after.
        asked.Clear();
        int ended = 0;
        panel.EditEnded += () => ended++;
        Point from = height.TranslatePoint(new Point(30, 10), window)!.Value;
        window.MouseDown(from, MouseButton.Left);
        window.MouseMove(from + new Point(10, 0));
        window.MouseMove(from + new Point(20, 0));
        Assert.Equal([DragStep.First, DragStep.Next], asked.Select(one => one.Drag));
        window.MouseUp(from + new Point(20, 0), MouseButton.Left);
        Assert.Equal((1, 2), (ended, asked.Count));

        // A group's are its shapes': only to read.
        panel.Pick(new ScenePick(0, 1));
        Assert.Empty(properties.KindField.Options);
        properties.KindField.Open();
        Assert.False(properties.KindField.IsOpen);
        Assert.False(properties.Numbers.Mass.IsHitTestVisible);
    }

    [AvaloniaFact]
    public void Long_numbers_are_shown_with_fewer_decimals()
    {
        var field = new ScrubField([], "0.###", .01f) { Tight = true };
        foreach (var (number, shown) in new[] { (-.9314f, "-0.931"), (-12.4051f, "-12.41"), (1234.567f, "1234.6"), (-.0001f, "0"), (123456.7f, "123457") })
        {
            field.Value = number;
            Assert.Equal(shown, field.Text);
        }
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
