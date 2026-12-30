using System.Numerics;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using CommonFury.Assets;
using CommonFury.Hashing;
using CommonFury.Numerics;
using FiveFury;
using FiveFury.Ymap;
using HikariHopper.Core;
using HikariHopper.Games.Gta5.World;
using HikariHopper.Views;
using HikariHopper.Views.Controls;
using Xunit;

namespace HikariHopper.Tests;

// What a map says of itself, in the Inspector and in its file.
public sealed partial class MapEditingTests
{
    // A map of another tool's: a bench, with bounds much larger than it, a batch of grass and what made it.
    private static byte[] MadeElsewhere()
    {
        var ymap = new Ymap { Name = new Hash32("pier"), Parent = new Hash32("pier_lod"), Flags = YmapFlags.ManualStreamOnly, EntityExtents = Box(500), StreamingExtents = Box(900) };
        ymap.Entities.Add(new EntityDef { ArchetypeName = new Hash32(Bench.Hash), Position = new Vector3(10, 0, 0), LodDistance = 60, LodLevel = YmapLodLevel.OrphanHd });
        ymap.InstancedData.Grass.Add(new GrassInstanceBatch { ArchetypeName = new Hash32("proc_grasses01"), Bounds = Box(20), LodDistance = 100 });
        ymap.PhysicsDictionaries.Add(new Hash32("v_proc1"));
        (ymap.Block.Name, ymap.Block.ExportedBy) = ("pier", "another tool");
        ymap.RecalculateContentFlags();
        return ymap.Write(GameTarget.Legacy);

        static Aabb3 Box(float half) => new(new Vector3(-half), new Vector3(half));
    }

    [AvaloniaFact]
    public void What_a_map_says_of_itself_is_shown_and_changed_in_the_Inspector()
    {
        var (window, tab, world) = Open(root => GameWorldOf(root, GameTarget.Legacy));
        MapEdits maps = tab.Maps!;
        (WorldToolSettings.Maps, WorldToolSettings.Properties) = (true, true);
        string file = FileOf(Path.Combine(tab.Provider.GamePath, "..", "elsewhere"), "pier.ymap", MadeElsewhere());
        EditedMap map = world.OpenMapFile(file)!;
        TestWait.Pump(50);
        MapProperties panel = world.Properties.Map;
        Assert.False(panel.IsVisible);
        world.MapsPanel.Click(new MapLine(map, null), chevron: false, twice: false);
        Assert.True(panel.IsVisible);
        Assert.Equal(("pier", new Hash32("pier_lod").Value.ToString("X8"), "HD Entities, Instance Batches, Physics, Block"), (panel.Name.Value, panel.Parent.Value, panel.Content));
        Assert.Equal((true, false), (panel.FlagBox("Loaded only by scripts").IsChecked, panel.FlagBox("Parent of other maps").IsChecked));
        Assert.Equal((-500f, 900f), (panel.Field(streaming: false, most: false, 0).Value, panel.Field(streaming: true, most: true, 2).Value));
        Assert.Equal(["another tool", ""], [panel.Block[2].Value, panel.Block[3].Value]);
        Assert.False(map.Changed);

        // Each change is one to undo, and is in the file saved.
        void Type(KeptTextField field, string text)
        {
            field.Text = text;
            field.Finish();
        }
        Type(panel.Parent, "Pier_Far");
        Assert.Equal(("pier_far", true), (panel.Parent.Value, map.Changed));
        panel.FlagBox("Loaded only by scripts").RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
        panel.SetOpen("Physics Dictionaries", true);
        Type(panel.Physics[1], "v_proc2");
        Assert.Equal(["", "v_proc2", ""], [.. panel.Physics.Select(field => field.Value == new Hash32("v_proc1").Value.ToString("X8") ? "" : field.Value)]);
        Type(panel.Physics[0], "");
        Type(panel.Block[1], "me");
        panel.Recalculate.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
        Assert.False(panel.Recalculate.IsEnabled);
        Ymap now = Saved();
        Assert.Equal((new Hash32("pier_far"), (YmapFlags)0, "me", "another tool"), (now.Parent, now.Flags, now.Block.Owner, now.Block.ExportedBy));
        Assert.Equal([new Hash32("v_proc2")], now.PhysicsDictionaries);
        // What's in it: the grass, seen from 100 m; the bench is among it, and was its own size.
        Assert.Equal((new Vector3(-20), new Vector3(20)), (now.EntityExtents.Minimum, now.EntityExtents.Maximum));
        Assert.Equal((new Vector3(-120), new Vector3(120)), (now.StreamingExtents.Minimum, now.StreamingExtents.Maximum));
        // Worked out, they follow what's in it.
        maps.Move(map.Objects[0], Matrix4x4.CreateTranslation(200, 0, 0));
        Assert.True(Saved().EntityExtents.Maximum.X >= 200);
        maps.Move(map.Objects[0], map.Objects[0].Original);

        // Typed, they're what was typed.
        ScrubField corner = panel.Field(streaming: false, most: true, 2);
        corner.StartTyping();
        corner.Editor!.Text = "75";
        corner.FinishTyping(keep: true);
        Assert.Equal((75f, true), (Saved().EntityExtents.Maximum.Z, panel.Recalculate.IsEnabled));
        for (int i = 0; i < 7; i++)
            world.Undo();
        Assert.False(world.CanUndo);
        Assert.Equal((null, new Hash32("pier_lod").Value.ToString("X8")), (map.Values, panel.Parent.Value));
        Assert.Equal(500, Saved().EntityExtents.Maximum.X);

        // Renamed, its file has the new name in it. A name it can't have says why, and isn't kept.
        panel.Name.Text = "pier!";
        Assert.Equal("Use a to z, 0 to 9 and _ only", panel.Name.Problem);
        panel.Name.Finish();
        Assert.Equal(("pier", "pier"), (map.Name, panel.Name.Text));
        Type(panel.Name, "pier_two");
        Assert.Equal(("pier_two", null, new Hash32("pier_two")), (map.Name, map.File, Saved().Name));

        // An object picked is shown instead, and the map again once it's picked.
        Assert.Null(world.Properties.Sheet);
        world.MapsPanel.Click(new ContentLine(map, MapContent.Entities));
        Assert.True(panel.IsVisible);
        maps.Close(map);
        TestWait.Pump(50);
        Assert.False(panel.IsVisible);
        window.Close();

        Ymap Saved() => Ymap.Read(new GtaMapFormat(GameTarget.Legacy).Write(map));
    }

    [Fact]
    public void A_map_others_have_as_their_parent_keeps_its_name()
    {
        MapEdits edits = Edits();
        EditedMap far = edits.New("pier_far"), near = edits.New("pier");
        Assert.Null(edits.NameProblem(far, "other"));
        edits.Set(near, new MapValues { Parent = edits.HashOf("PIER_FAR") });
        Assert.Equal("pier_far", edits.NameOf(near.Parent, null));
        Assert.Equal("Other maps have it as their parent", edits.NameProblem(far, "other"));
        Assert.Equal(0x1234ABCDu, edits.HashOf("0x1234abcd"));
        Assert.Equal("0x1234ABCD", edits.NameOf(0x1234ABCD, null));
        Assert.Equal(new Hash32("pier_far"), Ymap.Read(new GtaMapFormat(GameTarget.Legacy).Write(near)).Parent);
    }
}
