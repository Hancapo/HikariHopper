using System.Numerics;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using CommonFury.IO;
using CommonFury;
using HikariHopper.Games.Rdr2.Rendering;
using HikariHopper.Rendering.World;
using RedFury.Binary;
using RedFury.World;

namespace HikariHopper.Games.Rdr2.World;

internal sealed partial class Rdr2WorldCatalog
{
    private const int MaxCachedLights = 2_000_000;
    private const int CachedLightSize = 168;
    /// <summary>Saves atomically; <paramref name="fingerprint"/> is a SHA-256 identity of the index inputs. No meshes, textures or keys are written.</summary>
    public void SaveCache(string path, string fingerprint)
    {
        byte[] identity = Convert.FromHexString(fingerprint);
        if (identity.Length != 32) throw new ArgumentException("Expected SHA-256 fingerprint.", nameof(fingerprint));
        using var memory = new MemoryStream(); using var writer = new BinaryWriter(memory, Encoding.UTF8, true);
        writer.Write("RFWM"u8); writer.Write(13); writer.Write(identity); writer.Write(MapCount);
        writer.Write(StartPosition.X); writer.Write(StartPosition.Y); writer.Write(StartPosition.Z); writer.Write(Lod.Nodes.Count);
        var sets = new List<WorldLightSet>();
        var setIndices = new Dictionary<WorldLightSet, int>(ReferenceEqualityComparer.Instance);
        int lightCount = 0;
        int SetIndex(WorldLightSet set)
        {
            if (set.Primary.Count == 0 && set.Secondary.Count == 0) return -1;
            if (setIndices.TryGetValue(set, out int index)) return index;
            if ((long)lightCount + set.Primary.Count + set.Secondary.Count > MaxCachedLights)
                throw new InvalidDataException("World light definitions exceed the cache limit.");
            lightCount += set.Primary.Count + set.Secondary.Count;
            index = sets.Count; sets.Add(set); setIndices.Add(set, index); return index;
        }
        foreach (var node in Lod.Nodes) { SetIndex(node.ArchetypeLights); SetIndex(node.EntityLights); }
        writer.Write(sets.Count);
        void Vector(Vector3 value) { writer.Write(value.X); writer.Write(value.Y); writer.Write(value.Z); }
        void Lights(IReadOnlyList<WorldLightDefinition> lights)
        {
            writer.Write(lights.Count);
            foreach (var light in lights)
            {
                Vector(light.Position); Vector(light.Direction); Vector(light.Tangent); Vector(light.Color);
                writer.Write(light.Intensity); writer.Write(light.Falloff); writer.Write(light.FalloffExponent);
                writer.Write(light.LightType); writer.Write(light.BoneTag); writer.Write(light.TimeFlags); writer.Write(light.Flags);
                writer.Write(light.ConeInnerAngle); writer.Write(light.ConeOuterAngle); Vector(light.Extents); Vector(light.ExtensionOffset);
                writer.Write(light.LightHash); writer.Write(light.Flashiness); writer.Write(light.GroupId);
                writer.Write(light.Value66657D69); writer.Write(light.ValueCED22A4C);
                Rdr2LightValues own = ((Rdr2LightRules)light.Rules!).Values;
                writer.Write(own.ExtraFlags); writer.Write(own.Bias); writer.Write(own.InnerHard); writer.Write(own.InnerSoft); writer.Write(own.Wrap); writer.Write(own.Spread);
                writer.Write(own.FadeDistance); writer.Write(own.SpecularFadeDistance); Row(own.Plane); Vector(own.Sky);
            }
        }
        foreach (var set in sets) { Lights(set.Primary); Lights(set.Secondary); }
        void Row(Vector4 row) { writer.Write(row.X); writer.Write(row.Y); writer.Write(row.Z); writer.Write(row.W); }
        foreach (var n in Lod.Nodes)
        {
            writer.Write(n.Id.Map); writer.Write(n.Id.Index); writer.Write(n.Parent?.Map ?? 0); writer.Write(n.Parent?.Index ?? -1);
            writer.Write(n.Asset.Hash); writer.Write(n.Asset.Extension); writer.Write(n.Asset.Member); writer.Write(n.Asset.TextureDictionary);
            var transform = n.Transform;
            foreach (float v in MemoryMarshal.Cast<Matrix4x4, float>(MemoryMarshal.CreateReadOnlySpan(ref transform, 1))) writer.Write(v);
            writer.Write(n.Center.X); writer.Write(n.Center.Y); writer.Write(n.Center.Z);
            writer.Write(n.Radius); writer.Write(n.Distance); writer.Write(n.ChildDistance); writer.Write(n.ExpectedChildren);
            writer.Write(n.EntityFlags); writer.Write(n.TintValue);
            writer.Write(n.ArchetypeFlags); writer.Write(n.TimeFlags);
            writer.Write(SetIndex(n.ArchetypeLights)); writer.Write(SetIndex(n.EntityLights));
            writer.Write(n.Grass is not null);
            if (n.Grass is { } grass)
            {
                writer.Write(grass.BatchIndex); writer.Write(grass.InstanceCount);
                writer.Write(grass.ModelCenter.X); writer.Write(grass.ModelCenter.Y); writer.Write(grass.ModelCenter.Z); writer.Write(grass.ModelRadius);
            }
            writer.Write(n.Instances.Count);
            foreach (var instance in n.Instances)
            {
                Row(instance.TransformRows.Row0); Row(instance.TransformRows.Row1); Row(instance.TransformRows.Row2);
                writer.Write(instance.Center.X); writer.Write(instance.Center.Y); writer.Write(instance.Center.Z); writer.Write(instance.Radius);
                writer.Write(instance.Grass is not null);
                if (instance.Grass is { } attributes)
                {
                    writer.Write(attributes.Color.X); writer.Write(attributes.Color.Y); writer.Write(attributes.Color.Z);
                    writer.Write(attributes.AmbientOcclusion); writer.Write(attributes.FadeStart); writer.Write(attributes.FadeEnd);
                }
            }
        }
        writer.Write(Interiors.Count);
        foreach (var (id, place) in Interiors) { writer.Write(id.Map); writer.Write(id.Index); writer.Write(place); }
        writer.Write(Rooms.Count);
        foreach (var (transform, rooms) in Rooms)
        {
            Row(new(transform.M11, transform.M12, transform.M13, transform.M14)); Row(new(transform.M21, transform.M22, transform.M23, transform.M24));
            Row(new(transform.M31, transform.M32, transform.M33, transform.M34)); Row(new(transform.M41, transform.M42, transform.M43, transform.M44));
            writer.Write(rooms.Length);
            foreach (var room in rooms) { Vector(room.Least); Vector(room.Most); writer.Write(room.Timecycle); writer.Write(room.Secondary); }
        }
        writer.Write(Moving.Count);
        foreach (var (model, own) in Moving)
        {
            writer.Write(model.Hash); writer.Write(model.Extension); writer.Write(model.Member); writer.Write(model.TextureDictionary);
            writer.Write(own.Name); writer.Write(own.Clips); writer.Write(own.Bones); writer.Write(own.Textures);
        }
        // Graph diagnostics are derived again on read; retain the source-level ones only.
        var messages = Diagnostics.Take(Math.Max(0, Diagnostics.Count - Lod.Diagnostics.Count)).ToArray();
        writer.Write(messages.Length);
        foreach (string message in messages) { byte[] text = Encoding.UTF8.GetBytes(message); writer.Write(text.Length); writer.Write(text); }
        writer.Flush(); byte[] checksum = SHA256.HashData(memory.GetBuffer().AsSpan(0, (int)memory.Length)); writer.Write(checksum); writer.Flush();
        AtomicFile.Write(path, output => output.Write(memory.GetBuffer(), 0, (int)memory.Length));
    }
    /// <summary>Corrupt, obsolete, oversized or mismatched indexes fail rather than activating stale content.</summary>
    public static Rdr2WorldCatalog ReadCache(string path, string fingerprint)
    {
        if (new FileInfo(path).Length > 512L * 1024 * 1024) throw new InvalidDataException("World index exceeds its size limit.");
        byte[] bytes = File.ReadAllBytes(path);
        if (bytes.Length < 92 || !SHA256.HashData(bytes.AsSpan(0, bytes.Length - 32)).AsSpan().SequenceEqual(bytes.AsSpan(bytes.Length - 32)))
            throw new InvalidDataException("World index checksum mismatch.");
        var r = new SpanReader(bytes.AsSpan(0, bytes.Length - 32));
        if (!r.Read(4).SequenceEqual("RFWM"u8) || r.UInt32() != 13 || !r.Read(32).SequenceEqual(Convert.FromHexString(fingerprint)))
            throw new InvalidDataException("World index version or input fingerprint mismatch.");
        int maps = checked((int)r.UInt32()); var start = r.Vector3(); int count = checked((int)r.UInt32());
        if (count > r.Remaining / 150 || !float.IsFinite(start.LengthSquared())) throw new InvalidDataException("Invalid world index bounds.");
        uint setCount = r.UInt32();
        if (setCount > MaxCachedLights || setCount > (uint)(r.Remaining / 8)) throw new InvalidDataException("Invalid world light set count.");
        var sets = new WorldLightSet[(int)setCount];
        int remainingLights = MaxCachedLights;
        for (int i = 0; i < sets.Length; i++)
        {
            var primary = ReadCachedLights(ref r, ref remainingLights);
            var secondary = ReadCachedLights(ref r, ref remainingLights);
            sets[i] = primary.Length == 0 && secondary.Length == 0 ? WorldLightSet.Empty : new(primary, secondary);
        }
        if (count > r.Remaining / 150) throw new InvalidDataException("Invalid world index node count.");
        var nodes = new WorldLodNode[count];
        for (int i = 0; i < count; i++)
        {
            var id = new WorldEntityId(r.UInt32(), checked((int)r.UInt32())); uint parentMap = r.UInt32(); int parentIndex = unchecked((int)r.UInt32());
            var asset = new WorldAssetKey(r.UInt32(), r.UInt8(), r.UInt32(), r.UInt32());
            var transform = new Matrix4x4(r.Single(), r.Single(), r.Single(), r.Single(), r.Single(), r.Single(), r.Single(), r.Single(),
                r.Single(), r.Single(), r.Single(), r.Single(), r.Single(), r.Single(), r.Single(), r.Single());
            nodes[i] = new(id, parentIndex == -1 ? null : new WorldEntityId(parentMap, parentIndex), asset, transform, r.Vector3(), r.Single(), r.Single(), r.Single(), checked((int)r.UInt32()));
            nodes[i] = nodes[i] with { EntityFlags = r.UInt32(), TintValue = r.UInt32(), ArchetypeFlags = r.UInt64(), TimeFlags = r.UInt32() };
            nodes[i] = nodes[i] with { ArchetypeLights = ReadCachedLightSet(ref r, sets), EntityLights = ReadCachedLightSet(ref r, sets) };
            if (r.UInt8() != 0) nodes[i] = nodes[i] with { Grass = new(checked((int)r.UInt32()), checked((int)r.UInt32()), r.Vector3(), r.Single()) };
            int instanceCount = checked((int)r.UInt32());
            if (instanceCount > r.Remaining / 65) throw new InvalidDataException("Invalid world instance count.");
            if (instanceCount > 0)
            {
                var instances = new WorldInstance[instanceCount];
                for (int j = 0; j < instanceCount; j++)
                {
                    instances[j] = new(CommonFury.Numerics.Matrix3x4.Read(r.Read(48)), r.Vector3(), r.Single());
                    if (r.UInt8() != 0) instances[j] = instances[j] with { Grass = new(r.Vector3(), r.Single(), r.Single(), r.Single()) };
                }
                nodes[i] = nodes[i] with { Instances = Array.AsReadOnly(instances) };
            }
        }
        int insideCount = checked((int)r.UInt32()); if (insideCount > r.Remaining / 12) throw new InvalidDataException("Invalid world interior count.");
        var interiors = new Dictionary<WorldEntityId, int>(insideCount);
        for (int i = 0; i < insideCount; i++) interiors[new(r.UInt32(), checked((int)r.UInt32()))] = checked((int)r.UInt32());
        int placedCount = checked((int)r.UInt32()); if (placedCount > r.Remaining / 68) throw new InvalidDataException("Invalid world interior count.");
        var placedRooms = new Rdr2PlacedInterior[placedCount];
        for (int i = 0; i < placedCount; i++)
        {
            var transform = new Matrix4x4(r.Single(), r.Single(), r.Single(), r.Single(), r.Single(), r.Single(), r.Single(), r.Single(),
                r.Single(), r.Single(), r.Single(), r.Single(), r.Single(), r.Single(), r.Single(), r.Single());
            int roomCount = checked((int)r.UInt32()); if (roomCount > r.Remaining / 32) throw new InvalidDataException("Invalid world room count.");
            var rooms = new Rdr2Room[roomCount];
            for (int j = 0; j < roomCount; j++) rooms[j] = new(r.Vector3(), r.Vector3(), r.UInt32(), r.UInt32());
            placedRooms[i] = new(transform, rooms);
        }
        int movingCount = checked((int)r.UInt32()); if (movingCount > r.Remaining / 23) throw new InvalidDataException("Invalid world moving object count.");
        var moving = new Dictionary<WorldAssetKey, WorldMovingObject>(movingCount);
        for (int i = 0; i < movingCount; i++)
            moving[new(r.UInt32(), r.UInt8(), r.UInt32(), r.UInt32())] = new(r.UInt32(), r.UInt32(), r.UInt8() != 0, r.UInt8() != 0);
        int diagnostics = checked((int)r.UInt32()); if (diagnostics > 100000) throw new InvalidDataException("Excessive world diagnostics.");
        var messages = new List<string>(); for (int i = 0; i < diagnostics; i++) messages.Add(r.Utf8(checked((int)r.UInt32())));
        if (r.Remaining != 0) throw new InvalidDataException("World index has unexpected trailing data.");
        return new(nodes, interiors, placedRooms, moving, start, maps, messages);
    }

    private static WorldLightDefinition[] ReadCachedLights(ref SpanReader reader, ref int remaining)
    {
        uint count = reader.UInt32();
        if (count > remaining || count > (uint)(reader.Remaining / CachedLightSize)) throw new InvalidDataException("Invalid world light definition count.");
        remaining -= (int)count;
        var lights = new WorldLightDefinition[(int)count];
        for (int i = 0; i < lights.Length; i++)
            lights[i] = new(reader.Vector3(), reader.Vector3(), reader.Vector3(), reader.Vector3(),
                reader.Single(), reader.Single(), reader.Single(), reader.UInt8(), unchecked((short)reader.UInt16()), reader.UInt32(), reader.UInt32(),
                reader.Single(), reader.Single(), reader.Vector3(), reader.Vector3(), reader.UInt8(), reader.UInt8(), reader.UInt8(), reader.UInt32(), reader.UInt32())
            {
                Rules = new Rdr2LightRules(new(reader.UInt32(), reader.Single(), reader.Single(), reader.Single(), reader.Single(), reader.Single(),
                    reader.UInt8(), reader.UInt8(), new(reader.Single(), reader.Single(), reader.Single(), reader.Single()), reader.Vector3())),
            };
        return lights;
    }

    private static WorldLightSet ReadCachedLightSet(ref SpanReader reader, WorldLightSet[] sets)
    {
        uint index = reader.UInt32();
        if (index == uint.MaxValue) return WorldLightSet.Empty;
        if (index >= sets.Length) throw new InvalidDataException("Invalid world light set reference.");
        return sets[(int)index];
    }
}
