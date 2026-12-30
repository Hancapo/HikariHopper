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
using HikariHopper.Rendering.World;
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

    [AvaloniaTheory]
    [InlineData(false)]
    [InlineData(true)]
    public void A_map_closed_leaves_the_Inspector(bool hidden)
    {
        var (window, tab, world) = Open(root => GameWorldOf(root, GameTarget.Legacy));
        MapEdits maps = tab.Maps!;
        (WorldToolSettings.Maps, WorldToolSettings.Properties) = (true, true);
        EditedMap map = maps.New();
        world.MapsPanel.Click(new MapLine(map, null), chevron: false, twice: false);
        maps.Hide(map, hidden);
        Assert.True(world.Properties.Map.IsVisible);
        maps.Close(map);
        Assert.False(world.Properties.Map.IsVisible);
        window.Close();
    }

    [AvaloniaFact]
    public void Flags_go_by_the_games_names_or_by_what_they_do()
    {
        var (window, tab, world) = Open(root => GameWorldOf(root, GameTarget.Legacy));
        MapEdits maps = tab.Maps!;
        (WorldToolSettings.Maps, WorldToolSettings.Properties) = (true, true);
        EditedMap map = world.OpenMapFile(FileOf(Path.Combine(tab.Provider.GamePath, "..", "elsewhere"), "pier.ymap", MadeElsewhere()))!;
        world.MapsPanel.Click(new MapLine(map, null), chevron: false, twice: false);
        Assert.Equal("FLAG_MANUAL_STREAM_ONLY", world.Properties.Map.FlagBox("Loaded only by scripts").Text);

        // The names change as they're chosen, with what's on the same.
        ObjectProperties panel = world.Properties;
        WorldToolSettings.ExactFlags = false;
        Assert.Equal(("Loaded only by scripts", true), (panel.Map.FlagBox("FLAG_MANUAL_STREAM_ONLY").Text, panel.Map.FlagBox("FLAG_MANUAL_STREAM_ONLY").IsChecked));
        WorldToolSettings.ExactFlags = true;
        Assert.Equal(("FLAG_MANUAL_STREAM_ONLY", true), (panel.Map.FlagBox("FLAG_MANUAL_STREAM_ONLY").Text, panel.Map.FlagBox("FLAG_MANUAL_STREAM_ONLY").IsChecked));

        // None is without one, nor has another's.
        MapFormat format = maps.Edition.Game.Module.MapFormat(maps.Edition)!;
        foreach (IReadOnlyList<MapFlag> flags in new[] { format.Flags.All, format.OwnFlags }.Concat(Enum.GetValues<MapContent>().SelectMany(format.Fields).Where(field => field.Kind == PartFieldKind.Flags).Select(field => field.Flags)))
        {
            Assert.All(flags, flag => Assert.Matches("^[A-Za-z][A-Za-z_0-9]+$", flag.Exact));
            Assert.Equal(flags.Count, flags.Select(flag => flag.Exact).Distinct().Count());
        }
        window.Close();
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

    [AvaloniaFact]
    public void A_maps_interiors_and_grass_are_listed_changed_and_taken_out()
    {
        var (window, tab, world) = Open(root => GameWorldOf(root, GameTarget.Legacy));
        MapEdits maps = tab.Maps!;
        (WorldToolSettings.Maps, WorldToolSettings.Properties) = (true, true);
        var made = new Ymap { Name = new Hash32("club") };
        made.Entities.Add(new MloInstanceDef { ArchetypeName = new Hash32("club_shell"), Position = new Vector3(5, 0, 0), LodDistance = 80, NumberOfExitPortals = 2 });
        made.Entities.Add(new EntityDef { ArchetypeName = new Hash32(Bench.Hash), LodDistance = 60, LodLevel = YmapLodLevel.OrphanHd });
        made.Entities.Add(new MloInstanceDef { ArchetypeName = new Hash32("club_cellar"), Position = new Vector3(5, 0, -9), LodDistance = 40 });
        for (int i = 0; i < 60; i++)
        {
            var batch = new GrassInstanceBatch { ArchetypeName = new Hash32(i == 3 ? Bin.Hash : 7u), Bounds = new Aabb3(new Vector3(i), new Vector3(i + 1)), LodDistance = 100, OrientToTerrain = 1 };
            batch.Instances.AddRange(Enumerable.Range(0, i + 1).Select(_ => new GrassInstance()));
            made.InstancedData.Grass.Add(batch);
        }
        made.RecalculateContentFlags();
        EditedMap map = world.OpenMapFile(FileOf(Path.Combine(tab.Provider.GamePath, "..", "elsewhere"), "club.ymap", made.Write(GameTarget.Legacy)))!;
        TestWait.Pump(50);
        MapsPanel panel = world.MapsPanel;
        panel.Click(new MapLine(map, null), chevron: true, twice: false);
        // Many of a kind start folded.
        Assert.Equal(["club", " Entities 1", "  prop_bench", " MLO Instances 2", "  ?", "  ?", " Grass Batches 60"], Lines());
        Assert.Equal([new Hash32("club_shell").Value, new Hash32("club_cellar").Value], map.Interiors.Select(interior => interior.Hash));

        // An interior, by its fields: it's opened again where it's put.
        PartProperties sheet = world.Properties.Part;
        MapPart shell = map.Parts[0], cellar = map.Parts[1], bins = map.Parts[5];
        panel.Click(new PartLine(map, shell), twice: false);
        Assert.True(sheet.IsVisible);
        Assert.False(world.Properties.Map.IsVisible);
        Assert.Equal((5f, 80f, 2u), (sheet.Field<ScrubField>("Position X").Value, sheet.Field<ScrubField>("LOD Distance").Value, sheet.Field<WholeNumberField>("Exit Portals").Value));
        Type("Position X", "12.5");
        Assert.Equal(new Vector3(12.5f, 0, 0), map.Interiors.First().Position);
        Type("Rotation Z", "90");
        Assert.Equal(90, sheet.Field<ScrubField>("Rotation Z").Value);
        NamesField sets = sheet.Field<NamesField>("Default Entity Sets");
        sets.Fields[0].Text = "party";
        sets.Fields[0].Finish();
        Assert.Equal([new Hash32("party").Value], map.Interiors.First().Sets);
        Assert.Equal("party", sets.Fields[0].Value);

        // A batch of grass, which keeps its plants.
        panel.Click(new PartLine(map, bins), twice: false);
        Assert.Equal((Bin.Name, 4), (sheet.Title, bins.Count));
        Type("LOD Distance", "55");
        Type("Scale Range Max", "2");
        Assert.False(sheet.Field<ScrubField>("Min X").IsEnabled);
        Ymap now = Saved();
        var first = (MloInstanceDef)now.Entities[0];
        Assert.Equal((new Vector3(12.5f, 0, 0), new Hash32("party"), 2u, 80f), (first.Position, Assert.Single(first.DefaultEntitySets), first.NumberOfExitPortals, first.LodDistance));
        Assert.True(MathF.Abs(Quaternion.Dot(first.Rotation, Quaternion.CreateFromAxisAngle(Vector3.UnitZ, MathF.PI / 2))) > .9999f);
        Assert.Equal((55u, 2f, 4, 1f), (now.InstancedData.Grass[3].LodDistance, now.InstancedData.Grass[3].ScaleRange.Y, now.InstancedData.Grass[3].Instances.Count, now.InstancedData.Grass[3].OrientToTerrain));
        Assert.Equal(100u, now.InstancedData.Grass[4].LodDistance);

        // Taken out, from the panel or its menu; the others are still themselves.
        window.KeyPressQwerty(PhysicalKey.Delete, RawInputModifiers.None);
        Assert.Equal(60, map.Parts.Count + map.RemovedParts.Count - 2);
        Assert.False(sheet.IsVisible);
        panel.Click(new PartLine(map, shell), twice: false);
        sheet.Delete.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
        panel.Click(new PartLine(map, cellar), twice: false);
        Type("LOD Distance", "41");
        now = Saved();
        Assert.Equal((2, 59, new Hash32("club_cellar"), 41f), (now.Entities.Count, now.InstancedData.Grass.Count, ((MloInstanceDef)now.Entities[1]).ArchetypeName, ((MloInstanceDef)now.Entities[1]).LodDistance));
        Assert.DoesNotContain(now.InstancedData.Grass, batch => batch.ArchetypeName.Value == Bin.Hash);
        for (int i = 0; i < 8; i++)
            world.Undo();
        Assert.False(world.CanUndo);
        Assert.Equal([shell, cellar], map.Parts.Take(2));
        Assert.All(map.Parts, part => Assert.False(part.Changed));
        now = Saved();
        Assert.Equal((3, 60, 100u), (now.Entities.Count, now.InstancedData.Grass.Count, now.InstancedData.Grass[3].LodDistance));
        // By name, whatever's folded.
        panel.Filter.Text = Bin.Name;
        Assert.Equal(["club", " Grass Batches 1", "  " + Bin.Name], Lines());
        maps.Close(map);
        window.Close();

        void Type(string field, string text)
        {
            ScrubField box = sheet.Field<ScrubField>(field);
            box.StartTyping();
            box.Editor!.Text = text;
            box.FinishTyping(keep: true);
        }
        string[] Lines() => [.. panel.Shown.Select(line => line is PartLine { Part: var part } ? $"  {(maps.NameOf(part) is var name && name == Bin.Name ? name : "?")}"
            : line is ContentLine content ? $" {MapsPanel.NameOf(content.Content)} {panel.CountOf(line)}" : ((MapLine)line).Object is { } placed ? $"  {placed.Item.Name}" : ((MapLine)line).Map.Name)];
        Ymap Saved() => Ymap.Read(new GtaMapFormat(GameTarget.Legacy).Write(map));
    }

    // A map with one of everything there is besides objects.
    private static Ymap Everything()
    {
        var ymap = new Ymap { Name = new Hash32("all") };
        ymap.Entities.Add(new MloInstanceDef { ArchetypeName = new Hash32("shell"), LodDistance = 80 });
        ymap.CarGenerators.Add(new CarGenerator { Position = new Vector3(1, 2, 3), Orientation = new Vector2(0, 5), PerpendicularLength = 2.5f, CreationRule = CarCreationRule.NoBig, Flags = (CarGeneratorFlags)0x40000001 });
        ymap.InstancedData.Grass.Add(new GrassInstanceBatch { ArchetypeName = new Hash32("grass"), Bounds = new Aabb3(default, Vector3.One), LodDistance = 100 });
        ymap.InstancedData.Props.Add(new PropInstanceBatch { ArchetypeName = new Hash32("fence"), Bounds = new Aabb3(default, Vector3.One), LodDistance = 100 });
        ymap.LodLights.Lights.Add(new LodLight { Type = LodLightType.Spot, IsStreetLight = true, TimeFlags = 7 });
        ymap.DistantLights.Lights.Add(new DistantLodLight { Position = new Vector3(4, 5, 6), Color = new(new(1, 2, 3), 4) });
        ymap.TimeCycleModifiers.Add(new TimeCycleModifier { Name = new Hash32("smog"), Bounds = new Aabb3(default, new Vector3(10)), Percentage = 50, EndHour = 24 });
        ymap.BoxOccluders.Add(BoxOccluder.FromBox(new Vector3(8, 0, 0), new Vector3(4, 2, 6)));
        var model = new OccludeModel();
        model.SetGeometry([default, Vector3.UnitX, Vector3.UnitY], [0, 1, 2]);
        ymap.OccludeModels.Add(model);
        ymap.RecalculateContentFlags();
        return ymap;
    }

    [Fact]
    public void Every_field_of_whats_in_a_map_is_written_as_its_changed()
    {
        var format = new GtaMapFormat(GameTarget.Legacy);
        byte[] data = Everything().Write(GameTarget.Legacy);
        var world = new Wall(Path.GetTempPath(), new WorldLodGraph([]), Bench);
        foreach (MapContent content in Enum.GetValues<MapContent>().Where(content => content != MapContent.Entities))
        {
            IReadOnlyList<PartField> fields = format.Fields(content);
            Assert.NotEmpty(fields);
            for (int i = 0; i < fields.Count; i++)
            {
                PartField field = fields[i];
                MapEdits edits = Edits();
                EditedMap map = edits.Open("all", data, format.Read(data, world.FindObject), world, null, "all.ymap");
                MapPart part = Assert.Single(map.Parts, part => part.Content == content);
                Assert.Equal(fields.Count, part.Values.Count);
                Assert.False(part.Changed);
                Assert.NotEqual("", edits.NameOf(part));
                if (field.Fixed)
                    continue;
                (float least, float most) = field.Limits ?? (0, 100);
                float number = float.Lerp(least, most, .3f);
                object[] values = [.. part.Values];
                values[i] = field.Kind switch
                {
                    PartFieldKind.Number => number,
                    PartFieldKind.Vector => new Vector3(least, number, number),
                    PartFieldKind.Rotation => Quaternion.CreateFromAxisAngle(Vector3.UnitZ, 1),
                    PartFieldKind.Names => new uint[] { 5, 6 },
                    PartFieldKind.Choice => 1u,
                    PartFieldKind.Flags => (uint)part.Values[i] ^ field.Flags[^1].Bit,
                    _ => 77u,
                };
                IReadOnlyList<object> kept = format.Kept(content, part.Values, values);
                Assert.False(MapPart.Same([kept[i]], [part.Values[i]]), $"{content} {field.Label} stays {kept[i]}");
                edits.Set(map, part, kept);
                IReadOnlyList<object> read = format.Read(format.Write(map), world.FindObject).Parts.Single(each => each.Content == content).Values;
                for (int j = 0; j < read.Count; j++)
                    Assert.True(Near(kept[j], read[j]), $"{content} {fields[j].Label} after {field.Label}: {read[j]}, not {kept[j]}");
            }
        }

        // Taken out, all but the lights: what's left doesn't say it has them.
        MapEdits all = Edits();
        EditedMap last = all.Open("all", data, format.Read(data, world.FindObject), world, null, "all.ymap");
        foreach (MapPart part in last.Parts.ToArray())
            if (all.KeptBecause(last, part) is null)
                all.Remove(last, part);
        Assert.Equal([MapContent.LodLights, MapContent.DistantLodLights], last.Parts.Select(part => part.Content));
        Ymap left = Ymap.Read(format.Write(last));
        Assert.Equal(YmapContentFlags.LodLights | YmapContentFlags.DistantLodLights, left.ContentFlags);
        Assert.Equal(0, left.Entities.Count + left.CarGenerators.Count + left.TimeCycleModifiers.Count + left.BoxOccluders.Count + left.OccludeModels.Count);

        // One corner of a box past the other is the other.
        MapPart smog = Edits().Open("all", data, format.Read(data, world.FindObject), world, null, "all.ymap").Parts.Single(part => part.Content == MapContent.TimecycleModifiers);
        Assert.Equal(new object[] { new Vector3(1, 10, 10), new Vector3(10, 12, 12) }, format.Kept(smog.Content, smog.Values, [.. smog.Values.Take(5), new Vector3(1, 12, 12), smog.Values[6]]).Skip(5));

        static bool Near(object one, object other) => (one, other) switch
        {
            (float a, float b) => MathF.Abs(a - b) < .01f,
            (Vector3 a, Vector3 b) => Vector3.Distance(a, b) < .01f,
            (Quaternion a, Quaternion b) => MathF.Abs(Quaternion.Dot(a, b)) > .9999f,
            _ => MapPart.Same([one], [other]),
        };
    }
}
