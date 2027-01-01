using System.Diagnostics;
using System.Numerics;
using Avalonia.Threading;
using HikariHopper.Core;
using HikariHopper.Rendering;
using HikariHopper.Rendering.World;
using HikariHopper.ViewModels;

namespace HikariHopper.Views;

// The properties of what's picked, in their panel, and what's changed there.
internal sealed partial class WorldView
{
    /// <summary>The panel of the selected object's properties, beside the view (<see cref="WorldToolSettings.Properties"/>).</summary>
    internal ObjectProperties Properties { get; } = new() { IsVisible = false };

    // The entities of the game's maps that aren't open, by their places, as each map is asked about: read in the background.
    private readonly Dictionary<uint, Task<Dictionary<int, MapEntity>>> lookedUp = [];

    // The tints of the models of what's been picked, read in the background too.
    private readonly Dictionary<WorldAssetKey, Task<ObjectTints>> tints = [];

    // A rotation as it was typed, and what it is: the same one can be said in other angles.
    private (Quaternion Rotation, Vector3 Degrees)? typedRotation;

    // While a number is dragged, how far apart the frames asked for are, and when the last was drawn.
    private static readonly TimeSpan DragFrame = TimeSpan.FromMilliseconds(8);
    private long drawnForProperties;

    // A number of a map's own changed in the panel, for when the drag or the typing ends.
    private (ObjectField Field, float Value)? changing;

    private void SetUpProperties()
    {
        MapProperties map = Properties.Map;
        map.NameProblem = (own, name) => maps?.NameProblem(own, name);
        map.HashOf = name => maps?.HashOf(name) ?? 0;
        map.NameOf = hash => maps?.NameOf(hash, streamed) ?? "";
        map.Renamed += (own, name) => maps?.Rename(own, name, fileToo: true);
        map.Edited += Change;
        PartProperties part = Properties.Part;
        part.HashOf = map.HashOf;
        part.NameOf = map.NameOf;
        part.Edited += Change;
        part.FrameRequested += FrameMap;
        part.DeleteRequested += () =>
        {
            if (part.Shown is var (own, shown))
                Delete(own, shown);
        };
        map.FrameRequested += FrameMap;
        map.HideRequested += () =>
        {
            if (map.Shown is var (own, _))
                maps?.Hide(own, !own.Hidden);
        };
        Properties.Edited += OnPropertyEdited;
        Properties.Ended += OnPropertyEnded;
        Properties.ValuesEdited += change => Change(Picks, change);
        Properties.FrameRequested += FrameSelection;
        Properties.CopyRequested += () => Duplicate(Picks);
        Properties.DeleteRequested += () => Delete(Picks);
        Properties.ParentRequested += SelectParent;
        Properties.Left += Viewport.FocusViewport;
        Properties.World.Picked += weather => bridge?.SetWorldWeather(weather.Id);
    }

    // The tab's weather, in the world shown and in the panel.
    private void ShowWeather()
    {
        streamer?.Weather = bridge?.WorldWeather;
        ShowProperties();
    }

    // The groups of maps the settings say, in the world shown: every tab's, as they share it.
    private static void ShowMapGroups(WorldIndex world) => world.ShowMaps(world.MapGroups.Select(group => group.Id).Where(WorldToolSettings.ShowsMaps));

    // ---------------- What's shown ----------------

    private void ShowProperties()
    {
        if (!Properties.IsVisible)
            return;
        IReadOnlyList<WorldPick> picks = Picks;
        if (carried is not null || picks.Count == 0 || maps is null)
        {
            if (carried is null && maps is not null && MapsPanel.PickedPart is { Map: var within, Part: var part } && maps.Maps.Contains(within) && FieldsOf(part.Content) is { Count: > 0 } fields)
                Properties.Show(within, part, maps.NameOf(part), fields);
            else if (carried is null && MapsPanel.PickedMap is { } picked && maps.Maps.Contains(picked) && SheetOf(picked) is { } sheet)
                Properties.Show(picked, sheet);
            else if (carried is null && streamed is { Weathers.Count: > 0 } world)
                Properties.Show(bridge?.GameEdition ?? "", world.Weathers, bridge?.WorldWeather ?? world.Weather?.Id, world.MapGroups);
            else
                Properties.Show(null);
            return;
        }
        var numbers = new Dictionary<ObjectField, float>();
        var mixed = new HashSet<ObjectField>();
        string? level = null, parent = null;
        bool inMap = false, scales = false, orphans = true, parents = true;
        (uint all, uint any) = (uint.MaxValue, 0);
        var priorities = new HashSet<int?>();
        MapEntity? last = null;
        ObjectValues? its = null;
        foreach (WorldPick pick in picks)
        {
            PlacedObject? own = maps.Find(pick.Node);
            MapEntity? entity = own is not null ? own.Entity : EntityOf(pick);
            inMap |= own is not null || CanOpenMap(pick);
            scales |= !(own?.Item ?? streamed?.FindObject(HashOf(pick.Node, entity)))?.FixedSize ?? true;
            if (Matrix4x4.Decompose(pick.Transform, out Vector3 scale, out Quaternion rotation, out Vector3 position))
            {
                Vector3 degrees = DegreesOf(rotation);
                Tell(ObjectField.PositionX, position.X);
                Tell(ObjectField.PositionY, position.Y);
                Tell(ObjectField.PositionZ, position.Z);
                Tell(ObjectField.RotationX, degrees.X);
                Tell(ObjectField.RotationY, degrees.Y);
                Tell(ObjectField.RotationZ, degrees.Z);
                Tell(ObjectField.ScaleXY, scale.X);
                Tell(ObjectField.ScaleZ, scale.Z);
            }
            Tell(ObjectField.Distance, own?.Values.Distance ?? pick.Node.Distance);
            its = own?.Values ?? entity?.Values(pick.Node.Distance);
            Tell(ObjectField.Natural, its?.Natural);
            Tell(ObjectField.Artificial, its?.Artificial);
            Tell(ObjectField.ChildDistance, its?.ChildDistance);
            Tell(ObjectField.Tint, its?.Tint);
            all &= its?.Flags ?? 0;
            any |= its?.Flags ?? uint.MaxValue;
            priorities.Add(its?.Priority);
            parents &= entity?.Children > 0;
            last = entity;
            // One placed since has no level but the one it's saved as, on its own.
            string called = entity?.Level ?? (own is not null ? Orphan : "");
            level = level is null || level == called ? called : "";
            orphans &= called == Orphan || its?.Priority > 0;
        }
        // While it's dragged only its numbers change, and what it's called is looked up in the game's files.
        if (takenPicks.Length > 0 && Properties.Sheet is { } shown)
        {
            Properties.Show(shown with { Numbers = numbers });
            return;
        }
        if (picks.Count == 1)
            parent = ParentOf(picks[0]) is { } far ? Describe(PickOf(far))?.Name : null;
        WorldPlacement? placement = picks.Count == 1 ? Describe(picks[0]) : null;
        string where = WhereOf(picks);
        Properties.Show(new ObjectSheet(picks.Count > 1 ? Several : placement?.Name ?? "", where, numbers)
        {
            Level = level ?? "", Parent = parent, Scales = scales, InMap = inMap,
            Flags = (all, any), Priority = priorities.Count == 1 ? priorities.Single() : null, CanBeOptional = orphans, HasChildren = parents,
            Tints = inMap ? TintsOf(picks) : ObjectTints.None,
            Guid = picks.Count == 1 ? its?.Guid : null, Extensions = picks.Count == 1 ? last?.Extensions ?? [] : [],
        });

        void Tell(ObjectField field, float? value)
        {
            if (value is not { } number || mixed.Contains(field) || numbers.TryGetValue(field, out float other) && MathF.Abs(other - number) > 5e-4f)
            {
                mixed.Add(field);
                numbers.Remove(field);
            }
            else
            {
                numbers.TryAdd(field, number);
            }
        }
    }

    // What a map says of itself, last worked out: reading it again as each thing changes elsewhere would take long.
    private (EditedMap Map, long Revision, int Interiors, MapSheet? Sheet)? mapSheet;

    private MapSheet? SheetOf(EditedMap map)
    {
        if (maps is null)
            return null;
        if (mapSheet is var (last, revision, interiors, sheet) && last == map && revision == maps.Revision && interiors == map.InteriorBoxes.Count)
            return sheet;
        try
        {
            sheet = maps.Edition.Game.Module.MapFormat(maps.Edition)?.Describe(map);
        }
        catch (Exception error) when (error is InvalidDataException or InvalidOperationException or ArgumentException or NotSupportedException)
        {
            Serilog.Log.Warning(error, "Couldn't tell what the map {Map} says of itself", map.Name);
            sheet = null;
        }
        mapSheet = (map, maps.Revision, map.InteriorBoxes.Count, sheet);
        return sheet;
    }

    private IReadOnlyList<PartField> FieldsOf(MapContent content) => maps?.Edition.Game.Module.MapFormat(maps.Edition)?.Fields(content) ?? [];

    // Changes a part of a map, to undo.
    private void Change(EditedMap map, MapPart part, IReadOnlyList<object> to)
    {
        if (maps?.Edition.Game.Module.MapFormat(maps.Edition) is not { } format)
            return;
        IReadOnlyList<object> before = part.Values;
        to = format.Kept(part.Content, before, to);
        maps.Set(map, part, to);
        edits.Add([WorldEdit.To(map, part, -1, before, to)]);
        ShowTools();
    }

    // Takes a part out of its map, to undo; or says why it can't be.
    private void Delete(EditedMap map, MapPart part)
    {
        if (maps is null)
            return;
        if (maps.KeptBecause(map, part) is { } kept)
        {
            maps.Say(kept, failed: true);
            return;
        }
        edits.Add([WorldEdit.To(map, part, maps.Remove(map, part), part.Values, null)]);
        ShowTools();
    }

    // Changes what a map says of itself, to undo.
    private void Change(EditedMap map, MapValues to)
    {
        if (maps is null || SheetOf(map) is not { } sheet || to.Same(sheet.Values))
            return;
        if (to.Parent == 0 && sheet.Values.Parent != 0 && sheet.FarParents > 0)
        {
            maps.Say($"{map.Name} needs its parent: {sheet.FarParents:N0} of its entities have their low-detail model in it", failed: true);
            return;
        }
        MapValues? before = map.Values;
        maps.Set(map, to);
        edits.Add([WorldEdit.To(map, before, to)]);
        ShowTools();
    }

    // Goes to a map, or to what's picked in it: where all its entities are, looked at from as far as fits them.
    private void FrameMap()
    {
        if (MapsPanel.PickedPart is { Map: var within, Part: var part })
        {
            if (within.BoxOf(part) is { } box)
                Frame((box.Min + box.Max) / 2, Vector3.Distance(box.Min, box.Max) / 2, room: 1);
            return;
        }
        if (Properties.Map.Shown is var (_, sheet) && Viewport.Renderer is not null)
            Frame((sheet.Values.Entities.Min + sheet.Values.Entities.Max) / 2, Vector3.Distance(sheet.Values.Entities.Min, sheet.Values.Entities.Max) / 2, room: 1);
    }

    // One that nothing takes the place of from afar, as the game's modders call it.
    private const string Orphan = "Orphan HD";

    // The map what's picked is in, or how many.
    private string WhereOf(IReadOnlyList<WorldPick> picks)
    {
        string[] names = [.. picks.Select(pick => maps?.Find(pick.Node)?.Map?.Name ?? (pick.Node.Placed ? "" : streamed?.NameOf(pick.Node.Id.Map) ?? "")).Distinct()];
        return names.Length == 1 ? $"in {names[0]}" : $"in {names.Length} maps";
    }

    private static WorldPick PickOf(WorldLodNode node) => new(node.Asset, node, -1, node.Transform);

    private static uint HashOf(WorldLodNode node, MapEntity? entity) => entity?.Hash ?? node.Asset.Hash;

    // How a rotation reads: as it was typed, when it's the one typed last.
    private Vector3 DegreesOf(Quaternion rotation) => typedRotation is var (typed, degrees) && MathF.Abs(Quaternion.Dot(typed, rotation)) > .9999999f
        ? degrees : EulerAngles.Of(rotation);

    // What the file of a map that isn't open has of a placement, once it's read: the panel shows it then.
    private MapEntity? EntityOf(WorldPick pick)
    {
        if (!CanOpenMap(pick) || streamed is not { } index || maps is not { } all || all.Edition.Game.Module.MapFormat(all.Edition) is not { } format)
            return null;
        uint map = pick.Node.Id.Map;
        if (!lookedUp.TryGetValue(map, out Task<Dictionary<int, MapEntity>>? reading))
        {
            lookedUp[map] = reading = Task.Run(() => index.ReadMap(map) is { } data ? format.Read(data, index.FindObject).Entities.ToDictionary(entity => entity.Index) : []);
            reading.ContinueWith(done =>
            {
                if (done.Exception is { } error)
                    Serilog.Log.Warning(error, "Couldn't read what the map {Map} has of its objects", map);
                Dispatcher.UIThread.Post(ShowProperties);
            }, TaskScheduler.Default);
        }
        return reading.IsCompletedSuccessfully ? reading.Result.GetValueOrDefault(pick.Node.Id.Index) : null;
    }

    // The tints there are to choose from, once they're read: the panel shows them then. Objects of other models have others.
    private ObjectTints TintsOf(IReadOnlyList<WorldPick> picks)
    {
        WorldAssetKey asset = picks[0].Node.Asset;
        if (streamed is not { } index || picks.Any(pick => pick.Node.Asset != asset))
            return ObjectTints.None;
        if (!tints.TryGetValue(asset, out Task<ObjectTints>? reading))
        {
            tints[asset] = reading = Task.Run(() =>
            {
                if (!index.Hold())
                    return ObjectTints.None;
                try
                {
                    return index.Tints(asset);
                }
                finally
                {
                    index.Release();
                }
            });
            reading.ContinueWith(done =>
            {
                if (done.Exception is { } error)
                    Serilog.Log.Warning(error, "Couldn't read the tints of {Asset}", asset);
                Dispatcher.UIThread.Post(ShowProperties);
            }, TaskScheduler.Default);
        }
        return reading.IsCompletedSuccessfully ? reading.Result : ObjectTints.None;
    }

    // What takes a placement's place from afar, as the world has it; null for nothing.
    private WorldLodNode? ParentOf(WorldPick pick)
    {
        WorldEntityId? id = pick.Node.Parent;
        if (maps?.Find(pick.Node) is { Entity.Parent: var (map, index), Map: { } own })
        {
            if (map == 0 && own.Objects.FirstOrDefault(placed => placed.Entity?.Index == index) is { } beside)
                return beside.Node;
            id = (map == 0 ? own.Game : map) is { } number ? new WorldEntityId(number, index) : null;
        }
        if (id is not { } far)
            return null;
        if (parentFound is not var (last, node) || last != far)
            parentFound = (far, node = streamed?.Lod.Nodes.FirstOrDefault(each => each.Id == far));
        return node;
    }

    // The one last looked for among all the world's.
    private (WorldEntityId Id, WorldLodNode? Node)? parentFound;

    private void SelectParent()
    {
        if (Picks is not [var pick] || ParentOf(pick) is not { } parent || Viewport.Renderer is not { } renderer)
            return;
        StopMoving();
        ReleaseGizmo();
        renderer.PickWorld(new WorldPick(parent.Asset, parent, -1, renderer.WorldTransformOf(parent, -1)));
        ShowTools();
    }

    // ---------------- What's changed ----------------

    private void OnPropertyEdited(ObjectField field, float value)
    {
        if (field >= ObjectField.Distance)
        {
            changing = (field, value);
            if (field is ObjectField.Natural or ObjectField.Artificial)
                LookAs(field, value);
            return;
        }
        if (Viewport.Renderer is not { } renderer || taken != GizmoHandle.None)
            return;
        StopMoving();
        // Everything picked goes there as the number is dragged; kept once it's let go of.
        if (takenPicks.Length == 0)
            TakePicks(renderer);
        renderer.MoveWorldPlacements([.. takenPicks.Select(taking =>
        {
            Matrix4x4 to = With(taking.Pick.Transform, field, value);
            return (taking.Pick.Node, taking.Pick.Instance, (Matrix4x4?)(maps?.Find(taking.Pick.Node)?.Allowed(to) ?? to));
        })]);
        ShowValues();
        DrawWhileDragged();
    }

    // What's picked is lit and coloured as a number being dragged has it, before any of it is changed in its map.
    private void LookAs(ObjectField field, float value)
    {
        var looks = new Dictionary<WorldLodNode, ObjectLook>(placedLooks, ReferenceEqualityComparer.Instance);
        foreach (WorldPick pick in Picks)
        {
            PlacedObject? own = maps?.Find(pick.Node);
            if (own is null && !CanOpenMap(pick))
                continue;
            ObjectLook look = (own?.Values ?? EntityOf(pick)?.Values(0))?.Look ?? new ObjectLook(255, 255, pick.Node.EntityFlags, pick.Node.TintValue);
            looks[pick.Node] = field switch
            {
                ObjectField.Natural => look with { Natural = Byte(value) },
                _ => look with { Artificial = Byte(value) },
            };
        }
        streamer?.SetLooks(looks);
        placedLooks = looks;
        Viewport.Renderer?.RefreshWorldPlacements([.. Picks.Select(pick => pick.Node)]);
        DrawWhileDragged();
    }

    private static byte Byte(float number) => (byte)Math.Clamp(MathF.Round(number), 0, 255);

    // The view waits for the window's messages to run out, and a drag keeps them coming: a frame at least now and then.
    private void DrawWhileDragged()
    {
        if (Stopwatch.GetElapsedTime(drawnForProperties) > DragFrame)
        {
            Viewport.DrawNow();
            drawnForProperties = Stopwatch.GetTimestamp();
        }
    }

    private void OnPropertyEnded()
    {
        if (takenPicks.Length > 0 && taken == GizmoHandle.None)
            KeepMoves();
        if (changing is var (field, value))
        {
            changing = null;
            Change(Picks, values => field switch
            {
                ObjectField.Distance => values with { Distance = Math.Clamp(value, 1, 30000) },
                ObjectField.Natural => values with { Natural = Byte(value) },
                ObjectField.ChildDistance => values with { ChildDistance = Math.Clamp(value, 0, 30000) },
                _ => values with { Artificial = Byte(value) },
            });
        }
        ShowProperties();
    }

    // Changes what the maps of these say of them, each of the game's in its map, opened for it; to undo as one.
    private void Change(IReadOnlyList<WorldPick> picks, Func<ObjectValues, ObjectValues> change)
    {
        if (maps is null)
            return;
        List<WorldEdit> made = [];
        maps.Together(() =>
        {
            foreach (WorldPick pick in picks)
            {
                if (OwnOf(pick) is not { Map: { } map } own || change(own.Values) is var now && now == own.Values)
                    continue;
                made.Add(new WorldEdit(own.Node, -1, null, null) { Kind = WorldEditKind.Changed, Own = (map, own, -1), Values = (own.Values, now) });
                maps.Set(own, now);
            }
        });
        edits.Add(made);
        ShowTools();
    }

    /// <summary>A transform with one of its numbers another: a rotation's in degrees, about X, then Y, then Z.</summary>
    private Matrix4x4 With(Matrix4x4 transform, ObjectField field, float value)
    {
        if (!Matrix4x4.Decompose(transform, out Vector3 scale, out Quaternion rotation, out Vector3 position))
            return transform;
        switch (field)
        {
            case ObjectField.PositionX or ObjectField.PositionY or ObjectField.PositionZ:
                position[field - ObjectField.PositionX] = value;
                // The rest as it was, to the last bit.
                return transform with { Translation = position };
            case ObjectField.ScaleXY:
                scale.X = scale.Y = Math.Max(value, .01f);
                break;
            case ObjectField.ScaleZ:
                scale.Z = Math.Max(value, .01f);
                break;
            default:
                Vector3 degrees = DegreesOf(rotation);
                degrees[field - ObjectField.RotationX] = value;
                rotation = EulerAngles.Rotation(degrees);
                // While it's turned by a drag it's worked out from where that began, which stays as it was typed.
                if (takenPicks.Length == 1)
                    typedRotation = (rotation, degrees);
                break;
        }
        return Matrix4x4.CreateScale(scale) * Matrix4x4.CreateFromQuaternion(rotation) * Matrix4x4.CreateTranslation(position);
    }

    // ---------------- Another like it ----------------

    /// <summary>Puts another like each of these where it stands, in its map, and picks them, to be moved from there.</summary>
    private void Duplicate(IReadOnlyList<WorldPick> picks)
    {
        if (maps is null || Carrying || picks.Count == 0)
            return;
        ReleaseGizmo();
        List<PlacedObject> copies = [];
        List<WorldEdit> made = [];
        maps.Together(() =>
        {
            foreach (PlacedObject own in picks.Select(OwnOf).OfType<PlacedObject>().ToArray())
            {
                EditedMap map = own.Map!;
                PlacedObject copy = maps.Copy(own);
                maps.Add(map, copy);
                copies.Add(copy);
                made.Add(new WorldEdit(copy.Node, -1, null, copy.Transform) { Kind = WorldEditKind.Placed, Own = (map, copy, map.Objects.Count - 1) });
            }
        });
        edits.Add(made);
        if (copies.Count > 0)
            Select(copies);
    }
}
