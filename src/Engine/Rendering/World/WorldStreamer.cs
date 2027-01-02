using System.Collections.Concurrent;
using System.Collections.Frozen;
using System.Numerics;
using HikariHopper.Core;

namespace HikariHopper.Rendering.World;

/// <summary>
/// Streams a world into a viewport around its camera (after RedFury's WorldSession). Ten times a second the LOD graph is
/// cut where the camera is: the whole map through its lowest levels, the detail near the camera, within the memory
/// budget. Workers read the assets the cut asks for from the game's archives, then all the ones the plan ends with
/// (several at once where the index can, one at a time otherwise), and the first the grass batches nearest the camera; the
/// viewport uploads the assets read, as many a frame as its upload time allows. The cut's static lights are bound to their
/// placements when it changes. Only the UI thread touches the renderer.
/// </summary>
internal sealed class WorldStreamer : IDisposable
{
    private static readonly Serilog.ILogger Logger = Serilog.Log.ForContext<WorldStreamer>();

    /// <summary>What the world may keep at most, and where the GPU's memory can't be told.</summary>
    internal const long ResidenceBytes = 4L * 1024 * 1024 * 1024;

    /// <summary>The least it keeps, however small the GPU's memory.</summary>
    internal const long MinimumResidenceBytes = 1L * 1024 * 1024 * 1024;

    /// <summary>
    /// What the world may keep on a GPU whose memory budget is <paramref name="localBudget"/> bytes (nought where it
    /// can't be told): half of it, between 1 and 4 GB, leaving the rest to the frame's own targets and to whatever else
    /// runs. The limit is also where the plan stops refining detail, so a larger GPU keeps today's 4 GB rather than
    /// drawing further.
    /// </summary>
    internal static long ResidenceFor(ulong localBudget) =>
        localBudget == 0 ? ResidenceBytes : Math.Clamp((long)Math.Min(localBudget / 2, long.MaxValue), MinimumResidenceBytes, ResidenceBytes);

    // Nearby sibling groups streamed at once; admission is checked on their combined cost. RedFury's eight left the
    // uploads waiting on the next cut while a city's levels came in.
    private const int MaxRefinementGroups = 32;

    // Assets read ahead of the uploads, by count for each worker (those being read included) and bytes.
    private const int PreparedPerWorker = 8;
    private const long PreparedBytesLimit = 256L * 1024 * 1024;

    // The workers that read assets at most.
    private const int MaximumWorkers = 16;

    // How long a frame uploads assets read: 2.5 ms while the camera stays, 1 ms while it moves, so the detail coming in
    // as it flies doesn't hold its frames back (the rest goes up once it stops). 8 ms while it stays with this many read
    // and waiting, as after a jump: the whole view is coming in, and it's there sooner.
    private const int ManyPrepared = 24;
    private static readonly long BehindUploadTicks = System.Diagnostics.Stopwatch.Frequency / 125;
    private static readonly long FrameUploadTicks = System.Diagnostics.Stopwatch.Frequency / 400, MovingUploadTicks = System.Diagnostics.Stopwatch.Frequency / 1000;

    /// <summary>
    /// How long an asset the cut no longer asks for stays up, in seconds of streaming: see <see cref="ReleaseAfter"/>.
    /// </summary>
    internal const double ReleaseAfterSeconds = 30;

    // How long a frame lets go of assets left behind: a quarter of a millisecond is a dozen or more of them, several
    // times as many as a flight brings in.
    private static readonly long ReleaseTicks = System.Diagnostics.Stopwatch.Frequency / 4000;

    // What a frame moves out of the buffer pages the assets let go left half empty, once the camera is still, nothing
    // is coming in and nothing is left to let go (what's about to go isn't worth moving): two assets are
    // moved in a frame, no more.
    private const long CompactBytes = 1024 * 1024;
    private const int CompactAssets = 2;

    // Where the camera was at the last frame's uploads, and whether it was there the frame before too.
    private Vector3 uploadEye = new(float.NaN);
    private bool cameraStill;

    // The largest asset uploaded at once.
    private const long LargestAsset = 384L * 1024 * 1024;

    // The plants expanded at once, nearest batches first.
    private const int MaximumGrassInstances = 262144;

    private readonly WorldIndex index;
    private readonly Func<WorldLodNode, Vector2?> ambient;

    // A placement's ambient scales at the hour it's first prepared, as the game sets them when it makes its drawable.
    private readonly Func<WorldLodNode, Vector2> ambientScale;
    private float ambientHours;
    private readonly CancellationTokenSource stop = new();
    private readonly Lock gate = new();
    private readonly SemaphoreSlim workAvailable;
    private readonly ConcurrentQueue<WorldAsset> prepared = new();
    private readonly HashSet<WorldAssetKey> queued = [], failed = [];
    private readonly WorldDeferredRequests deferred = new();
    private readonly WorldStreamingBudget budget;
    private readonly List<string> diagnostics = [];
    private readonly WorldTimeFilter timeFilter = new();
    // The game's maps that aren't there, and the hour and weather that's for; and the ones the last plan and cut left out.
    private IReadOnlySet<uint>? closed, plannedClosed, selectedClosed;
    private (int Hour, string? Weather, IReadOnlySet<string> Shown) closedFor;
    // The game's maps the user has open, there at any hour.
    private IReadOnlySet<uint> open = FrozenSet<uint>.Empty;
    private readonly Task[] workers;

    // What the game draws around the world, read as the streaming starts.
    private readonly WorldEnvironment environment;
    // What the cut asks for, then what the plan will: each once, in the order they're read, and how far through them the
    // workers have looked. From the start again at every selection, for what was let go or put off meanwhile.
    private readonly List<WorldAssetKey> wanted = [];
    private readonly HashSet<WorldAssetKey> wantedKeys = [];
    private int wantedNext;
    private readonly HashSet<WorldAssetKey> loading = [];

    // Those being read whose files changed meanwhile (Forget): read again once they are.
    private readonly HashSet<WorldAssetKey> outdated = [];

    // What the viewport holds, copied when it changed (its WorldResidentRevision) into the one set, which the workers
    // read under the lock; and the revision the workers were last told of.
    private readonly HashSet<WorldAssetKey> resident = [];
    private long residentRevision = -1, signalledRevision = -1;

    // The viewport's costs last told to the budget (its WorldMemoryRevision).
    private long memoryRevision = -1;
    private readonly Action<WorldAssetKey, WorldMemoryCost> observe;

    // The budget's costs as the plan in the background reads them: one copy, filled again once no plan reads it.
    private WorldStreamingBudget? planCosts;

    // What the cut asks for of what's wanted, which an upload doesn't evict.
    private readonly HashSet<WorldAssetKey> requestedKeys = [];

    // The seconds streamed, which say how long ago the cut last asked for an asset. A frame counts for a second at
    // most: time the streaming was stalled or paused for isn't time an asset was left behind.
    private double clock;
    private long preparedBytes;
    private readonly int preparedLimit;
    private float selectionTime;
    private Task<WorldPlan>? planning;
    private bool planPressure, admissionPressure;
    private IReadOnlySet<WorldEntityId> plan = new HashSet<WorldEntityId>();
    // The assets the plan ends with, read ahead of the selections, which get there a level at a time.
    private IReadOnlyList<WorldAssetKey> ahead = [];
    private Vector3 plannedPosition = new(float.NaN);
    private long plannedRevision = -1;
    private int plannedFailures = -1;
    private int? plannedHour;
    private Vector3 selectedPosition = new(float.NaN);
    private long selectedRevision = -1;
    private IReadOnlySet<WorldEntityId>? selectedPlan;
    private long selectedReady = -1;
    private int selectedFailures = -1;
    private int? selectedHour;
    private bool selectionPending = true, firstSelection = true;
    private volatile bool uploadPending;
    private (WorldSelection Display, Vector3 Eye, int Hour)? applying;
    private bool closing;
    private WorldSelection selected = new([], []);
    private ViewportRenderer? renderer;

    private readonly WorldGrass grass = new();
    private readonly HashSet<WorldEntityId> failedGrass = [];
    private WorldEntityId? loadingGrass;
    private long grassRevision, selectedGrassRevision = -1;

    // What the lights were last bound for.
    private IReadOnlyList<WorldLodNode> lightCoverage = [];
    private long lightReady = -1;
    private bool lightsTruncated;
    private Vector3 lightEye;
    private int? lightHour;
    private long lightPlacedRevision = -1;
    private IReadOnlyList<LocalLight>? nearbyLights;

    // The camera's place in the world's timecycle, worked out each frame into the same one.
    private readonly TimecyclePlace place = new();

    private readonly bool held;

    /// <param name="residenceBytes">What the world may keep on the GPU (<see cref="ResidenceFor"/>).</param>
    public WorldStreamer(WorldIndex index, long residenceBytes = ResidenceBytes)
    {
        budget = new WorldStreamingBudget(residenceBytes);
        // Its archives stay open until the work below is done, though another DLC level drops it meanwhile.
        held = index.Hold();
        ambient = index.AmbientOf;
        ambientScale = node => index.AmbientScaleOf(node, ambientHours, LookOf(node) is { } own ? (own.Natural, own.Artificial) : null);
        lookOf = LookOf;
        movable = index.IsMovable;
        rootOf = index.Lod.RootOf;
        // Where each map's placements are, made ready before a frame asks.
        _ = Task.Run(() => index.Lod.StandsIn(0));
        this.index = index;
        observe = budget.Observe;
        // Half the cores leave the UI thread and the GPU's driver theirs.
        int count = index.LoadsConcurrently ? Math.Clamp(Environment.ProcessorCount / 2, 1, MaximumWorkers) : 1;
        preparedLimit = Math.Max(16, count * PreparedPerWorker);
        workAvailable = new SemaphoreSlim(0, count);
        workers = [.. Enumerable.Range(0, count).Select(n => Task.Run(() => Work(grass: n == 0)))];
        environment = index.CreateEnvironment();
    }

    /// <summary>The cut's lights bound to their placements, last time they were.</summary>
    public int LightCount { get; private set; }


    /// <summary>
    /// How long an asset the cut no longer asks for stays up before it's let go, in seconds of streaming; infinity keeps
    /// them until the budget needs their room. Without it the world kept every model the camera had passed until the
    /// budget was full: a flight across the city held all of it, and the memory never came back down.
    /// </summary>
    /// <remarks>
    /// Thirty seconds: the cut itself is never let go (it's asked for at every selection), so this only says how long
    /// what's behind waits for the camera to come back. Flying straight across GTA V's city for 90 seconds at 50 m/s,
    /// the cut dropped assets 37,700 times and asked again for 30,200 of them: 26,900 within a second (the plan
    /// settling), 3,100 within thirty, 200 later. A shorter wait reads those again (1,000 more with ten seconds); a
    /// longer one only keeps more of the trail, about 150 assets and 40 MB of the budget for each second of that flight.
    /// </remarks>
    internal double ReleaseAfter { get; set; } = ReleaseAfterSeconds;

    /// <summary>The plants expanded and shown.</summary>
    public int GrassInstances { get; private set; }

    /// <summary>The weather the world is shown in (<see cref="WorldEnvironment.Weather"/>): it changes as soon as it's read.</summary>
    public string? Weather
    {
        get => environment.Weather;
        set => environment.Weather = value;
    }

    /// <summary>What it says in the status bar: the placements drawn, and what's streamed in.</summary>
    public string Status { get; private set; } = "";

    /// <summary>Whether assets are still being read or uploaded for where the camera is.</summary>
    public bool Busy
    {
        get
        {
            lock (gate)
                return environment.Reading || planning is not null || selecting is not null || binding is not null || loading.Count > 0 || loadingGrass is not null || !prepared.IsEmpty || uploadPending
                    || wanted.Any(key => !resident.Contains(key) && !failed.Contains(key) && !deferred.Contains(key))
                    || grass.Next(failedGrass) is not null;
        }
    }

    /// <summary>Whether there's something to do now, with nothing to wait for: uploads, or a cut or a plan that's ready.</summary>
    public bool CanGoOn => uploadPending || applying is not null || !prepared.IsEmpty || selecting?.IsCompleted == true || planning?.IsCompleted == true;

    /// <summary>
    /// How long what's next can take, in seconds, for it to begin between two frames: a cut is applied whole, over
    /// thousands of placements, and one that ran into the next frame would hold it back. Short of it, it's the frame's to do.
    /// </summary>
    public double Room => applying is not null ? .0055 : selecting?.IsCompleted == true || planning?.IsCompleted == true || binding?.IsCompleted == true ? .005 : .004;

    /// <summary>Told, from any thread, when there's something more to do (<see cref="CanGoOn"/>): an asset read, a cut or a plan made.</summary>
    public Action? Progressed { get; init; }

    // What the uploads may take between frames (0 with one), and what they have since the last.
    private long spareTicks, spentTicks;

    /// <summary>What couldn't be read, and why: an asset and its message, at most 512 of them.</summary>
    public IReadOnlyList<string> Diagnostics
    {
        get
        {
            lock (gate)
                return [.. diagnostics];
        }
    }

    // A worker: reads the assets wanted while there's room for them ahead of the uploads, and (the first) the grass
    // batches wanted.
    private async Task Work(bool grass)
    {
        try
        {
            Func<WorldLodNode, CancellationToken, WorldLodNode>? grassLoader = grass ? index.CreateGrass() : null;
            while (!stop.IsCancellationRequested)
            {
                bool loaded = LoadNext();
                loaded = LoadGrassNext(grassLoader) || loaded;
                if (!loaded)
                    await workAvailable.WaitAsync(stop.Token);
            }
        }
        catch (OperationCanceledException) when (stop.IsCancellationRequested)
        {
        }
    }

    private bool LoadNext()
    {
        WorldAssetKey? next = null;
        lock (gate)
        {
            // On from where the last look ended: from the start each time, a city's few thousand were looked through for
            // each one read.
            if (prepared.Count + loading.Count < preparedLimit && preparedBytes < PreparedBytesLimit)
                while (next is null && wantedNext < wanted.Count)
                    if (wanted[wantedNext++] is var candidate && !resident.Contains(candidate) && !queued.Contains(candidate) && !failed.Contains(candidate)
                        && !deferred.Contains(candidate) && !loading.Contains(candidate))
                        next = candidate;
            if (next is { } taken)
                loading.Add(taken);
        }
        if (next is not { } key)
            return false;
        WorldAsset? asset = null;
        try
        {
            // The archives held open are the index's, for whichever streamer reads it.
            if (index.LoadsConcurrently)
                asset = index.PrepareAsset(key);
            else
                lock (index.Gate)
                    asset = index.PrepareAsset(key);
            if (asset.Bytes > LargestAsset)
                throw new InvalidDataException($"Asset exceeds the world's upload budget ({asset.Bytes:N0} bytes).");
            lock (gate)
            {
                if (outdated.Contains(key))
                    return true;
                budget.Observe(key, asset.MemoryCost);
                foreach (string message in asset.Diagnostics)
                    Note($"{key}: {message}");
                if (!wantedKeys.Contains(key))
                    return true;
                queued.Add(key);
                preparedBytes += asset.Bytes;
                prepared.Enqueue(asset);
                asset = null;
            }
            Progressed?.Invoke();
        }
        catch (Exception error) when (error is IOException or InvalidDataException or NotSupportedException or ArgumentException
            or OverflowException or IndexOutOfRangeException)
        {
            lock (gate)
                if (outdated.Contains(key))
                    return true;
            MarkFailed(key, error);
        }
        finally
        {
            asset?.Layout.Release();
            lock (gate)
            {
                loading.Remove(key);
                // From the start again, as it was passed over.
                if (outdated.Remove(key))
                    wantedNext = 0;
            }
        }
        return true;
    }

    // Expands the nearest grass batch wanted and not yet expanded.
    private bool LoadGrassNext(Func<WorldLodNode, CancellationToken, WorldLodNode>? loader)
    {
        if (loader is null)
            return false;
        WorldLodNode? source;
        lock (gate)
        {
            source = grass.Next(failedGrass);
            loadingGrass = source?.Id;
        }
        if (source is null)
            return false;
        try
        {
            WorldLodNode expanded;
            lock (index.Gate)
                expanded = loader(source, stop.Token);
            lock (gate)
                if (grass.Complete(source, expanded))
                    grassRevision++;
        }
        catch (Exception error) when (error is IOException or InvalidDataException or NotSupportedException or ArgumentException
            or OverflowException or IndexOutOfRangeException)
        {
            lock (gate)
            {
                failedGrass.Add(source.Id);
                grassRevision++;
                Note($"Grass {source.Id}: {error.Message}");
            }
        }
        finally
        {
            lock (gate)
                loadingGrass = null;
        }
        return true;
    }

    /// <summary>
    /// Before each frame, on the UI thread: the cut and what's wanted ten times a second, and one asset read up to the
    /// GPU when there's one.
    /// </summary>
    /// <param name="hours">The time of day, which time archetypes (lights on at night, say) follow.</param>
    /// <param name="spare">
    /// Between two frames, the seconds there are for uploads; 0 with a frame, which takes the time it may. What was done
    /// since the last frame is taken off that: frames far apart bring in as much as frames close together, without one
    /// of them waiting for it.
    /// </param>
    public void Update(ViewportRenderer viewport, float seconds, float hours, double spare = 0)
    {
        spareTicks = (long)(spare * System.Diagnostics.Stopwatch.Frequency);
        long began = System.Diagnostics.Stopwatch.GetTimestamp();
        ambientHours = hours;
        if (!ReferenceEquals(renderer, viewport))
        {
            // Another viewport (the native view was made again): it holds nothing yet. The game's pipelines start
            // compiling now, while the first assets are read.
            renderer = viewport;
            nearbyLights = null;
            bound = null;
            movedNodes = [];
            if (index.Module is { } game)
                viewport.PrepareWorld(game);
            selectionPending = true;
            firstSelection = true;
            discardSelection = selecting is not null;
            selectedReady = lightReady = residentRevision = signalledRevision = memoryRevision = -1;
        }
        clock += Math.Clamp(seconds, 0, 1);
        TakeLights(viewport);
        Apply(viewport);
        // The timecycle at the camera's place, every frame as the game works it out; the view takes it only where it changed.
        // A world without them (RDR2's) has GLOBAL's alone, whatever world the view showed before.
        bool placed = index.PlaceTimecycle(viewport.Camera, viewport.Aspect, viewport.Hours, place);
        if (!placed)
            place.Clear();
        place.Weather = environment.WeatherLight;
        viewport.SetTimecyclePlace(placed || place.Weather is not null ? place : null);
        // What the game draws around the world as soon as it's read; the cut's lights again once their coronas can be drawn.
        if (environment.Update(viewport, hours) && lightDisplay is var (display, eye, hour))
            BindLights(viewport, display, eye, hour, viewport.WorldReadyRevision);
        FollowMoves(viewport);
        selectionTime += seconds;
        // Ten times a second, as RedFury's session has it (and at once for a new viewport); the uploads go on every frame.
        // A selection begun in the background is taken up as soon as it's done; another begins at the next tick.
        bool tick = selectionTime >= .1f || firstSelection;
        // So is the plan, whose selection begins at once: waiting for ticks left the reading with nothing to do.
        bool selectionDue = tick || selecting?.IsCompleted == true || planning?.IsCompleted == true;
        firstSelection = false;
        if (selectionDue)
        {
            float elapsed = selectionTime;
            if (tick)
                selectionTime = 0;
            selectionTick = tick;
            UpdateSelection(viewport, elapsed, Math.Clamp((int)hours, 0, 23));
        }
        // Between frames, what has already taken the time there was leaves the uploads to the next time.
        if (spareTicks == 0 || System.Diagnostics.Stopwatch.GetTimestamp() - began < spareTicks)
            UploadPrepared(viewport);
        uploadPending = viewport.HasPendingWorldUpload;
        // To the GPU now, which has nothing else to do, and not all of it at once with the next frame.
        if (spareTicks > 0)
            viewport.FlushWorldUploads();
        // What the cut left behind long enough ago, a few a frame.
        viewport.ReleaseWorldAssets(ReleaseTicks);
        // And, once the camera rests with nothing coming in and all of them gone, the pages they left half empty are
        // emptied into the others.
        if (cameraStill && !uploadPending && prepared.IsEmpty && viewport.WorldLeftBehind == 0)
            viewport.CompactWorldBuffers(CompactBytes, CompactAssets);
        if (selectionDue)
            Status = string.Create(System.Globalization.CultureInfo.CurrentCulture,
                $"{viewport.WorldDrawnCount:N0} entities · {viewport.WorldBytes / 1048576:N0} MB streamed");
    }

    /// <summary>
    /// The objects the user placed or moved, and where each stands now: drawn with the world's cut wherever they're near
    /// enough, though the world's index has none of them, or has them elsewhere. <paramref name="hidden"/> are the
    /// index's own that aren't drawn: moved, taken away, or in a map another is shown in place of.
    /// <see cref="Carried"/> is the one being placed, drawn wherever it is. <paramref name="open"/> are the game's maps
    /// being edited, which stay whatever the hour and the weather. Told whole each time they change.
    /// </summary>
    public void SetPlaced(IReadOnlyList<ShownObject> objects, WorldLodNode? carried, IReadOnlySet<WorldEntityId>? hidden = null,
        IReadOnlyDictionary<WorldLodNode, ObjectLook>? looks = null, IReadOnlySet<uint>? open = null)
    {
        open ??= FrozenSet<uint>.Empty;
        if (!this.open.SetEquals(open))
            (this.open, closed) = (open, null);
        this.looks = looks is { Count: > 0 } ? looks : null;
        this.hidden = hidden is { Count: > 0 } ? hidden : null;
        placed = [.. objects.Select(entry => new Placed(entry.Node, Standing(entry.Node, entry.At) with { Distance = entry.Distance ?? entry.Node.Distance }))];
        Carried = carried;
        placedRevision++;
    }

    /// <summary>
    /// The files of some assets are others now (<see cref="WorldIndex.UseProject"/>): those are let go, wherever they've got
    /// to, and read again as they're wanted.
    /// </summary>
    public void Forget(ViewportRenderer? viewport, Func<WorldAssetKey, bool> changed)
    {
        lock (gate)
        {
            outdated.UnionWith(loading.Where(changed));
            foreach (WorldAssetKey key in failed.Where(changed).ToArray())
                failed.Remove(key);
            // Only this thread takes from the queue, and a reader adds to it under the lock.
            for (int left = prepared.Count; left > 0 && prepared.TryDequeue(out WorldAsset? asset); left--)
                if (changed(asset.Key))
                {
                    queued.Remove(asset.Key);
                    preparedBytes -= asset.Bytes;
                    asset.Layout.Release();
                }
                else
                {
                    prepared.Enqueue(asset);
                }
            viewport?.ForgetWorldAssets(changed);
            if (viewport is not null)
                SyncResident(viewport);
            wantedNext = 0;
            selectionPending = true;
            SignalWorker();
        }
    }

    /// <summary>Gives placements another look than the world has for them, as <see cref="SetPlaced"/> does, for the ones prepared from now.</summary>
    public void SetLooks(IReadOnlyDictionary<WorldLodNode, ObjectLook> looks) => this.looks = looks;

    private ObjectLook? LookOf(WorldLodNode node) => looks is { } own && own.TryGetValue(node, out ObjectLook look) ? look : null;

    private readonly Func<WorldLodNode, ObjectLook?> lookOf;
    private readonly Func<WorldLodNode, bool> movable;
    private readonly Func<WorldLodNode, WorldLodNode> rootOf;

    /// <summary>The object being placed.</summary>
    public WorldLodNode? Carried { get; private set; }

    // One of the user's objects: the node the renderer knows it by, and the same standing where it does now.
    private readonly record struct Placed(WorldLodNode Node, WorldLodNode Standing);

    private Placed[] placed = [];
    private IReadOnlySet<WorldEntityId>? hidden;
    // The look of placements that have another than the world has for them, as it's asked for while they're prepared.
    private volatile IReadOnlyDictionary<WorldLodNode, ObjectLook>? looks;
    private long placedRevision, selectedPlacedRevision = -1;

    private static WorldLodNode Standing(WorldLodNode node, Matrix4x4 at) =>
        node.Grass is not null || !Matrix4x4.Invert(node.Transform, out Matrix4x4 back) ? node : node with { Transform = at, Center = Vector3.Transform(Vector3.Transform(node.Center, back), at) };

    // The cut with the user's objects in it: those near enough to be seen are asked for before the world's own, and
    // drawn once they're up.
    private static WorldSelection WithPlaced(WorldSelection cut, Placed[] objects, WorldLodNode? carried, IReadOnlySet<WorldEntityId>? hidden, Vector3 eye, Func<WorldAssetKey, bool> ready,
        Func<WorldLodNode, bool> active)
    {
        if (objects.Length == 0 && carried is null && hidden is null)
            return cut;
        if (hidden is not null)
            cut = cut with
            {
                Visible = [.. cut.Visible.Where(node => !hidden.Contains(node.Id))],
                Coverage = [.. cut.Coverage.Where(node => !hidden.Contains(node.Id))],
            };
        var asked = new List<WorldAssetKey>();
        var shown = new List<WorldLodNode>();
        if (carried is not null)
            Take(carried);
        foreach (Placed one in objects)
        {
            // One that stands in for others from afar gives way to them up close.
            float distance = Vector3.Distance(eye, one.Standing.Center) - one.Standing.Radius;
            if (distance < one.Standing.Distance && (one.Standing.ExpectedChildren == 0 || distance >= one.Standing.ChildDistance) && active(one.Standing))
                Take(one.Node);
        }
        return cut with
        {
            Requested = [.. asked.Concat(cut.Requested).Distinct()],
            Visible = [.. cut.Visible, .. shown],
            Coverage = [.. cut.Coverage, .. shown],
        };
        void Take(WorldLodNode node)
        {
            asked.Add(node.Asset);
            if (ready(node.Asset))
                shown.Add(node);
        }
    }

    // What the lights are bound for: the cut with the user's objects where they stand.
    private WorldSelection Lit(WorldSelection display)
    {
        if (placed.Length == 0)
            return display;
        var standing = new Dictionary<WorldLodNode, WorldLodNode>(ReferenceEqualityComparer.Instance);
        foreach (Placed one in placed)
            standing[one.Node] = one.Standing;
        WorldLodNode[] coverage = [.. display.Coverage.Select(node => standing.GetValueOrDefault(node, node))];
        return display with { Visible = coverage, Coverage = coverage };
    }

    // A selection of the graph's cut, made in the background (Select took up to 40 ms of a frame while the camera moved):
    // from the assets ready, the costs and what failed as they were when it began, which is what it's compared with
    // when it's taken up. One at a time, as Select keeps state of its own between selections, and so does the filter.
    private readonly record struct Selection(WorldSelection Selected, bool Pressure, bool PendingSwitches, Vector3 Eye, long Revision,
        IReadOnlySet<WorldEntityId> Plan, long Ready, int Failures, int Hour, IReadOnlySet<uint>? Closed, long GrassRevision, long PlacedRevision);

    private Task<Selection>? selecting;
    private bool discardSelection, pendingSwitches, selectionTick;

    // What the selection in the background reads, each filled again only once no selection reads it.
    private WorldStreamingBudget? selectCosts;
    private readonly HashSet<WorldAssetKey> selectReady = [], selectFailed = [];

    private void StartSelection(ViewportRenderer viewport, WorldLodGraph graph, Vector3 eye, int hour, long ready)
    {
        HashSet<WorldAssetKey> readyKeys = selectReady, unavailable = selectFailed;
        viewport.CopyWorldReady(readyKeys);
        unavailable.Clear();
        unavailable.UnionWith(failed);
        WorldStreamingBudget costs = selectCosts = budget.Snapshot(selectCosts);
        IReadOnlyList<WorldAssetKey> shown = selected.Requested;
        IReadOnlySet<WorldEntityId> chosen = plan;
        long revision = budget.Revision, grass = grassRevision;
        int failures = failed.Count;
        float aspect = viewport.Aspect, tanHalf = viewport.Camera.TanHalf;
        Vector3 forward = viewport.Camera.Forward;
        WorldTimeFilter filter = timeFilter;
        Placed[] own = placed;
        WorldLodNode? carried = Carried;
        IReadOnlySet<WorldEntityId>? left = hidden;
        IReadOnlySet<uint>? shut = closed;
        long ownRevision = placedRevision;
        selecting = Told(Task.Run(() =>
        {
            // The whole cut near the camera stays, not only what's in view.
            costs.Pin(shown.Where(readyKeys.Contains));
            bool pressure = false;
            bool Admit(WorldRefinement group)
            {
                for (int i = 0; i < group.Required.Count; i++)
                    if (unavailable.Contains(group.Required[i]))
                        return false;
                bool allowed = costs.Allows(group);
                pressure |= !allowed;
                return allowed;
            }
            // Time archetypes out of their hours are left out; those that mustn't switch in view wait until they're out of it.
            filter.Hour = hour;
            filter.Closed = shut;
            filter.InView = (center, radius) => new CameraFrustum(eye, forward, tanHalf, aspect).IsVisible(center, radius);
            filter.BeginSelection();
            WorldSelection result = graph.Select(eye, readyKeys.Contains, null, Admit, unavailable.Contains, chosen, MaxRefinementGroups, filter.IsActive);
            result = WithPlaced(result, own, carried, left, eye, readyKeys.Contains, filter.IsActive);
            return new Selection(result, pressure, filter.HasPendingSwitches, eye, revision, chosen, ready, failures, hour, shut, grass, ownRevision);
        }));
    }

    // Work in the background whose end is told: once it reads as ended, or what's told would find nothing to take up.
    private Task<T> Told<T>(Task<T> work)
    {
        if (Progressed is { } tell)
            work.ContinueWith(_ => tell(), CancellationToken.None, TaskContinuationOptions.None, TaskScheduler.Default);
        return work;
    }

    private void UpdateSelection(ViewportRenderer viewport, float elapsed, int hour)
    {
        WorldLodGraph graph = index.Lod;
        Vector3 eye = viewport.Camera.Eye;
        bool selectionChanged, planned;
        // The maps the game has only at some hours or in some weathers, and the ones left out until they're asked for.
        if (closed is null || closedFor != (hour, Weather, index.ShownMaps))
        {
            closedFor = (hour, Weather, index.ShownMaps);
            closed = index.ClosedMaps(hour, Weather);
            if (closed.Overlaps(open))
                closed = closed.Except(open).ToFrozenSet();
        }
        lock (gate)
        {
            // Only when an asset's cost changed: an upload, or its placements' storage growing.
            if (memoryRevision != viewport.WorldMemoryRevision)
            {
                memoryRevision = viewport.WorldMemoryRevision;
                viewport.ObserveWorldMemory(observe);
            }
            planned = planning?.IsCompleted == true;
            if (planned)
            {
                WorldPlan done = planning!.GetAwaiter().GetResult();
                (plan, planPressure, ahead) = (done.Refinements, done.Pressure, done.Assets);
                planning = null;
            }
            bool planBegun = selectionTick && planning is null
                && (plannedPosition != eye || plannedRevision != budget.Revision || plannedFailures != failed.Count || plannedHour != hour
                    || !ReferenceEquals(plannedClosed, closed));
            if (planBegun)
            {
                // No plan is running, so none reads the copy made for the last one: it's filled again.
                WorldStreamingBudget costs = planCosts = budget.Snapshot(planCosts);
                HashSet<WorldAssetKey> unavailable = [.. failed];
                plannedPosition = eye;
                plannedRevision = budget.Revision;
                plannedFailures = failed.Count;
                plannedHour = hour;
                IReadOnlySet<uint>? shut = plannedClosed = closed;
                // The plan reads the graph's metadata alone; only Select changes its state.
                planning = Told(Task.Run(() => costs.Plan(graph, eye, unavailable.Contains, hour, shut)));
            }
            long ready = viewport.WorldReadyRevision;
            // The selection made in the background, taken up: what follows works with it from now. One begun for another
            // viewport is let go, as nothing it was made from holds any more.
            selectionChanged = false;
            if (selecting?.IsCompleted == true)
            {
                Selection done = selecting.GetAwaiter().GetResult();
                selecting = null;
                if (discardSelection)
                    discardSelection = false;
                else
                {
                    IReadOnlyList<WorldAssetKey> previousRequests = selected.Requested;
                    selected = done.Selected;
                    admissionPressure = done.Pressure;
                    pendingSwitches = done.PendingSwitches;
                    // A replaced parent can free room even when nothing uploaded changed.
                    selectionPending = !previousRequests.SequenceEqual(selected.Requested);
                    selectedPosition = done.Eye;
                    selectedRevision = done.Revision;
                    selectedPlan = done.Plan;
                    selectedReady = done.Ready;
                    selectedFailures = done.Failures;
                    selectedHour = done.Hour;
                    selectedClosed = done.Closed;
                    selectedGrassRevision = done.GrassRevision;
                    selectedPlacedRevision = done.PlacedRevision;
                    selectionChanged = true;
                }
            }
            bool due = selectionPending || selectedPosition != eye || selectedRevision != budget.Revision
                || !ReferenceEquals(selectedPlan, plan) || selectedFailures != failed.Count || selectedReady != ready
                || selectedHour != hour || !ReferenceEquals(selectedClosed, closed) || pendingSwitches || selectedGrassRevision != grassRevision || selectedPlacedRevision != placedRevision;
            // Not beside the plan begun for the same place, which it waits for.
            if (due && selecting is null && (planned || selectionTick && !planBegun))
                StartSelection(viewport, graph, eye, hour, ready);
        }
        if (selectionChanged)
        {
            // The grass batches nearest the camera, expanded, in their descriptors' place; the others wait.
            WorldSelection display;
            lock (gate)
            {
                var coverage = grass.Update(selected.Coverage, eye, MaximumGrassInstances, out int instances);
                GrassInstances = instances;
                display = selected with { Visible = coverage, Coverage = coverage };
            }
            // Applied on the next frame, so this one carries the selection and the next the coverage's new storage.
            applying = (display, eye, hour);
        }
        // What's wanted is asked for now; what hasn't been in a while is lined up to go, a few a frame.
        lock (gate)
            if (selectionChanged || planned)
            {
                requestedKeys.Clear();
                requestedKeys.UnionWith(selected.Requested);
                wantedKeys.Clear();
                wantedKeys.UnionWith(requestedKeys);
                wanted.Clear();
                wanted.AddRange(selected.Requested);
                foreach (WorldAssetKey key in ahead)
                    if (wantedKeys.Add(key))
                        wanted.Add(key);
            }
        viewport.KeepWorldAssets(wanted, clock);
        viewport.QueueWorldReleases(clock - ReleaseAfter);
        lock (gate)
        {
            deferred.Update(wanted, wanted.Where(viewport.IsWorldReady), budget.Limit);
            wantedNext = 0;
            bool changed = selectionChanged || planned || signalledRevision != viewport.WorldResidentRevision;
            signalledRevision = viewport.WorldResidentRevision;
            SyncResident(viewport);
            if (changed || admissionPressure || planPressure || grass.Next(failedGrass) is not null)
                SignalWorker();
        }
    }

    // Under the lock: what the viewport holds, for the workers, copied only when it changed.
    private void SyncResident(ViewportRenderer viewport)
    {
        viewport.DropOutdatedWorldAssets(failed);
        if (residentRevision == viewport.WorldResidentRevision)
            return;
        residentRevision = viewport.WorldResidentRevision;
        viewport.CopyWorldResident(resident);
    }

    // The selection made last frame, applied: the renderer's coverage, and the lights bound again when the cut or its
    // uploads changed, the hour did, or the camera moved and some were left out.
    private void Apply(ViewportRenderer viewport)
    {
        if (applying is not var (display, eye, hour))
            return;
        applying = null;
        viewport.WorldAmbient = ambient;
        viewport.WorldAmbientScale = ambientScale;
        viewport.WorldLook = lookOf;
        viewport.WorldMovable = movable;
        viewport.WorldRoot = rootOf;
        viewport.SetWorldSelection(display);
        if (environment.LightsNear(eye) is { } nearby)
        {
            if (!ReferenceEquals(nearbyLights, nearby))
            {
                viewport.SetLocalLights(nearby);
                nearbyLights = nearby;
                LightCount = nearby.Count;
            }
            return;
        }
        // The lights again when the cut or its uploads changed, the hour did, or the camera moved and some were left out.
        long ready = viewport.WorldReadyRevision;
        lightDisplay = (display, eye, hour);
        if (!lightCoverage.SequenceEqual(display.Coverage, ReferenceEqualityComparer.Instance) || lightReady != ready
            || lightsTruncated && lightEye != eye || lightHour != hour || lightPlacedRevision != placedRevision)
            BindLights(viewport, display, eye, hour, ready);
    }

    // The cut last applied, which the lights are bound for.
    private (WorldSelection Display, Vector3 Eye, int Hour)? lightDisplay;

    // The cut's lights, bound in the background (up to 30 ms of a frame, over a few thousand placements): from each
    // uploaded asset's bones as they are when it begins, which don't change once it's uploaded. One at a time; one asked
    // for meanwhile begins once it's done, the latest only.
    private Task<(WorldLightBinding Lighting, bool Coronas)>? binding;
    private (WorldLodNode[] Moved, int Hour) bindingMoved;
    private (WorldSelection Display, Vector3 Eye, int Hour)? bindNext;

    private readonly Dictionary<WorldAssetKey, WorldLightBones> bindingBones = [];

    private void BindLights(ViewportRenderer viewport, WorldSelection display, Vector3 eye, int hour, long ready)
    {
        // Asked for: not asked again for the same.
        lightEye = eye;
        lightHour = hour;
        lightCoverage = display.Coverage;
        lightReady = ready;
        lightPlacedRevision = placedRevision;
        if (binding is not null)
        {
            bindNext = (display, eye, hour);
            return;
        }
        // Those moved are left to FollowMoves, which has their lights with them on every frame they move.
        WorldLodNode[] moved = [.. display.Coverage.Where(node => viewport.WorldMovedNode(node) is not null)];
        if (moved.Length > 0)
        {
            var apart = new HashSet<WorldLodNode>(moved, ReferenceEqualityComparer.Instance);
            display = display with { Coverage = [.. display.Coverage.Where(node => !apart.Contains(node))] };
        }
        bindingMoved = (moved, hour);
        boundMovesRevision = viewport.WorldMovesRevision;
        display = Lit(display);
        // No binding is running, so none reads the last one's.
        Dictionary<WorldAssetKey, WorldLightBones> bones = bindingBones;
        bones.Clear();
        foreach (WorldLodNode node in display.Coverage)
            if (!bones.ContainsKey(node.Asset) && viewport.WorldAssetLightBones(node.Asset) is { } own)
                bones.Add(node.Asset, own);
        bool withCoronas = environment.DrawsCoronas;
        // Whether a placement is in an interior: where a light with the game's rules lights (DrawableLightRules), and its corona.
        Func<WorldLodNode, bool> interior = index.IsInInterior;
        binding = Task.Run(() => (WorldLightBinding.Resolve(display, key => bones.GetValueOrDefault(key), eye, hour: hour, interior: interior,
            coronas: withCoronas), withCoronas));
    }

    // The lights bound in the background, once they are, given to the view; then the next asked for meanwhile.
    private void TakeLights(ViewportRenderer viewport)
    {
        if (binding?.IsCompleted != true)
            return;
        (WorldLightBinding lighting, bool withCoronas) = binding.GetAwaiter().GetResult();
        binding = null;
        bound = (lighting, withCoronas);
        (movedNodes, movedHour) = bindingMoved;
        ShowLights(viewport);
        lightsTruncated = lighting.IsTruncated;
        lock (gate)
            foreach (string message in lighting.Diagnostics)
                Note(message);
        if (bindNext is var (display, eye, hour))
        {
            bindNext = null;
            BindLights(viewport, display, eye, hour, lightReady);
        }
    }

    // The lights bound in the background last, of all that hasn't moved; and what has, whose lights are bound here.
    private (WorldLightBinding Lighting, bool Coronas)? bound;
    private WorldLodNode[] movedNodes = [];
    private int movedHour;
    private long shownMovesRevision = -1, boundMovesRevision = -1;

    // What's moved since the last frame has its lights with it at once: bound in the background with the rest of the
    // world's, they trailed what's dragged. What moved for the first time is in the rest until that's bound again.
    private void FollowMoves(ViewportRenderer viewport)
    {
        long revision = viewport.WorldMovesRevision;
        if (bound is null || shownMovesRevision == revision)
            return;
        ShowLights(viewport);
        if (boundMovesRevision == revision || lightDisplay is not var (display, eye, hour))
            return;
        boundMovesRevision = revision;
        // The last bound, or being bound, may have left out all that has moved.
        var apart = new HashSet<WorldLodNode>(binding is null ? movedNodes : bindingMoved.Moved, ReferenceEqualityComparer.Instance);
        if (display.Coverage.Any(node => !apart.Contains(node) && viewport.WorldMovedNode(node) is not null))
            BindLights(viewport, display, eye, hour, lightReady);
    }

    // The rest of the world's lights, and those of what's moved from where it stands now.
    private void ShowLights(ViewportRenderer viewport)
    {
        if (bound is not var (rest, coronas))
            return;
        shownMovesRevision = viewport.WorldMovesRevision;
        WorldLightBinding all = rest;
        if (movedNodes.Length > 0)
        {
            WorldLightBinding Bind(WorldLodNode[] nodes) => WorldLightBinding.Resolve(new WorldSelection([], []) { Coverage = nodes }, viewport.WorldAssetLightBones,
                viewport.Camera.Eye, hour: movedHour, interior: index.IsInInterior, coronas: coronas);
            WorldLightBinding moved = Bind([.. movedNodes.Select(node => viewport.WorldMovedNode(node) ?? node)]);
            all = rest.With(moved, from: Bind([.. movedNodes.Where(node => !node.Placed)]));
        }
        viewport.SetLocalLights(all.Lights);
        if (coronas)
            environment.LightsBound(all);
        LightCount = all.Lights.Count;
    }

    // The asset on its way up a frame's step further (let go when it's no longer wanted); then, while the frame's upload
    // time lasts, the next ones read that are still wanted, one after another: most are small enough for several a frame,
    // and one a frame kept a city's few thousand waiting most of a minute at 60 frames a second. What's resident is told
    // to the workers once, after.
    private void UploadPrepared(ViewportRenderer viewport)
    {
        long uploadTicks = spareTicks;
        // The camera moves from a frame to the next, not between them.
        if (uploadTicks == 0)
        {
            Vector3 eye = viewport.Camera.Eye;
            cameraStill = eye == uploadEye;
            uploadEye = eye;
            uploadTicks = (!cameraStill ? MovingUploadTicks : prepared.Count >= ManyPrepared ? BehindUploadTicks : FrameUploadTicks) - spentTicks;
            spentTicks = 0;
        }
        if (viewport.WorldUploadKey is { } uploading && !wantedKeys.Contains(uploading))
        {
            viewport.CancelWorldUpload();
            lock (gate)
                SyncResident(viewport);
        }
        if (uploadTicks <= 0)
            return;
        long began = System.Diagnostics.Stopwatch.GetTimestamp(), until = began + uploadTicks;
        try
        {
            UploadUntil(viewport, uploadTicks, until);
        }
        finally
        {
            if (spareTicks > 0)
                spentTicks += System.Diagnostics.Stopwatch.GetTimestamp() - began;
        }
    }

    // The one on its way up, and the next ones read, until then.
    private void UploadUntil(ViewportRenderer viewport, long uploadTicks, long until)
    {
        if (viewport.HasPendingWorldUpload && !Step(viewport, uploadTicks))
            return;
        List<WorldAsset>? taken = null;
        while (System.Diagnostics.Stopwatch.GetTimestamp() < until && prepared.TryDequeue(out WorldAsset? asset))
        {
            (taken ??= []).Add(asset);
            try
            {
                // Nothing wanted is evicted for what the plan will ask for; for what the cut asks for now, the rest may go.
                if (wantedKeys.Contains(asset.Key) && !viewport.AddWorldAsset(asset, requestedKeys.Contains(asset.Key) ? requestedKeys : wantedKeys, budget.Limit))
                    lock (gate)
                        deferred.Add(asset.Key);
            }
            catch (Exception error) when (error is NotSupportedException or InvalidDataException or ArgumentException or HikariHopper.Gpu.GpuException)
            {
                MarkFailed(asset.Key, error);
            }
            finally
            {
                // Even an accepted key can be a duplicate of one already up.
                if (!viewport.Uploading(asset))
                    asset.Layout.Release();
            }
            if (viewport.HasPendingWorldUpload && !Step(viewport, uploadTicks))
                break;
        }
        if (taken is null)
            return;
        lock (gate)
        {
            // What's uploaded is told before its place in the queue is let go, so a worker doesn't read it again.
            SyncResident(viewport);
            foreach (WorldAsset asset in taken)
            {
                queued.Remove(asset.Key);
                preparedBytes -= asset.Bytes;
            }
            SignalWorker();
        }
    }

    // A frame's step of the asset on its way up; whether it's done (up, or let go).
    private bool Step(ViewportRenderer viewport, long uploadTicks)
    {
        WorldAssetKey key = viewport.WorldUploadKey!.Value;
        try
        {
            viewport.ProcessWorldUploads(uploadTicks);
        }
        catch (Exception error) when (error is NotSupportedException or InvalidDataException or ArgumentException or HikariHopper.Gpu.GpuException)
        {
            MarkFailed(key, error);
            lock (gate)
            {
                SyncResident(viewport);
                SignalWorker();
            }
        }
        return !viewport.HasPendingWorldUpload;
    }

    // Under the lock: the workers look again. Signals coalesce, one per worker, and each checks after every wake.
    private void SignalWorker()
    {
        if (!closing && workAvailable.CurrentCount < workers.Length)
            workAvailable.Release(workers.Length - workAvailable.CurrentCount);
    }

    private void MarkFailed(WorldAssetKey key, Exception error)
    {
        Logger.Warning(error, "Couldn't load {Asset} into the world", key);
        lock (gate)
        {
            failed.Add(key);
            budget.Forget(key);
            Note($"{key}: {error.Message}");
        }
    }

    private void Note(string message)
    {
        if (diagnostics.Count < 512)
            diagnostics.Add(message);
    }

    /// <summary>Stops the workers, without waiting for the assets they're reading; what's uploaded stays with the viewport.</summary>
    public void Dispose()
    {
        lock (gate)
            closing = true;
        stop.Cancel();
        _ = Task.WhenAll([.. workers, environment.Read]).ContinueWith(_ =>
        {
            while (prepared.TryDequeue(out WorldAsset? asset))
                asset.Layout.Release();
            workAvailable.Dispose();
            stop.Dispose();
            if (held)
                index.Release();
        }, TaskScheduler.Default);
    }
}
