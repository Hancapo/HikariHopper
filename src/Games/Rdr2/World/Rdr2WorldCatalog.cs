using System.Numerics;
using CommonFury;
using HikariHopper.Games.Rdr2.Rendering;
using HikariHopper.Rendering.World;
using RedFury.Extensions;
using RedFury.Meta;
using RedFury.Rpf;
using RedFury.Textures;
using RedFury.World;
using TransformMath = CommonFury.Numerics.TransformMath;
using VectorMath = CommonFury.Numerics.VectorMath;

namespace HikariHopper.Games.Rdr2.World;

/// <summary>Compact static-world placement metadata, without decoded geometry or archive handles.</summary>
internal sealed partial class Rdr2WorldCatalog
{
    public WorldLodGraph Lod { get; }
    public Vector3 StartPosition { get; }
    public IReadOnlyList<string> Diagnostics { get; }
    /// <summary>Excludes manually streamed maps.</summary>
    public int MapCount { get; }
    /// <summary>What's in the interiors: where each placement is among its interior's objects.</summary>
    public IReadOnlyDictionary<WorldEntityId, int> Interiors { get; }
    /// <summary>The interiors placed, with their rooms.</summary>
    public IReadOnlyList<Rdr2PlacedInterior> Rooms { get; }
    /// <summary>The models of the objects the game animates by itself.</summary>
    public IReadOnlyDictionary<WorldAssetKey, WorldMovingObject> Moving { get; }
    private Rdr2WorldCatalog(WorldLodNode[] nodes, Dictionary<WorldEntityId, int> interiors, Rdr2PlacedInterior[] rooms, Dictionary<WorldAssetKey, WorldMovingObject> moving, Vector3 start, int maps, List<string> diagnostics)
    { Lod = new(nodes); Interiors = interiors; Rooms = rooms; Moving = moving; StartPosition = start; MapCount = maps; diagnostics.AddRange(Lod.Diagnostics); Diagnostics = diagnostics.AsReadOnly(); }
    private sealed record Archetype(WorldAssetKey Asset, Vector3 Center, float Radius, float Distance, ulong Flags, WorldLightSet Lights, uint TimeFlags, WorldMovingObject? Moves);
    // An object of a map or an interior, as they place it.
    private readonly record struct PlacedObject(uint Archetype, Vector3 Position, Vector4 Rotation, float ScaleXY, float ScaleZ, float Distance, uint Flags, uint Tint, WorldLightSet Lights)
    {
        public PlacedObject(WorldReader reader, MetaObject v) : this(v.ReadUInt32(0xA023A02C), v.ReadVector3(0x01166164), v.ReadVector4(0x77DD4010),
            v.ReadSingle(0x9CA32637), v.ReadSingle(0x10FB7C42), v.ReadSingle(0xBF74DFA7), v.ReadUInt32(0x67D26872), v.ReadUInt32(0x3C852527), ReadLights(reader, v)) { }
        /// <summary>Its node, which has a parent and children only as the caller gives it; null where it can't be placed.</summary>
        public WorldLodNode? Node(WorldEntityId id, WorldEntityId? parent, Archetype type, Matrix4x4 within)
        {
            var transform = WorldPlacement.ComposeTransform(Position, Rotation, ScaleXY, ScaleZ) * within;
            var center = Vector3.Transform(type.Center, transform); float radius = type.Radius * Math.Max(Math.Abs(ScaleXY), Math.Abs(ScaleZ));
            float distance = Distance <= 0 ? type.Distance : Distance;
            if (!float.IsFinite(distance) || distance <= 0 || !float.IsFinite(center.LengthSquared()) || !float.IsFinite(radius) || radius < 0) return null;
            return new(id, parent, type.Asset, transform, center, radius, Math.Min(distance, 30000), 0, 0)
            { EntityFlags = Flags, TintValue = Tint, ArchetypeFlags = type.Flags, TimeFlags = type.TimeFlags, ArchetypeLights = type.Lights, EntityLights = Lights };
        }
    }
    /// <summary>An interior's rooms but the first, which is the outside: each round its objects and its openings.</summary>
    private static Rdr2Room[] ReadRooms(WorldReader reader, MetaObject interior, PlacedObject[] objects)
    {
        var portals = reader.Structures(interior, 0x89F7E992, 0x995072CA);
        var rooms = new List<Rdr2Room>();
        foreach (var (room, number) in reader.Structures(interior, 0xCD20D7A8, 0x0B1811F1).Select((room, number) => (room, (uint)number)).Skip(1))
        {
            Vector3[] points = [.. reader.Meta.ReadUInt32Array(reader.Array(room, 0x8E05312C)).Where(at => at < objects.Length).Select(at => objects[at].Position),
                .. portals.Where(portal => portal.ReadUInt32(0xF470D2FD) == number || portal.ReadUInt32(0x9B649621) == number)
                    .SelectMany(portal => reader.Meta.ReadVector3Array(reader.Array(portal, 0x4F42AEB3)))];
            if (points.Length > 0)
                rooms.Add(new(points.Aggregate(Vector3.Min), points.Aggregate(Vector3.Max), room.ReadUInt32(0xA261E0A9), room.ReadUInt32(0xC208509C)));
        }
        return [.. rooms];
    }
    private static readonly uint NoPlant = RedFury.Hashing.Jenkins.Hash("dummy_gfx_test");

    private static WorldLightSet ReadLights(WorldReader reader, MetaObject owner)
    {
        List<WorldLightDefinition>? primary = null, secondary = null;
        foreach (var value in reader.Objects(owner, 0xF17E7F28, optional: true))
        {
            if (value.Schema.NameHash != 0x27922C43) continue;
            var extension = new LightEffectExtension(reader, value);
            var offset = extension.OffsetPosition.GetValueOrDefault();
            foreach (var light in extension.Instances) (primary ??= []).Add(LightDefinition(light, offset));
            foreach (var light in extension.SecondaryInstances) (secondary ??= []).Add(LightDefinition(light, offset));
        }
        return primary is null && secondary is null ? WorldLightSet.Empty : new(primary?.ToArray() ?? [], secondary?.ToArray() ?? []);
    }
    /// <summary>Runs on the caller's thread and excludes manually streamed maps (flag 1); archive overlay order comes from the texture catalog.</summary>
    public static Rdr2WorldCatalog Load(RpfTextureCatalog assets, Rdr2Crypto? crypto, Action<string>? progress = null, CancellationToken cancellation = default,
        Action<Rdr2WorldCatalog>? publish = null, Action? interleave = null)
    {
        assets.Scan(cancellation);
        return LoadMetadata(assets.Assets(74), assets.Assets(73), assets.Diagnostics.ToArray(), crypto, progress, cancellation, publish, interleave);
    }
    /// <summary>Uses location snapshots, so it does not share a mutable texture catalog with the streaming worker.</summary>
    public static Rdr2WorldCatalog LoadMetadata(IReadOnlyList<TextureAssetLocation> types, IReadOnlyList<TextureAssetLocation> maps,
        IReadOnlyList<string> sourceDiagnostics, Rdr2Crypto? crypto, Action<string>? progress = null, CancellationToken cancellation = default,
        Action<Rdr2WorldCatalog>? publish = null, Action? interleave = null)
    {
        // The interiors' archetypes: the objects in each, without the sets of them that only the game's scripts turn on.
        var interiorObjects = new Dictionary<uint, (PlacedObject[] Objects, Rdr2Room[] Rooms)>();
        // What each map has in interiors, and how many more children that gives the models they're the detail of.
        var inside = new Dictionary<uint, Dictionary<WorldEntityId, int>>(); var adopted = new Dictionary<uint, Dictionary<WorldEntityId, int>>();
        var rooms = new Dictionary<uint, List<Rdr2PlacedInterior>>();
        var archetypes = new Dictionary<uint, Archetype>(); var diagnostics = new List<string>(sourceDiagnostics);
        using var files = new MapFiles(crypto, cancellation);
        var loadedTypes = new HashSet<TextureAssetLocation>();
        var typeRanks = types.Select((t, i) => (t, i)).ToDictionary(p => p.t, p => p.i);
        var archetypeRanks = new Dictionary<uint, int>(); var uses = new Dictionary<uint, HashSet<uint>>();
        var byHash = maps.ToDictionary(m => m.NameHash);
        static string Container(TextureAssetLocation l) => l.RootPath + "[" + string.Join(',', l.Indices.Take(l.Indices.Count - 1));
        var localTypes = types.GroupBy(Container).ToDictionary(g => g.Key, g => g.ToArray());
        var mapNodes = new Dictionary<uint, WorldLodNode[]>(); var processed = new HashSet<uint>(); var pending = new HashSet<uint>();
        var incomplete = new Dictionary<uint, int>(); int excluded = 0;
        // Guarma's world horizon (gua_out_*) is distant terrain shown only while the player is in Guarma; on the mainland it
        // lies over New Austin and the south. The game switches horizons by state, not by map flags; child maps follow.
        var guarmaHorizon = new HashSet<uint>();
        var omitted = new Dictionary<uint, (int Props, int Grass, int Interiors, int Containers, int PropInstances)>();
        Vector3 start = default; float best = float.MaxValue;
        void Type(TextureAssetLocation location)
        {
            cancellation.ThrowIfCancellationRequested();
            if (!loadedTypes.Add(location)) return;
            try
            {
                {
                    var meta = files.Read(location).Meta; var reader = new WorldReader(meta, null);
                    foreach (var v in reader.Objects(meta.Root, 0x018A3B1B))
                    {
                        uint name = v.ReadUInt32(0xE6E17F14), hash = v.ReadUInt32(0x9A77C7C5), kind = v.ReadUInt32(0x069004B2);
                        byte ext = kind switch { 1 => 3, 2 => 2, 3 => 4, _ => 0 };
                        bool interior = v.Schema.NameHash == 0x10506455;
                        if (ext == 0 && !interior) continue;
                        uint dictionary = v.ReadUInt32(0xFC1FB6FB);
                        if (archetypeRanks.TryGetValue(name, out int rank) && rank > typeRanks[location]) continue;
                        if (uses.TryGetValue(name, out var dependents)) pending.UnionWith(dependents);
                        archetypeRanks[name] = typeRanks[location];
                        if (interior)
                        {
                            PlacedObject[] held = [.. reader.Objects(v, 0xCCAB9307).Select(value => new PlacedObject(reader, value))];
                            interiorObjects[name] = (held, ReadRooms(reader, v, held));
                            continue;
                        }
                        ulong flags = v.ReadUInt64(0xC067A638);
                        archetypes[name] = new(new(ext == 4 && dictionary != 0 ? dictionary : hash, ext, ext == 4 ? hash : 0, v.ReadUInt32(0x75D215A1)),
                            v.ReadVector3(0xD61872FF), v.ReadSingle(0x82E8C5DE), v.ReadSingle(0xBF74DFA7), flags, ReadLights(reader, v),
                            v.Schema.NameHash == 0x76B0C56C ? v.ReadUInt32(0x8609D52C) : RedFury.Ytyp.TimeArchetype.AllHours,
                            WorldMovingObject.Of(name, v.Schema.Find(0x19471791) is null ? 0 : v.ReadUInt32(0x19471791), flags));
                    }
                }
            }
            catch (Exception e) when (e is IOException or InvalidDataException or ArgumentException or NotSupportedException)
            { diagnostics.Add($"YTYP {location}: {e.Message}"); }
        }
        void Map(TextureAssetLocation location, int depth = 0)
        {
            cancellation.ThrowIfCancellationRequested();
            if (depth > 64 || !processed.Add(location.NameHash)) return;
            if (localTypes.TryGetValue(Container(location), out var nearby)) foreach (var type in nearby) Type(type);
            var nodes = new List<WorldLodNode>(); int unsupported = 0;
            try
            {
                {
                    var (meta, entryName) = files.Read(location); var root = meta.Root;
                    uint name = root.ReadUInt32(0xE6E17F14), parent = root.ReadUInt32(0xA99C4651);
                    if (name != entryName) throw new InvalidDataException("Map identity mismatch.");
                    if ((root.ReadUInt32(0x67D26872) & 1) != 0) { excluded++; return; }
                    if (parent != 0 && byHash.TryGetValue(parent, out var parentMap)) Map(parentMap, depth + 1);
                    if (guarmaHorizon.Contains(parent) || root.Schema.Find(0xE433D77D) is not null
                        && new WorldReader(meta, null).String(meta.ReadEmbedded(root, 0xE433D77D), 0xE6E17F14).StartsWith("gua_out_", StringComparison.OrdinalIgnoreCase))
                    { guarmaHorizon.Add(name); return; }
                    var reader = new WorldReader(meta, null); int index = 0;
                    int props = 0, grass = 0, interiors = 0;
                    RedFury.Ymap.PropInstanceBatch[] propBatches = [];
                    MetaObject[] grassBatches = [];
                    if (root.Schema.Find(0x9920DC29) is not null)
                    {
                        var instances = meta.ReadEmbedded(root, 0x9920DC29);
                        propBatches = reader.Structures(instances, 0xD3AF3360, 0xBA049770, optional: true).Select(v => new RedFury.Ymap.PropInstanceBatch(reader, v)).ToArray();
                        props = propBatches.Length;
                        grassBatches = reader.Structures(instances, 0x0F3773DD, 0x7C475B5D, optional: true); grass = grassBatches.Length;
                    }
                    var placedInteriors = new List<(uint Archetype, Matrix4x4 Transform, float Distance, WorldEntityId? Parent)>();
                    foreach (var v in reader.Objects(root, 0xCCAB9307))
                    {
                        int entityIndex = index++;
                        uint archetypeHash = v.ReadUInt32(0xA023A02C);
                        if (!uses.TryGetValue(archetypeHash, out var dependents)) uses.Add(archetypeHash, dependents = []);
                        dependents.Add(name);
                        if (v.Schema.NameHash == 0x09CC28BE)
                        {
                            placedInteriors.Add((archetypeHash, WorldPlacement.ComposeMloTransform(v.ReadVector3(0x01166164), v.ReadVector4(0x77DD4010)),
                                v.ReadSingle(0xBF74DFA7), WorldLodGraph.ParentReference(name, parent, v.ReadInt32(0xD89231BD), v.ReadUInt32(0x67D26872))));
                            continue;
                        }
                        if (!archetypes.TryGetValue(archetypeHash, out var type)) { unsupported++; pending.Add(name); continue; }
                        var value = new PlacedObject(reader, v);
                        WorldEntityId? parentId = WorldLodGraph.ParentReference(name, parent, v.ReadInt32(0xD89231BD), value.Flags);
                        if (value.Node(new(name, entityIndex), parentId, type, Matrix4x4.Identity) is not { } node) { unsupported++; continue; }
                        float childDistance = v.ReadSingle(0xCA974BCD);
                        if (!float.IsFinite(childDistance)) childDistance = 0;
                        nodes.Add(node with { ChildDistance = childDistance, ExpectedChildren = checked((int)v.ReadUInt32(0xA687AC89)) });
                        var pos = value.Position; float radius = node.Radius;
                        // Prefer a populated HD placement near the origin, never a whole-world SLOD center.
                        if (v.ReadUInt32(0x6C8F1715) == 0 && pos.Z > 0 && pos.Z < 1000 && radius > 2 && radius < 300 && pos.LengthSquared() < best)
                        { best = pos.LengthSquared(); start = node.Center + new Vector3(-radius - 30, 0, radius + 25); }
                    }
                    int propInstances = 0;
                    foreach (var batch in propBatches)
                    {
                        int batchIndex = index++;
                        if (!uses.TryGetValue(batch.ArchetypeNameHash, out var dependents)) uses.Add(batch.ArchetypeNameHash, dependents = []);
                        dependents.Add(name);
                        if (!archetypes.TryGetValue(batch.ArchetypeNameHash, out var type))
                        { unsupported += batch.Instances.Count; pending.Add(name); continue; }
                        float distance = batch.LodDistance > 0 ? batch.LodDistance : type.Distance;
                        var placements = new List<WorldInstance>();
                        Vector3 minimum = new(float.PositiveInfinity), maximum = new(float.NegativeInfinity);
                        foreach (var instance in batch.Instances)
                        {
                            var transform = instance.Transform;
                            if (!VectorMath.IsFinite(transform)) { unsupported++; continue; }
                            var center = Vector3.Transform(type.Center, transform);
                            float radius = type.Radius * TransformMath.RadiusScale(transform);
                            if (!float.IsFinite(distance) || distance <= 0 || !float.IsFinite(center.LengthSquared()) || !float.IsFinite(radius) || radius <= 0 || !Matrix4x4.Invert(transform, out _))
                            { unsupported++; continue; }
                            placements.Add(new(instance.TransformRows, center, radius));
                            minimum = Vector3.Min(minimum, center - new Vector3(radius)); maximum = Vector3.Max(maximum, center + new Vector3(radius));
                            propInstances++;
                        }
                        // A batch is one spatial/request node, not millions of duplicated LOD nodes.
                        // Its inherited zero TRS and parent index are not regular entity placement.
                        if (placements.Count > 0) nodes.Add(new(new(name, batchIndex), null, type.Asset, Matrix4x4.Identity,
                            (minimum + maximum) * .5f, (maximum - minimum).Length() * .5f, Math.Min(distance, 30000), 0, 0)
                            { Instances = placements.AsReadOnly(), EntityFlags = batch.Flags, ArchetypeFlags = type.Flags, TimeFlags = type.TimeFlags, ArchetypeLights = type.Lights });
                    }
                    for (int g = 0; g < grassBatches.Length; g++)
                    {
                        var batch = grassBatches[g]; int batchIndex = index++;
                        uint hash = batch.ReadUInt32(0xA023A02C);
                        if (!uses.TryGetValue(hash, out var dependents)) uses.Add(hash, dependents = []);
                        dependents.Add(name);
                        int count = batch.ReadArray(0x1C080BB9).Count;
                        // Nor batches of what stands in for no plant, tens of thousands at a time: nothing of it's drawn, and they'd take
                        // the place of those that are.
                        if (count == 0 || hash == NoPlant) continue;
                        if (!archetypes.TryGetValue(hash, out var type)) { unsupported++; pending.Add(name); continue; }
                        var bounds = new RedFury.Ymap.InstanceBounds(reader, meta.ReadEmbedded(batch, 0x6ECEBA6E));
                        var range = batch.ReadVector3(0xA0664EE6);
                        float distance = batch.ReadSingle(0xBF74DFA7); if (distance <= 0) distance = type.Distance;
                        // A bounded near-field tier: never request kilometres of grass with terrain/SLOD.
                        distance = Math.Min(distance, 180);
                        float maxScale = Math.Max(Math.Abs(range.X), Math.Abs(range.Y)) + Math.Abs(range.Y * range.Z);
                        if (!bounds.IsValid || !float.IsFinite(maxScale) || !float.IsFinite(distance) || distance <= 0 ||
                            !float.IsFinite(type.Radius) || type.Radius <= 0) { unsupported++; continue; }
                        var min = new Vector3(bounds.Minimum.X, bounds.Minimum.Y, bounds.Minimum.Z);
                        var max = new Vector3(bounds.Maximum.X, bounds.Maximum.Y, bounds.Maximum.Z);
                        float padding = (type.Center.Length() + type.Radius) * maxScale;
                        nodes.Add(new(new(name, batchIndex), null, type.Asset, Matrix4x4.Identity,
                            (min + max) * .5f, (max - min).Length() * .5f + padding, distance, 0, 0)
                        { Grass = new(g, count, type.Center, type.Radius), EntityFlags = batch.ReadUInt32(0x67D26872), ArchetypeFlags = type.Flags, TimeFlags = type.TimeFlags, ArchetypeLights = type.Lights });
                    }
                    // The interiors, each as the objects in it, which are the detail of the model it's the detail of, and seen as far as it is.
                    var held = new Dictionary<WorldEntityId, int>(); var extra = new Dictionary<WorldEntityId, int>(); var placedRooms = new List<Rdr2PlacedInterior>();
                    foreach (var (archetype, transform, reach, parentId) in placedInteriors)
                    {
                        if (!interiorObjects.TryGetValue(archetype, out var interior) || !VectorMath.IsFinite(transform)) { unsupported++; pending.Add(name); continue; }
                        interiors++;
                        var objects = interior.Objects;
                        placedRooms.Add(new(transform, interior.Rooms));
                        int before = nodes.Count;
                        for (int i = 0; i < objects.Length; i++)
                        {
                            var id = new WorldEntityId(name, index++);
                            if (!uses.TryGetValue(objects[i].Archetype, out var dependents)) uses.Add(objects[i].Archetype, dependents = []);
                            dependents.Add(name);
                            if (!archetypes.TryGetValue(objects[i].Archetype, out var type)) { unsupported++; pending.Add(name); continue; }
                            if (objects[i].Node(id, parentId, type, transform) is not { } node) { unsupported++; continue; }
                            nodes.Add(reach > 0 ? node with { Distance = Math.Min(node.Distance, reach) } : node);
                            held.Add(id, i);
                        }
                        // It was one child of that model; now they all are.
                        if (parentId is { } of) extra[of] = extra.GetValueOrDefault(of) + nodes.Count - before - 1;
                    }
                    inside[name] = held; adopted[name] = extra; rooms[name] = placedRooms;
                    mapNodes[name] = nodes.ToArray(); incomplete[name] = unsupported;
                    omitted[name] = (props, grass, interiors, reader.Array(root, 0xAEFF8D15, true).Count, propInstances);
                }
            }
            catch (Exception e) when (e is IOException or InvalidDataException or ArgumentException or NotSupportedException or OverflowException)
            { diagnostics.Add($"YMAP {location}: {e.Message}"); }
        }
        Rdr2WorldCatalog Snapshot()
        {
            var nodes = mapNodes.Values.SelectMany(n => n).ToArray();
            var more = adopted.Values.SelectMany(map => map).GroupBy(pair => pair.Key, pair => pair.Value).ToDictionary(group => group.Key, group => group.Sum());
            for (int i = 0; more.Count > 0 && i < nodes.Length; i++)
                if (more.TryGetValue(nodes[i].Id, out int extra)) nodes[i] = nodes[i] with { ExpectedChildren = Math.Max(0, nodes[i].ExpectedChildren + extra) };
            var moving = new Dictionary<WorldAssetKey, WorldMovingObject>();
            foreach (var type in archetypes.Values) if (type.Moves is { } own) moving.TryAdd(type.Asset, own);
            return new(nodes, inside.Values.SelectMany(map => map).ToDictionary(pair => pair.Key, pair => pair.Value), [.. rooms.Values.SelectMany(map => map)], moving, best == float.MaxValue ? nodes[0].Center + new Vector3(0, 0, nodes[0].Radius + 50) : start,
                mapNodes.Count, new List<string>(diagnostics));
        }
        int discovered = 0, typeIndex = 0; long lastPublish = Environment.TickCount64;
        foreach (var location in maps)
        {
            // The files the next stretch of the walk reads, read and parsed ahead on other threads; the walk stays in order.
            if (discovered % MapFiles.Batch == 0)
                files.Prefetch([.. maps.Skip(discovered).Take(MapFiles.Batch).Where(map => !processed.Contains(map.NameHash)),
                    .. types.Skip(typeIndex).Take(2 * MapFiles.Batch).Where(type => !loadedTypes.Contains(type))]);
            // Local declarations first; steadily discover shared archetypes without a full upfront pass.
            for (int i = 0; i < 2 && typeIndex < types.Count; i++) Type(types[typeIndex++]);
            Map(location); discovered++;
            if (discovered % 64 == 0) progress?.Invoke($"Discovering maps {discovered}/{maps.Count} · {mapNodes.Count} base regions");
            if (publish is not null && best != float.MaxValue && Environment.TickCount64 - lastPublish > 1000)
            { publish(Snapshot()); lastPublish = Environment.TickCount64; }
            interleave?.Invoke();
        }
        foreach (var batch in types.Where(type => !loadedTypes.Contains(type)).Chunk(MapFiles.Batch))
        {
            files.Prefetch(batch);
            foreach (var type in batch) { Type(type); interleave?.Invoke(); }
        }
        foreach (uint[] batch in pending.ToArray().Chunk(MapFiles.Batch))
        {
            files.Prefetch([.. batch.Select(hash => byHash[hash])]);
            foreach (uint hash in batch) { processed.Remove(hash); Map(byHash[hash]); interleave?.Invoke(); }
        }
        if (mapNodes.Values.All(n => n.Length == 0)) throw new InvalidDataException("No readable static world placements were found.");
        diagnostics.Add($"Static map policy: {mapNodes.Count} maps; {excluded} manual maps and {guarmaHorizon.Count} Guarma horizon maps excluded; {incomplete.Values.Sum()} placements lack supported archetypes/bounds.");
        diagnostics.Add($"Instanced props: {omitted.Values.Sum(v => v.PropInstances)} placements from {omitted.Values.Sum(v => v.Props)} batches; shared render assets, independent spatial requests.");
        diagnostics.Add($"Grass: {mapNodes.Values.SelectMany(n => n).Count(n => n.Grass is not null)} deferred batches; near-field streaming, no global instance expansion.");
        diagnostics.Add($"Interiors: {inside.Values.Sum(v => v.Count)} objects in {omitted.Values.Sum(v => v.Interiors)} placed; without the sets of objects scripts turn on.");
        diagnostics.Add($"Coverage not expanded: {omitted.Values.Sum(v => v.Containers)} container-LOD records.");
        return Snapshot();
    }

    /// <summary>
    /// The catalog's map and type files, each read and parsed into an owned document. A batch is read ahead on worker
    /// threads, each with its own read session, so the archives' tables are opened once a thread rather than once a
    /// file; a file outside the batch (a parent map, a type of the same folder) is read on the caller's thread.
    /// </summary>
    private sealed class MapFiles(Rdr2Crypto? crypto, CancellationToken cancellation) : IDisposable
    {
        /// <summary>Maps read ahead at once, with twice as many types: a few hundred parsed documents, some fifty megabytes.</summary>
        public const int Batch = 128;
        private readonly RpfReadSession reads = new(crypto);
        private readonly System.Collections.Concurrent.ConcurrentBag<RpfReadSession> workers = [];
        private readonly System.Collections.Concurrent.ConcurrentDictionary<TextureAssetLocation, (MetaDocument, uint)> ahead = new();

        /// <summary>Reads <paramref name="locations"/> on worker threads; drops what the last batch read and was never asked for.</summary>
        public void Prefetch(IReadOnlyList<TextureAssetLocation> locations)
        {
            ahead.Clear();
            var options = new ParallelOptions { CancellationToken = cancellation, MaxDegreeOfParallelism = Math.Clamp(Environment.ProcessorCount / 2, 1, 8) };
            Parallel.ForEach(locations, options, location =>
            {
                RpfReadSession session = workers.TryTake(out var idle) ? idle : new RpfReadSession(crypto, maximumArchives: 16, maximumMemoryBytes: 16L * 1024 * 1024);
                try { ahead[location] = location.Load(crypto, Parse, session); }
                // Left to the caller's thread, which reads it again and reports what went wrong where it always has.
                catch (Exception e) when (e is IOException or InvalidDataException or ArgumentException or NotSupportedException or OverflowException) { }
                finally { workers.Add(session); }
            });
        }

        /// <summary>The document and the name its archive entry has.</summary>
        public (MetaDocument Meta, uint Name) Read(TextureAssetLocation location) =>
            ahead.TryRemove(location, out var read) ? read : location.Load(crypto, Parse, reads);

        private static (MetaDocument, uint) Parse(RpfEntry entry) => (MetaDocument.Read(entry.ReadResource()), entry.Record.NameHash);

        public void Dispose()
        {
            reads.Dispose();
            foreach (var session in workers) session.Dispose();
        }
    }

    /// <summary>Copies the light's values; <paramref name="extensionOffset"/> is stored, not applied.</summary>
    private static WorldLightDefinition LightDefinition(LightAttrDef light, Vector3 extensionOffset)
    {
        ArgumentNullException.ThrowIfNull(light);
        var color = light.Color.Span;
        return new(light.Position, light.Direction, light.Tangent, new Vector3(color[0], color[1], color[2]) / 255f,
            light.Intensity, light.Falloff, light.FalloffExponent, light.LightType, light.BoneTag, light.TimeFlags, light.Flags,
            light.ConeInnerAngle, light.ConeOuterAngle, light.Extents, extensionOffset,
            light.LightHash, light.Flashiness, light.GroupId, light.LightId, light.OverrideHash)
        {
            // 0x53A339C3, 0x2EBE653A and 0x208D587D: how much of the sky it takes, and how much of its strength and colour that gives.
            Rules = new Rdr2LightRules(new(light.ExtraFlags, light.FalloffBias, light.InnerFalloffHardRadius, light.InnerFalloffSoftRadius, light.WrapAmount,
                light.NonDirectionality, light.LightFadeDistance, light.SpecularFadeDistance, light.CullingPlane,
                new(light.Value53A339C3, light.Value2EBE653A, light.Value208D587D))),
        };
    }
}
