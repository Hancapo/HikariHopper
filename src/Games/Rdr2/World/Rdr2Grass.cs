using System.Numerics;
using CommonFury.Numerics;
using CommonFury;
using HikariHopper.Rendering.World;
using RedFury.Meta;
using RedFury.Rpf;
using RedFury.Textures;
using RedFury.World;
using RedFury.Ymap;

namespace HikariHopper.Games.Rdr2.World;

/// <summary>Red Dead Redemption 2's grass batches: read from their YMAP on request and placed.</summary>
internal static class Rdr2Grass
{
    /// <summary>Expands only the requested batch from the effective YMAP.</summary>
    public static WorldLodNode Load(WorldLodNode node, RpfTextureCatalog catalog, Rdr2Crypto? crypto, RpfReadSession reads)
    {
        _ = node.Grass ?? throw new ArgumentException("Node is not a grass batch.", nameof(node));
        var location = catalog.Find(node.Id.Map, 73).LastOrDefault() ?? throw new FileNotFoundException("Grass YMAP is unavailable.");
        return ReadMap(node.Id.Map, location, crypto, reads).Expand(node);
    }

    internal static ParsedMap ReadMap(uint map, TextureAssetLocation location, Rdr2Crypto? crypto, RpfReadSession reads)
        => location.Load(crypto, entry =>
        {
            var meta = MetaDocument.Read(entry.ReadResource()); var reader = new WorldReader(meta, null);
            if (meta.Root.ReadUInt32(0xE6E17F14) != map) throw new InvalidDataException("Grass map identity mismatch.");
            var data = meta.ReadEmbedded(meta.Root, 0x9920DC29);
            var batches = reader.Structures(data, 0x0F3773DD, 0x7C475B5D);
            return new ParsedMap(meta, batches);
        }, reads);

    // Retain only schemas, raw resource storage and batch views. Instances remain deferred.
    internal sealed class ParsedMap(MetaDocument meta, MetaObject[] batches)
    {
        internal long Bytes => meta.Resource.Data.Length;

        internal WorldLodNode Expand(WorldLodNode node)
        {
            var descriptor = node.Grass!;
            if ((uint)descriptor.BatchIndex >= batches.Length) throw new InvalidDataException("Grass batch index is invalid.");
            // Each request has the same expansion budget as an independent Load. Reusing a
            // reader would consume that budget cumulatively as neighboring batches stream in.
            var reader = new WorldReader(meta, null); reader.Charge(batches.Length);
            var batch = new GrassInstanceBatch(reader, batches[descriptor.BatchIndex]);
            if (batch.Instances.Count != descriptor.InstanceCount) throw new InvalidDataException("Grass batch changed since indexing.");
            return Rdr2Grass.Expand(node, batch);
        }
    }

    /// <summary>Excludes zero-scale plants.</summary>
    public static WorldLodNode Expand(WorldLodNode node, GrassInstanceBatch batch)
    {
        var descriptor = node.Grass ?? throw new ArgumentException("Node is not grass.", nameof(node));
        var instances = new List<WorldInstance>(batch.Instances.Count);
        float fadeStart = float.IsFinite(batch.LodFadeStartDistance) && batch.LodFadeStartDistance > 0
            ? Math.Min(batch.LodFadeStartDistance, node.Distance * .5f) : node.Distance * .3f;
        int number = -1;
        foreach (var instance in batch.DecodeInstances())
        {
            number++;
            if (instance.Scale <= .00001f) continue;
            var transform = Transform(instance, batch.OrientToTerrain);
            var center = Vector3.Transform(descriptor.ModelCenter, transform);
            var rows = new Matrix3x4(new(transform.M11, transform.M21, transform.M31, transform.M41),
                new(transform.M12, transform.M22, transform.M32, transform.M42), new(transform.M13, transform.M23, transform.M33, transform.M43));
            var (start, end) = WorldGrassAttributes.Fade(transform.M41, transform.M42, number, fadeStart, node.Distance);
            instances.Add(new(rows, center, descriptor.ModelRadius * instance.Scale)
            { Grass = new(instance.Color, instance.AmbientOcclusion, start, end) });
        }
        return node with { Instances = instances.AsReadOnly() };
    }

    /// <summary>Row-vector placement: uniform scale, Z heading, terrain tilt, then translation; no batch transform is inherited.</summary>
    public static Matrix4x4 Transform(DecodedGrassInstance value, float orientToTerrain)
    {
        if (!float.IsFinite(orientToTerrain) || !value.Position.IsFinite || !float.IsFinite(value.Scale) || value.Scale <= 0)
            throw new InvalidDataException("Invalid grass placement.");
        var normal = Vector3.Normalize(value.TerrainNormal);
        var tilt = Quaternion.Normalize(new Quaternion(-normal.Y, normal.X, 0, 1 + normal.Z));
        tilt = Quaternion.Slerp(Quaternion.Identity, tilt, Math.Clamp(orientToTerrain, 0, 1));
        var result = Matrix4x4.CreateScale(value.Scale) * Matrix4x4.CreateRotationZ(value.HeadingRadians)
            * Matrix4x4.CreateFromQuaternion(tilt) * Matrix4x4.CreateTranslation((float)value.Position.X, (float)value.Position.Y, (float)value.Position.Z);
        if (!VectorMath.IsFinite(result)) throw new InvalidDataException("Grass transform is nonfinite.");
        return result;
    }
}
