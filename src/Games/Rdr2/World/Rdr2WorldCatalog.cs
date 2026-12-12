using System.Numerics;
using CommonFury;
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
    private Rdr2WorldCatalog(WorldLodNode[] nodes, Vector3 start, int maps, List<string> diagnostics)
    { Lod = new(nodes); StartPosition = start; MapCount = maps; diagnostics.AddRange(Lod.Diagnostics); Diagnostics = diagnostics.AsReadOnly(); }
    private sealed record Archetype(WorldAssetKey Asset, Vector3 Center, float Radius, float Distance, ulong Flags, WorldLightSet Lights, uint TimeFlags);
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
        var archetypes = new Dictionary<uint, Archetype>(); var diagnostics = new List<string>(sourceDiagnostics);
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
                location.Load(crypto, entry =>
                {
                    var meta = MetaDocument.Read(entry.ReadResource()); var reader = new WorldReader(meta, null);
                    foreach (var v in reader.Objects(meta.Root, 0x018A3B1B))
                    {
                        uint name = v.ReadUInt32(0xE6E17F14), hash = v.ReadUInt32(0x9A77C7C5), kind = v.ReadUInt32(0x069004B2);
                        byte ext = kind switch { 1 => 3, 2 => 2, 3 => 4, _ => 0 };
                        if (ext == 0) continue;
                        uint dictionary = v.ReadUInt32(0xFC1FB6FB);
                        if (archetypeRanks.TryGetValue(name, out int rank) && rank > typeRanks[location]) continue;
                        if (uses.TryGetValue(name, out var dependents)) pending.UnionWith(dependents);
                        archetypeRanks[name] = typeRanks[location];
                        archetypes[name] = new(new(ext == 4 && dictionary != 0 ? dictionary : hash, ext, ext == 4 ? hash : 0, v.ReadUInt32(0x75D215A1)),
                            v.ReadVector3(0xD61872FF), v.ReadSingle(0x82E8C5DE), v.ReadSingle(0xBF74DFA7), v.ReadUInt64(0xC067A638), ReadLights(reader, v),
                            v.Schema.NameHash == 0x76B0C56C ? v.ReadUInt32(0x8609D52C) : RedFury.Ytyp.TimeArchetype.AllHours);
                    }
                    return true;
                });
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
                location.Load(crypto, entry =>
                {
                    var meta = MetaDocument.Read(entry.ReadResource()); var root = meta.Root;
                    uint name = root.ReadUInt32(0xE6E17F14), parent = root.ReadUInt32(0xA99C4651);
                    if (name != entry.Record.NameHash) throw new InvalidDataException("Map identity mismatch.");
                    if ((root.ReadUInt32(0x67D26872) & 1) != 0) { excluded++; return true; }
                    if (parent != 0 && byHash.TryGetValue(parent, out var parentMap)) Map(parentMap, depth + 1);
                    if (guarmaHorizon.Contains(parent) || root.Schema.Find(0xE433D77D) is not null
                        && new WorldReader(meta, null).String(meta.ReadEmbedded(root, 0xE433D77D), 0xE6E17F14).StartsWith("gua_out_", StringComparison.OrdinalIgnoreCase))
                    { guarmaHorizon.Add(name); return true; }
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
                    foreach (var v in reader.Objects(root, 0xCCAB9307))
                    {
                        int entityIndex = index++;
                        uint archetypeHash = v.ReadUInt32(0xA023A02C);
                        if (!uses.TryGetValue(archetypeHash, out var dependents)) uses.Add(archetypeHash, dependents = []);
                        dependents.Add(name);
                        bool interior = v.Schema.NameHash == 0x09CC28BE;
                        if (interior) interiors++;
                        if (!archetypes.TryGetValue(archetypeHash, out var type)) { unsupported++; pending.Add(name); continue; }
                        var pos = v.ReadVector3(0x01166164); var rot = v.ReadVector4(0x77DD4010);
                        float xy = v.ReadSingle(0x9CA32637), z = v.ReadSingle(0x10FB7C42);
                        var transform = interior
                            ? WorldPlacement.ComposeMloTransform(pos, rot)
                            : WorldPlacement.ComposeTransform(pos, rot, xy, z);
                        var center = Vector3.Transform(type.Center, transform); float radius = type.Radius * (interior ? 1 : Math.Max(Math.Abs(xy), Math.Abs(z)));
                        float distance = v.ReadSingle(0xBF74DFA7); if (distance <= 0) distance = type.Distance;
                        if (!float.IsFinite(distance) || distance <= 0 || !float.IsFinite(center.LengthSquared()) || !float.IsFinite(radius) || radius < 0) { unsupported++; continue; }
                        int pi = v.ReadInt32(0xD89231BD); uint flags = v.ReadUInt32(0x67D26872);
                        WorldEntityId? parentId = WorldLodGraph.ParentReference(name, parent, pi, flags);
                        float childDistance = v.ReadSingle(0xCA974BCD);
                        if (!float.IsFinite(childDistance)) childDistance = 0;
                        nodes.Add(new(new(name, entityIndex), parentId, type.Asset, transform, center, radius, Math.Min(distance, 30000), childDistance,
                            checked((int)v.ReadUInt32(0xA687AC89))) { EntityFlags = flags, TintValue = v.ReadUInt32(0x3C852527), ArchetypeFlags = type.Flags, TimeFlags = type.TimeFlags,
                                ArchetypeLights = type.Lights, EntityLights = ReadLights(reader, v) });
                        // Prefer a populated HD placement near the origin, never a whole-world SLOD center.
                        if (v.ReadUInt32(0x6C8F1715) == 0 && pos.Z > 0 && pos.Z < 1000 && radius > 2 && radius < 300 && pos.LengthSquared() < best)
                        { best = pos.LengthSquared(); start = center + new Vector3(-radius - 30, 0, radius + 25); }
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
                        if (count == 0) continue;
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
                    mapNodes[name] = nodes.ToArray(); incomplete[name] = unsupported;
                    omitted[name] = (props, grass, interiors, reader.Array(root, 0xAEFF8D15, true).Count, propInstances); return true;
                });
            }
            catch (Exception e) when (e is IOException or InvalidDataException or ArgumentException or NotSupportedException or OverflowException)
            { diagnostics.Add($"YMAP {location}: {e.Message}"); }
        }
        Rdr2WorldCatalog Snapshot()
        {
            var nodes = mapNodes.Values.SelectMany(n => n).ToArray();
            return new(nodes, best == float.MaxValue ? nodes[0].Center + new Vector3(0, 0, nodes[0].Radius + 50) : start,
                mapNodes.Count, new List<string>(diagnostics));
        }
        int discovered = 0, typeIndex = 0; long lastPublish = Environment.TickCount64;
        foreach (var location in maps)
        {
            // Local declarations first; steadily discover shared archetypes without a full upfront pass.
            for (int i = 0; i < 2 && typeIndex < types.Count; i++) Type(types[typeIndex++]);
            Map(location); discovered++;
            if (discovered % 64 == 0) progress?.Invoke($"Discovering maps {discovered}/{maps.Count} · {mapNodes.Count} base regions");
            if (publish is not null && best != float.MaxValue && Environment.TickCount64 - lastPublish > 1000)
            { publish(Snapshot()); lastPublish = Environment.TickCount64; }
            interleave?.Invoke();
        }
        foreach (var type in types) { Type(type); interleave?.Invoke(); }
        foreach (uint hash in pending.ToArray()) { processed.Remove(hash); Map(byHash[hash]); interleave?.Invoke(); }
        if (mapNodes.Values.All(n => n.Length == 0)) throw new InvalidDataException("No readable static world placements were found.");
        diagnostics.Add($"Static map policy: {mapNodes.Count} maps; {excluded} manual maps and {guarmaHorizon.Count} Guarma horizon maps excluded; {incomplete.Values.Sum()} placements lack supported archetypes/bounds.");
        diagnostics.Add($"Instanced props: {omitted.Values.Sum(v => v.PropInstances)} placements from {omitted.Values.Sum(v => v.Props)} batches; shared render assets, independent spatial requests.");
        diagnostics.Add($"Grass: {mapNodes.Values.SelectMany(n => n).Count(n => n.Grass is not null)} deferred batches; near-field streaming, no global instance expansion.");
        diagnostics.Add($"Coverage not expanded: {omitted.Values.Sum(v => v.Interiors)} interior placements, {omitted.Values.Sum(v => v.Containers)} container-LOD records.");
        return Snapshot();
    }

    /// <summary>Copies the light's values; <paramref name="extensionOffset"/> is stored, not applied.</summary>
    private static WorldLightDefinition LightDefinition(LightAttrDef light, Vector3 extensionOffset)
    {
        ArgumentNullException.ThrowIfNull(light);
        var color = light.Color.Span;
        return new(light.Position, light.Direction, light.Tangent, new Vector3(color[0], color[1], color[2]) / 255f,
            light.Intensity, light.Falloff, light.FalloffExponent, light.LightType, light.BoneTag, light.TimeFlags, light.Flags,
            light.ConeInnerAngle, light.ConeOuterAngle, light.Extents, extensionOffset,
            light.LightHash, light.Flashiness, light.GroupId, light.LightId, light.OverrideHash);
    }
}
