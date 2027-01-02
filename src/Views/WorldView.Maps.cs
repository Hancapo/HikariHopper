using System.Diagnostics;
using System.Numerics;
using Avalonia;
using Avalonia.Controls;
using Avalonia.VisualTree;
using Hikari;
using HikariHopper.Core;
using HikariHopper.Rendering;
using HikariHopper.Rendering.World;
using HikariHopper.ViewModels;

namespace HikariHopper.Views;

// The user's maps in the world: their panel, placing an object of the shelf's where the pointer is, and taking one away.
internal sealed partial class WorldView
{
    // Where an object being placed waits while the pointer is over no surface: far under the world.
    private static readonly Matrix4x4 Away = Matrix4x4.CreateTranslation(0, 0, -5000);

    // A step of the wheel's, in degrees: finer without snap.
    private const float TurnStep = 5;

    // How far the pointer goes, in pixels, before the next object follows it after one is placed.
    private const int NextAfter = 6;

    // How often the surface under a still pointer is asked for again, as the world comes in or fades around it.
    private static readonly TimeSpan SurfaceAgain = TimeSpan.FromMilliseconds(250);

    private MapEdits? maps;
    private IReadOnlyList<EditedMap> mapsOpen = [], mapsShown = [];
    private long placedRevision = -1;

    // The object being placed: where it is, how it's turned, and what its place was last asked for.
    private PlacedObject? carried;
    private Matrix4x4 carriedAt = Away;
    private float turn;
    // What's been taken up from where it stands to follow the pointer: each as it was, the middle of them, and how far
    // the wheel has turned them.
    private (WorldPick Pick, Matrix4x4? Move)[] grabbed = [];
    private Matrix4x4 grabbedFrom;
    private float grabbedTurn;
    private WorldSurface? surface;
    private float? surfaceOffset;
    // The side of what's carried that's against the surface; and those chosen, which others of the same model have too.
    private SurfaceSide side;
    private readonly Dictionary<WorldAssetKey, SurfaceSide> sides = [];
    private bool connecting;
    private readonly ConnectorHandles connectors = new();
    private WorldConnector[] pieceEnds = [];
    private int entry;
    private float twist;
    private (PlacedObject Piece, WorldConnector Exit)? continuing;
    private (int X, int Y)? placedPointer;
    // Which way the camera looked then: with the look held the pointer stays in the middle, and the view turns.
    private (float Yaw, float Pitch) placedLook;
    private ((int X, int Y) Pointer, OrbitCamera.State Camera, long At) asked;

    /// <summary>The panel of the user's maps, beside the view (<see cref="WorldToolSettings.Maps"/>).</summary>
    internal MapsPanel MapsPanel { get; } = new() { IsVisible = false };

    /// <summary>The object being placed; none otherwise.</summary>
    internal WorldObject? Placing => carried?.Item;

    /// <summary>Whether what's selected follows the pointer, to be put down somewhere else.</summary>
    internal bool Moving => grabbed.Length > 0;

    // Whether something follows the pointer: a new object, or what's selected.
    private bool Carrying => carried is not null || Moving;

    // The one piece that does, whose ends, base and scale count; none for several, which go by their middle.
    private WorldLodNode? Piece => carried?.Node ?? (grabbed is [var only] ? only.Pick.Node : null);

    private void SetUpMaps()
    {
        MapsPanel.Left += Viewport.FocusViewport;
        MapsPanel.Picked += Select;
        MapsPanel.MapPicked += () =>
        {
            // What's being placed goes in it.
            if (!Carrying)
                Select([]);
        };
        MapsPanel.Moved += ShowProperties;
        MapsPanel.PartDeleteRequested += Delete;
        MapsPanel.PartMenuRequested += (line, at) => OpenMenu(MapsPanel, at, maps?.NameOf(line.Part) ?? "", $"in {line.Map.Name}", items =>
        {
            // What a batch is made of.
            if (line.Part.Content is MapContent.GrassBatches or MapContent.PropBatches && bridge is { } model)
            {
                WorldFile? file = streamed?.FindObject(line.Part.Named(line.Part.Values)) is { } item ? ModelOf(item) : null;
                items.Item("box", "Open model", () => OpenModel(model, file!), enabled: file is not null);
                items.Separator();
            }
            items.Item("focus", "Go to it", FrameMap);
            items.Item("trash-2", "Delete", () => Delete(line.Map, line.Part));
        });
        MapsPanel.Toggled += placed => Toggle(PickOf(placed));
        MapsPanel.FrameRequested += FrameSelection;
        MapsPanel.DeleteRequested += Delete;
        MapsPanel.MenuRequested += OpenMapMenu;
        MapsPanel.OpenRequested += () => _ = PickMapFile();
        SetUpProject();
        SetUpProperties();
        Shelf.PlaceRequested += StartPlacing;
        Shelf.MapRequested += OpenMapChooser;
        Viewport.WheelTurned = Turn;
        Viewport.DeletePressed += () =>
        {
            if (!Carrying)
                Delete(Picks);
        };
    }

    // The user's maps of the world shown, or none: put in the world as they were left.
    private void ShowMapsOf(MapEdits? now)
    {
        StopPlacing();
        if (!ReferenceEquals(maps, now))
        {
            if (maps is not null)
                maps.Changed -= OnMapsChanged;
            maps = now;
            if (maps is not null)
                maps.Changed += OnMapsChanged;
        }
        if (maps is not null && streamed is not null)
            maps.Show(streamed);
        MapsPanel.Maps = maps;
        Properties.Use(maps?.Edition.Game.Module.MapFormat(maps.Edition));
        lookedUp.Clear();
        tints.Clear();
        parentFound = null;
        mapsOpen = [.. maps?.Maps ?? []];
        mapsShown = [.. mapsOpen.Where(map => !map.Hidden)];
        placedRevision = -1;
        PutPlaced();
        OnMapsChanged();
        ShowProjectOf(maps);
    }

    private void OnMapsChanged()
    {
        Shelf.PlaceIn = maps?.Current?.Name;
        if (maps is null)
            return;
        // What was done to a map closed can't be undone.
        bool others = !mapsOpen.SequenceEqual(maps.Maps);
        if (others)
        {
            mapsOpen = [.. maps.Maps];
            edits.Keep(mapsOpen);
        }
        EditedMap[] shown = [.. maps.Maps.Where(map => !map.Hidden)];
        if (!mapsShown.SequenceEqual(shown))
        {
            StopMoving();
            // What the game has of one closed, or hidden, stands where it was; of one shown again, where it's been moved.
            foreach (PlacedObject placed in mapsShown.Except(shown).SelectMany(map => map.Objects).Where(placed => placed is { Node.Placed: false, Moved: true }))
                Viewport.Renderer?.MoveWorldPlacement(placed.Node, -1, null);
            foreach (PlacedObject placed in shown.Except(mapsShown).SelectMany(map => map.Objects).Where(placed => placed.Transform != placed.Node.Transform))
                Viewport.Renderer?.MoveWorldPlacement(placed.Node, -1, placed.Transform);
            mapsShown = shown;
            if (Picks.Any(pick => pick.Node.Placed && !InSight(pick)))
                Viewport.Renderer!.PickWorldPlacements(Picks.Where(pick => !pick.Node.Placed || InSight(pick)));
            ShowTools();
        }
        // One closed isn't in the Inspector any more, hidden or not.
        else if (others)
        {
            ShowProperties();
        }
        if (placedRevision != maps.Revision)
            TellStreamer();

        bool InSight(WorldPick pick) => maps.Find(pick.Node) is { Map.Hidden: false } || maps.FurnishedBy(pick.Node) is not null;
    }

    // The renderer stands each where it is now, which a new one, or a world streamed again, doesn't know.
    private void PutPlaced()
    {
        if (Viewport.Renderer is not { } renderer)
            return;
        foreach (PlacedObject placed in (maps?.Maps.Where(map => !map.Hidden).SelectMany(map => map.Objects) ?? []).Where(placed => placed.Node.Placed || placed.Moved))
            renderer.MoveWorldPlacement(placed.Node, -1, placed.Transform);
        if (carried is not null)
            renderer.MoveWorldPlacement(carried.Node, -1, carriedAt);
    }

    private void TellStreamer()
    {
        placedRevision = maps?.Revision ?? -1;
        if (streamed is not null)
            maps?.Furnish(streamed);
        var (shown, hidden, looks) = maps?.Drawn() ?? ([], [], []);
        streamer?.SetPlaced(shown, carried?.Node, hidden, looks, maps?.Maps.Where(map => !map.Hidden).Select(map => map.Game).OfType<uint>().ToHashSet());
        // Those that look otherwise than they did are drawn so where they stand.
        Viewport.Renderer?.RefreshWorldPlacements([.. looks.Where(entry => !placedLooks.TryGetValue(entry.Key, out var was) || was != entry.Value).Select(entry => entry.Key),
            .. placedLooks.Keys.Where(node => !looks.ContainsKey(node))]);
        placedLooks = looks;
    }

    private Dictionary<WorldLodNode, ObjectLook> placedLooks = new(ReferenceEqualityComparer.Instance);

    // ---------------- Placing ----------------

    /// <summary>An object from the Asset Browser follows the pointer until placed or cancelled.</summary>
    internal void StartPlacing(WorldObject item)
    {
        if (maps is null || bridge is not { InWorld: true } || streamer is null)
            return;
        StopMoving();
        ReleaseGizmo();
        Viewport.Renderer?.PickWorld(null);
        hoverPointer = null;
        placedPointer = null;
        entry = 0;
        TakeUp(maps.Make(item, Away));
        ShowTools();
        Viewport.FocusViewport();
    }

    private void TakeUp(PlacedObject? placed)
    {
        carried = placed;
        carriedAt = Away;
        side = SurfaceSide.Bottom;
        surface = null;
        ClearConnectors();
        ReadPlacementMode();
        asked = default;
        if (placed is not null)
            Viewport.Renderer?.MoveWorldPlacement(placed.Node, -1, Away);
        TellStreamer();
    }

    /// <summary>
    /// What's selected follows the pointer over the world's surfaces, as an object being placed does, once the pointer
    /// moves; a click puts it down there, to undo as one move.
    /// </summary>
    internal void StartMoving()
    {
        if (Carrying || bridge is not { InWorld: true } || Viewport.Renderer is not { } renderer || Picks.Count == 0)
            return;
        ReleaseGizmo();
        grabbedFrom = carriedAt = Middle;
        grabbed = PicksToMove(renderer);
        grabbedTurn = 0;
        side = SurfaceSide.Bottom;
        WaitForPointer();
        entry = 0;
        surface = null;
        asked = default;
        ClearConnectors();
        ReadPlacementMode();
        ShowTools();
        Viewport.FocusViewport();
    }

    // Nothing follows the pointer until it moves from where it is now.
    private void WaitForPointer()
    {
        placedPointer = hoverPointer;
        placedLook = Viewport.Renderer?.Camera is { } camera ? (camera.Yaw, camera.Pitch) : default;
    }

    // What's selected goes back to where it stood.
    private void StopMoving()
    {
        if (!Moving)
            return;
        var back = grabbed;
        LetGo();
        Viewport.Renderer?.MoveWorldPlacements([.. back.Select(each => (each.Pick.Node, each.Pick.Instance, each.Move))]);
        ShowTools();
    }

    private void LetGo()
    {
        grabbed = [];
        surface = null;
        asked = default;
        ClearConnectors();
        ReadPlacementMode();
    }

    /// <summary>What follows the pointer is let go of: a new object goes, what was selected goes back.</summary>
    internal void StopPlacing()
    {
        StopMoving();
        if (carried is null)
            return;
        TakeUp(null);
        ShowTools();
    }

    private void ClearConnectors()
    {
        connectors.Clear();
        pieceEnds = [];
        continuing = null;
        twist = 0;
    }

    private void ReadPlacementMode()
    {
        WorldPlacementMode mode = Piece is null ? WorldPlacementMode.Pivot : WorldToolSettings.Placement;
        surfaceOffset = mode == WorldPlacementMode.Surface ? WorldToolSettings.SurfaceOffset.Value : null;
        connecting = mode == WorldPlacementMode.Connector;
        if (!connecting)
            ClearConnectors();
    }

    private bool Turn(float steps)
    {
        if (!Carrying)
            return false;
        float step = WheelStep;
        // Keep the unwrapped heading so arbitrary steps (e.g. 7°) stay on the same grid across a full turn.
        ref float angle = ref Turned;
        angle = MathF.Round(angle / step + steps) * step;
        dialStays = DialStays;
        return true;
    }

    /// <summary>
    /// Before each frame, while something follows the pointer: it stands on the surface last found under the pointer, turned
    /// as the wheel has it, and where that is now is asked for, with the pointer or the camera moved or a moment gone by.
    /// </summary>
    private void CarryAlong(ViewportRenderer renderer)
    {
        if (renderer.TakeWorldSurface(out WorldSurface? found) && asked.At != 0)
            surface = found;
        turnsAbout = null;
        if (!Carrying)
            return;
        bool still = placedPointer is { } last && hoverPointer is { } now &&
            Math.Abs(now.X - last.X) + Math.Abs(now.Y - last.Y) < NextAfter &&
            (!Viewport.LookHeld || placedLook == (renderer.Camera.Yaw, renderer.Camera.Pitch));
        if (!still)
        {
            placedPointer = null;
            continuing = null;
        }
        if (connecting && Piece is { } piece && Connect(renderer, piece, still))
        {
            surface = null;
            asked = default;
            return;
        }
        if (hoverPointer is not { } pointer || still)
        {
            surface = null;
            CarryTo(null, renderer);
            return;
        }
        OrbitCamera.State camera = renderer.Camera.Current;
        if ((asked.Pointer != pointer || asked.Camera != camera || Stopwatch.GetElapsedTime(asked.At) > SurfaceAgain)
            && renderer.AskWorldSurface(pointer.X, pointer.Y, carried is not null ? [(carried.Node, -1)]
                : [.. grabbed.Select(each => (each.Pick.Node, each.Pick.Instance))]))
            asked = (pointer, camera, Stopwatch.GetTimestamp());
        CarryTo(surface, renderer);
    }

    private bool Connect(ViewportRenderer renderer, WorldLodNode node, bool still)
    {
        pieceEnds = renderer.WorldConnectors(node.Asset);
        if (pieceEnds.Length == 0)
        {
            connectors.Clear();
            // Wait for the model before deciding it has no ends and falling back to its pivot.
            if (!renderer.IsWorldReady(node.Asset))
            {
                if (!Moving)
                    MovePreview(Away, renderer);
                return true;
            }
            return false;
        }
        entry %= pieceEnds.Length;
        renderer.GatherConnectors(node, connectors.Candidates);
        var (width, height) = Viewport.SurfaceSize;
        Vector2 pointer = hoverPointer is { } p ? new(p.X, p.Y) : new(-100, -100);
        WorldConnector? follow = continuing is { } next && next.Piece.Map is not null
            ? next.Exit.Transformed(next.Piece.Transform) : null;
        connectors.Update(renderer.Camera, width, height, pointer, pieceEnds, follow);
        if (connectors.Target is not { } target || still && follow is null)
            return false;
        // A transition can have a narrow end and a wide one. Only the fitting end can face this target.
        if (!pieceEnds[entry].Fits(target))
            entry = Array.FindIndex(pieceEnds, end => end.Fits(target));
        MovePreview(pieceEnds[entry].Join(target, float.DegreesToRadians(twist % 360)), renderer);
        turnsAbout = (target.Center, target.Out);
        return true;
    }

    private void CarryTo(WorldSurface? at, ViewportRenderer? renderer)
    {
        if (Moving)
        {
            // Over no surface, it stays where it last was.
            if (at is { } under && renderer is not null)
            {
                MovePreview(Grabbed(under, renderer), renderer);
                TurnAbout(under);
            }
            return;
        }
        if (carried is null)
            return;
        float heading = float.DegreesToRadians(turn % 360);
        Matrix4x4 to = Away;
        if (at is { } hit)
        {
            if (pieceEnds.Length > 0)
            {
                // Start a route at the selected end. The model pivot can be far below the road.
                WorldConnector end = pieceEnds[entry];
                Vector3 anchor = end.Kind == ConnectorKind.Tube ? end.Center - end.Up * (end.Width / 2) : end.Center;
                to = Matrix4x4.CreateTranslation(-anchor) * Matrix4x4.CreateRotationZ(heading) * Matrix4x4.CreateTranslation(hit.Position);
            }
            else if (surfaceOffset is null)
                to = Matrix4x4.CreateRotationZ(heading) * Matrix4x4.CreateTranslation(hit.Position);
            else if (renderer?.WorldBox(carried.Node.Asset) is { } box)
            {
                side = SideOn(hit, carried.Node.Asset, box);
                to = hit.Place(heading, WorldSurface.RestOf(side, box.Least, box.Most), surfaceOffset.Value, side);
            }
        }
        MovePreview(to, renderer);
        if (at is { } on && to != Away)
            TurnAbout(on);
    }

    private SurfaceSide SideOn(WorldSurface hit, WorldAssetKey model, (Vector3 Least, Vector3 Most) box) =>
        sides.TryGetValue(model, out SurfaceSide chosen) ? chosen : hit.SideOf(box.Least, box.Most);

    // The next side of what's carried is put against the surface, which its copies are too. False when it doesn't rest on one by a side.
    private bool TurnOver()
    {
        if (surfaceOffset is null || pieceEnds.Length > 0 || Piece is not { } piece)
            return false;
        sides[piece.Asset] = (SurfaceSide)(((int)sides.GetValueOrDefault(piece.Asset, side) + 1) % Enum.GetValues<SurfaceSide>().Length);
        return true;
    }

    // What's carried turns about where it stands, upright unless it's laid on the slope.
    private void TurnAbout(WorldSurface on) =>
        turnsAbout = (on.Position, surfaceOffset is null || pieceEnds.Length > 0 ? Vector3.UnitZ : on.Normal);

    // Where what's selected stands on a surface: turned by the wheel from how it stood, with its size; on the slope, or
    // by the end of a piece, when it's one and it's placed so.
    private Matrix4x4 Grabbed(WorldSurface hit, ViewportRenderer renderer)
    {
        Matrix4x4 turned = Matrix4x4.CreateRotationZ(float.DegreesToRadians(grabbedTurn % 360));
        Matrix4x4 stood = grabbedFrom with { Translation = Vector3.Zero };
        if (Piece is { } piece && pieceEnds.Length > 0)
        {
            WorldConnector end = pieceEnds[entry];
            Vector3 anchor = end.Kind == ConnectorKind.Tube ? end.Center - end.Up * (end.Width / 2) : end.Center;
            return Matrix4x4.CreateTranslation(-anchor) * stood * turned * Matrix4x4.CreateTranslation(hit.Position);
        }
        if (surfaceOffset is { } offset && Piece is { } based && renderer.WorldBox(based.Asset) is { } box
            && Matrix4x4.Decompose(grabbedFrom, out Vector3 scale, out Quaternion rotation, out _))
        {
            side = SideOn(hit, based.Asset, box);
            float heading = WorldSurface.HeadingOf(Matrix4x4.CreateFromQuaternion(rotation), side) + float.DegreesToRadians(grabbedTurn % 360);
            return Matrix4x4.CreateScale(scale) * hit.Place(heading, WorldSurface.RestOf(side, box.Least, box.Most) * scale, offset, side);
        }
        return stood * turned * Matrix4x4.CreateTranslation(hit.Position);
    }

    private void MovePreview(Matrix4x4 to, ViewportRenderer? renderer)
    {
        if (!Carrying || to == carriedAt)
            return;
        carriedAt = to;
        if (carried is not null)
        {
            renderer?.MoveWorldPlacement(carried.Node, -1, to);
            return;
        }
        renderer?.MoveWorldPlacements([.. grabbed.Select(each =>
        {
            WorldPick pick = each.Pick;
            Matrix4x4 at = grabbed.Length == 1 ? to : TransformGizmos.With(pick.Transform, grabbedFrom, to, scales: false);
            return (pick.Node, pick.Instance, (Matrix4x4?)(maps?.Find(pick.Node)?.Allowed(at) ?? at));
        })]);
        ShowValues();
    }

    /// <summary>
    /// Place the object in the current map, then select it for moving or carry another copy; or put down what was selected.
    /// </summary>
    internal void PlaceHere()
    {
        if (Moving)
        {
            var moved = grabbed;
            LetGo();
            KeepMoves(moved);
            ShowTools();
            return;
        }
        if (carried is not { } placed || maps is null || carriedAt == Away)
            return;
        EditedMap map = maps.Current ?? maps.New();
        maps.Move(placed, carriedAt);
        maps.Add(map, placed);
        edits.Add(new WorldEdit(placed.Node, -1, null, placed.Transform) { Kind = WorldEditKind.Placed, Own = (map, placed, map.Objects.Count - 1) });
        WorldToolSettings.Tool = WorldTool.Move;
        if (!WorldToolSettings.KeepPlacing)
        {
            WorldToolSettings.Toolbar = true;
            Select([placed]);
            return;
        }
        WaitForPointer();
        // Continue through the straightest available exit until the pointer moves to another handle.
        WorldConnector? exit = pieceEnds.Length < 2 ? null : pieceEnds.Where((_, i) => i != entry)
            .MinBy(end => Vector3.Dot(end.Out, pieceEnds[entry].Out));
        TakeUp(maps.Make(placed.Item, Away));
        if (exit is { } end)
            continuing = (placed, end);
        ShowTools();
    }

    /// <summary>Stands the object being placed at a spot, as the surface under the pointer does; for tests.</summary>
    internal void CarryTo(Vector3 at) => CarryTo(new WorldSurface(at, Vector3.UnitZ), Viewport.Renderer);

    // ---------------- The user's objects ----------------

    // What's picked in the view, the last picked last.
    private IReadOnlyList<WorldPick> Picks => Viewport.Renderer?.WorldPicks ?? [];

    // Those of it that are the user's.
    private PlacedObject[] Own() => maps is null ? [] : [.. Picks.Select(pick => maps.Find(pick.Node)).OfType<PlacedObject>()];

    private static WorldPick PickOf(PlacedObject placed) => new(placed.Node.Asset, placed.Node, -1, placed.Transform);

    private void Select(IReadOnlyList<PlacedObject> objects)
    {
        StopPlacing();
        ReleaseGizmo();
        Viewport.Renderer?.PickWorldPlacements(objects.Select(PickOf));
        ShowTools();
    }

    // Adds a placement to what's picked, or leaves it out when it's picked already.
    private void Toggle(WorldPick pick)
    {
        StopPlacing();
        ReleaseGizmo();
        WorldPick[] others = [.. Picks.Where(other => !ReferenceEquals(other.Node, pick.Node) || other.Instance != pick.Instance)];
        Viewport.Renderer?.PickWorldPlacements(others.Length < Picks.Count ? others : others.Append(pick));
        ShowTools();
    }

    // ---------------- The game's maps ----------------

    // Whether a placement is an entity of one of the game's maps, which can be opened: not part of an interior, nor one
    // of a batch, nor the game's water.
    private bool CanOpenMap(WorldPick pick) => maps is not null && streamed is not null && pick.Instance < 0 && !pick.Node.Placed && pick.Node.Grass is null
        && !streamed.IsInInterior(pick.Node) && streamed.PlacementDetail(pick.Node) is null;

    /// <summary>
    /// Opens one of the game's maps to change, or finds it open: its objects are the world's own, which nothing is
    /// different of until they're changed. Null when it can't be, which the address row says.
    /// </summary>
    internal EditedMap? OpenGameMap(uint number) =>
        maps?.FindGame(number) ?? (streamed is null ? null : OpenMap(streamed.NameOf(number), number, file: null));

    private async Task PickMapFile()
    {
        if (maps is not { } all || all.Edition.Game.Module.MapFormat(all.Edition) is not { } format)
            return;
        IReadOnlyList<string> files = await Infrastructure.AppServices.Dialogs.PickOpenFilesAsync("Open files",
            [new FileFilter("Map Data", [$"*{format.Extension}"])], allowMultiple: true, startPath: WorldToolSettings.MapsFolders(all.Edition.Id).FirstOrDefault());
        // The world can have gone while the files were picked.
        foreach (string file in files)
            if (ReferenceEquals(maps, all))
                OpenMapFile(file);
    }

    /// <summary>
    /// Opens a map's file, shown in the place of the game's own of its name if there's one. Null when it can't be, or one
    /// of its name is open, which the address row says.
    /// </summary>
    internal EditedMap? OpenMapFile(string file)
    {
        if (maps is null || streamed is null)
            return null;
        string name = Path.GetFileNameWithoutExtension(file).ToLowerInvariant();
        if (maps.Maps.Any(open => open.Name == name))
        {
            maps.Say($"{name} is open already: close it to open its file", failed: true);
            return null;
        }
        return OpenMap(name, streamed.FindMap(name), file);
    }

    private EditedMap? OpenMap(string name, uint? number, string? file)
    {
        if (ReadMap(name, number, file, out string problem) is not { } map)
        {
            if (problem.Length > 0)
                maps!.Say($"Couldn't open {name}: {problem}", failed: true);
            return null;
        }
        MapsPanel.Fold(map);
        WorldToolSettings.Maps = true;
        return map;
    }

    // Opens a map, or says why it can't be.
    private EditedMap? ReadMap(string name, uint? number, string? file, out string problem)
    {
        problem = "";
        if (maps is null || streamed is null || maps.Edition.Game.Module.MapFormat(maps.Edition) is not { } format)
            return null;
        try
        {
            byte[] data = file is not null ? File.ReadAllBytes(file) : streamed.ReadMap(number!.Value) ?? throw new FileNotFoundException("it isn't among the game's files");
            MapContents? before = file is not null && number is { } own && streamed.ReadMap(own) is { } game ? format.Read(game, streamed.FindObject) : null;
            return maps.Open(name, data, format.Read(data, streamed.FindObject), streamed, number, file, before);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or InvalidDataException or ArgumentException or NotSupportedException or OverflowException)
        {
            Serilog.Log.Error(error, "Couldn't open the map {Map}", name);
            problem = error.Message;
            return null;
        }
    }

    // A placement's object in its map, the game's opened for it; null for one that can't be changed.
    private PlacedObject? OwnOf(WorldPick pick)
    {
        if (maps?.Find(pick.Node) is { } own)
            return own;
        return CanOpenMap(pick) && OpenGameMap(pick.Node.Id.Map) is not null ? maps!.Find(pick.Node) : null;
    }

    private void Delete(IReadOnlyList<WorldPick> picks)
    {
        if (maps is null || picks.Count == 0)
            return;
        List<PlacedObject> own = [];
        maps.Together(() => own.AddRange(picks.Select(OwnOf).OfType<PlacedObject>()));
        Delete(own);
    }

    /// <summary>Takes an object out of its map, when it can be.</summary>
    internal void Delete(PlacedObject placed) => Delete([placed]);

    /// <summary>Takes objects out of their maps, those that can be, to undo as one.</summary>
    internal void Delete(IReadOnlyList<PlacedObject> objects)
    {
        if (maps is null || objects.Count == 0)
            return;
        ReleaseGizmo();
        List<WorldEdit> gone = [];
        List<string> kept = [];
        maps.Together(() =>
        {
            foreach (PlacedObject placed in objects)
                if (TakeOut(placed, out string? because) is { } edit)
                    gone.Add(edit);
                else if (because is not null)
                    kept.Add(because);
            if (kept.Count > 0)
                maps.Say(kept.Count == 1 ? kept[0] : $"{kept.Count} of {objects.Count} weren't deleted. {kept[0]}", failed: true);
        });
        Unpick(gone.Select(edit => edit.Node));
        edits.Add(gone);
        ShowTools();
    }

    // Takes one out of its map: what that did, or why it can't be, if there's a reason that isn't said already.
    private WorldEdit? TakeOut(PlacedObject placed, out string? kept)
    {
        kept = null;
        if (placed.Map is not { } map)
            return null;
        kept = maps!.KeptBecause(placed);
        // The low-detail model of another map that stands in for it from afar is to count it no more.
        if (kept is null && MapEdits.ParentMap(placed) is { } parent && maps.FindGame(parent) is null)
        {
            // Of one saved before, the one saved with it, which counts fewer already.
            string? beside = map.File is { } own && streamed is not null ? Path.Combine(Path.GetDirectoryName(own)!, streamed.NameOf(parent) + Path.GetExtension(own)) : null;
            if ((File.Exists(beside) ? OpenMapFile(beside) : OpenGameMap(parent)) is null)
                return null;
            maps.Current = map;
        }
        return kept is null ? new WorldEdit(placed.Node, -1, placed.Transform, null) { Kind = WorldEditKind.Removed, Own = (map, placed, maps.Remove(placed)) } : null;
    }

    private void Unpick(IEnumerable<WorldLodNode> nodes)
    {
        HashSet<WorldLodNode> gone = new(nodes, ReferenceEqualityComparer.Instance);
        if (Picks.Any(pick => gone.Contains(pick.Node)))
            Viewport.Renderer!.PickWorldPlacements(Picks.Where(pick => !gone.Contains(pick.Node)));
    }

    // Edits made together taken back, from the last, or made again.
    private void Apply(IReadOnlyList<WorldEdit> made, bool back)
    {
        if (back)
            made = [.. made.Reverse()];
        Viewport.Renderer?.MoveWorldPlacements([.. made.Where(edit => edit.Kind == WorldEditKind.Moved)
            .Select(edit => (edit.Node, edit.Instance, (back ? edit.Before : edit.After) ?? edit.Own?.Object.Original))]);
        Unpick(made.Where(edit => edit.Kind is WorldEditKind.Placed or WorldEditKind.Removed && edit.Kind == WorldEditKind.Placed == back).Select(edit => edit.Node));
        maps?.Together(() =>
        {
            foreach (WorldEdit edit in made)
            {
                if (edit.OfMap is var (own, was, now))
                {
                    maps.Set(own, back ? was : now);
                    continue;
                }
                if (edit.OfPart is var (within, part, where, first, last))
                {
                    if (last is not null)
                        maps.Set(within, part, back ? first : last);
                    else if (back)
                        maps.Add(within, part, where);
                    else
                        maps.Remove(within, part);
                    continue;
                }
                if (edit.Own is not var (map, placed, at))
                    continue;
                if (edit.Kind == WorldEditKind.Moved)
                    maps.Move(placed, (back ? edit.Before : edit.After) ?? placed.Original);
                else if (edit.Values is var (before, after))
                    maps.Set(placed, back ? before : after);
                else if (edit.Kind == WorldEditKind.Placed == back)
                    maps.Remove(placed);
                else
                    maps.Add(map, placed, at);
            }
        });
        ShowTools();
    }

    // What a placement picked is called and where it's from: a map of the user's, or the game's.
    private WorldPlacement? Describe(WorldPick pick)
    {
        if (maps?.FurnishedBy(pick.Node) is { } map)
            return bridge?.DescribePlacement(pick) is { } inside ? inside with { Detail = $"in {map.Name} · {streamed?.PlacementDetail(pick.Node)}", Map = null } : null;
        if (!pick.Node.Placed || maps?.Find(pick.Node) is not { } own)
            return bridge?.DescribePlacement(pick);
        return new WorldPlacement(own.Item.Name, $"in {own.Map?.Name}", ModelOf(own.Item), null, pick.Position);
    }

    // ---------------- The maps' menus ----------------

    private void OpenMapMenu(MapLine line, Point at)
    {
        if (maps is not { } all || bridge is not { } model)
            return;
        EditedMap map = line.Map;
        if (line.Object is { } placed)
        {
            IReadOnlyList<PlacedObject> objects = MapsPanel.Chosen.Count > 1 ? MapsPanel.Chosen : [placed];
            int among = objects.Select(each => each.Map).Distinct().Count();
            WorldFile? file = objects.Count == 1 ? ModelOf(placed.Item) : null;
            OpenMenu(MapsPanel, at, objects.Count > 1 ? $"{objects.Count:N0} objects" : placed.Item.Name, among > 1 ? $"in {among} maps" : $"in {map.Name}", items =>
            {
                // As the world's menu of it has them.
                if (objects.Count == 1)
                {
                    items.Item("box", "Open model", () => OpenModel(model, file!), enabled: file is not null);
                    items.Separator();
                }
                items.Item("focus", objects.Count > 1 ? "Go to them" : "Go to it", () =>
                {
                    Select(objects);
                    FrameSelection();
                });
                items.Item("hh-duplicate", "Duplicate", () => Duplicate([.. objects.Select(PickOf)]));
                items.Item("trash-2", "Delete", () => Delete(objects));
                items.Separator();
                if (objects.Count > 1)
                {
                    items.Item("copy", "Copy names", () => model.CopyWorldText(string.Join(Environment.NewLine, objects.Select(each => each.Item.Name)), "names"));
                    return;
                }
                items.Submenu("copy", "Copy", copies =>
                {
                    copies.Item("copy", "Name", () => model.CopyWorldText(placed.Item.Name, "name"));
                    copies.Item("copy", "Coordinates", () => model.CopyWorldText(new WorldPlacement("", "", null, null, placed.Transform.Translation).Coordinates, "coordinates"));
                });
                AddShowModel(items, model, file);
            });
            return;
        }
        OpenMenu(MapsPanel, at, map.Name, map.File ?? (map.Game is not null ? "One of the game's" : "Not saved yet"), items =>
        {
            items.Item("save", "Save", () => _ = MapSaving.Save(all, map), enabled: map.Changed);
            items.Item("folder", "Save as…", () => _ = MapSaving.SaveAs(all, map));
            items.Separator();
            items.Item("pencil", "Rename", () => MapsPanel.Rename(map), enabled: map.Game is null);
            items.Item(map.Hidden ? "eye" : "eye-off", map.Hidden ? "Show" : "Hide", () => all.Hide(map, !map.Hidden));
            if (File.Exists(map.File))
                items.Item("external-link", "Show in Explorer", () => Reveal(map.File, select: true));
            // One of the project's is there for as long as its file is.
            if (all.Project?.Has(map.File) != true)
            {
                items.Item("x", "Close", () => _ = CloseMap(all, map));
                if (MapsPanel.Closable is { Count: > 1 } several && several.Contains(map))
                    items.Item("copy-x", "Close all", () => _ = CloseMaps());
            }
            else if (all.Project.IsOutside(map.File))
                items.Item("x", "Take out of the project", () => _ = TakeOut(map.File!));
        });
    }

    // A map with something not saved is asked about first.
    private async Task CloseMap(MapEdits all, EditedMap map)
    {
        if (await LetGo(all, [map], "the map closes"))
            all.Close(map);
    }

    /// <summary>Closes every map there is to close: those with something not saved are asked about first, together.</summary>
    internal async Task CloseMaps()
    {
        if (maps is not { } all || MapsPanel.Closable is not { Count: > 0 } closing || !await LetGo(all, closing, "the maps close"))
            return;
        all.Together(() =>
        {
            // One saved into the project's folder as it was asked about is the project's now.
            foreach (EditedMap map in closing.Where(map => all.Project?.Has(map.File) != true))
                all.Close(map);
        });
    }

    // Whether maps can be closed: those with something not saved are asked about, and saved if that's the answer; with them,
    // the project's files changed in tabs of their own, where those count too.
    private async Task<bool> LetGo(MapEdits all, IReadOnlyList<EditedMap> closing, string because, IReadOnlyList<UnsavedProjectFile>? open = null)
    {
        string extension = all.Edition.Game.Module.MapFormat(all.Edition)?.Extension ?? "";
        UnsavedFile[] files = [.. closing.Where(map => map.Changed).Select(map => new UnsavedFile(map.Name + extension, "World", bridge, () => MapSaving.Save(all, map), () => { })),
            .. (open ?? []).Select(file => new UnsavedFile(ProjectFile.LeafOf(file.File.Path), file.FromGame ? "From the game" : "", bridge, file.Save, file.Show))];
        if (files.Length == 0 || this.FindAncestorOfType<ExplorerScreen>() is not { } anchor)
            return true;
        var prompt = new UnsavedFilesDialog(files, because);
        UnsavedChoice choice = await prompt.Ask(anchor);
        if (choice == UnsavedChoice.Cancel)
            return false;
        bool saved = choice != UnsavedChoice.Save || await UnsavedWork.SaveAll(files) is null;
        prompt.Close();
        return saved;
    }

    private DropdownWindow? chooser;

    // The maps to place in, above the shelf's button.
    private void OpenMapChooser(Control button)
    {
        if (chooser is not null || maps is not { } all)
        {
            chooser?.Close();
            return;
        }
        var rows = new MenuRows(200);
        foreach (EditedMap map in all.Maps)
            rows.Item(ReferenceEquals(map, all.Current) ? "check" : "", map.Name, () => all.Current = map);
        rows.Separator();
        rows.Item("plus", "New map", MapsPanel.NewMap);
        chooser = DropdownWindow.OpenAbove(button, rows, 4, right: true);
        if (chooser is not null)
            chooser.Closed += (_, _) => chooser = null;
    }
}
