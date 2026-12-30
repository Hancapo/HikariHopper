using System.Numerics;
using CommonFury.Hashing;
using FiveFury.Ymap;
using HikariHopper.Core;

namespace HikariHopper.Games.Gta5.World;

/// <summary>What a YMAP has in it besides its entities: how each kind is read, what its fields are, and how it's written.</summary>
internal static class GtaMapParts
{
    private static readonly Kind<MloInstanceDef> Interiors =
        new(MapContent.MloInstances, ymap => ymap.Entities.OfType<MloInstanceDef>(), (ymap, gone) => ymap.Entities.RemoveAll(gone.Contains),
        [
            new(new("Archetype", PartFieldKind.Name) { Section = "MLO INSTANCE" }, mlo => mlo.ArchetypeName.Value, (mlo, value) => mlo.ArchetypeName = new Hash32((uint)value)),
            new(new("GUID", PartFieldKind.Whole), mlo => mlo.Guid, (mlo, value) => mlo.Guid = (uint)value),
            new(new("Position", PartFieldKind.Vector) { Step = .05f }, mlo => mlo.Position, (mlo, value) => mlo.Position = (Vector3)value),
            new(new("Rotation", PartFieldKind.Rotation) { Step = .5f }, mlo => mlo.Rotation, (mlo, value) => mlo.Rotation = (Quaternion)value),
            new(new("LOD Distance", PartFieldKind.Number) { Section = "LOD", Unit = " m", Limits = (0, 30000), Tip = "How far what’s in it is seen from." }, mlo => mlo.LodDistance, (mlo, value) => mlo.LodDistance = (float)value),
            new(new("Group ID", PartFieldKind.Whole) { Section = "INTERIOR", Tip = "Interiors of the same group are joined, as the metro’s are." }, mlo => mlo.GroupId, (mlo, value) => mlo.GroupId = (uint)value),
            new(new("Floor ID", PartFieldKind.Whole), mlo => mlo.FloorId, (mlo, value) => mlo.FloorId = (uint)value),
            new(new("Exit Portals", PartFieldKind.Whole) { Tip = "How many of its portals lead outside." }, mlo => mlo.NumberOfExitPortals, (mlo, value) => mlo.NumberOfExitPortals = (uint)value),
            new(new("Default Entity Sets", PartFieldKind.Names), mlo => mlo.DefaultEntitySets.Select(set => set.Value).ToArray(), (mlo, value) =>
            {
                mlo.DefaultEntitySets.Clear();
                mlo.DefaultEntitySets.AddRange(((IReadOnlyList<uint>)value).Select(set => new Hash32(set)));
            }),
            new(new("Flags", PartFieldKind.Flags)
            {
                Flags =
                [
                    new("GPS On", (uint)YmapMloInstanceFlags.GpsOn, "The GPS finds ways through it."),
                    new("Cap Contents Alpha", (uint)YmapMloInstanceFlags.CapContentsAlpha, "What’s in it is never more solid than the interior as it fades."),
                    new("Short Fade", (uint)YmapMloInstanceFlags.ShortFade, "It fades in and out over a shorter distance."),
                    new("Special Behaviour 1", (uint)YmapMloInstanceFlags.SpecialBehaviour1, ""),
                    new("Special Behaviour 2", (uint)YmapMloInstanceFlags.SpecialBehaviour2, ""),
                    new("Special Behaviour 3", (uint)YmapMloInstanceFlags.SpecialBehaviour3, ""),
                ],
            }, mlo => (uint)mlo.MloFlags, (mlo, value) => mlo.MloFlags = (YmapMloInstanceFlags)(uint)value),
        ])
        {
            InteriorOf = values => new MapInterior((uint)values[0], (Vector3)values[2], (Quaternion)values[3], (float)values[4], (IReadOnlyList<uint>)values[8]),
            Kept = mlo => mlo.Parent.Kind == EntityParentKind.None ? null : "a low-detail model stands in for it from afar",
        };

    private static readonly Kind<GrassInstanceBatch> Grass =
        new(MapContent.GrassBatches, ymap => ymap.InstancedData.Grass, (ymap, gone) => ymap.InstancedData.Grass.RemoveAll(gone.Contains),
        [
            new(new("Archetype", PartFieldKind.Name) { Section = "GRASS BATCH" }, batch => batch.ArchetypeName.Value, (batch, value) => batch.ArchetypeName = new Hash32((uint)value)),
            new(new("LOD Distance", PartFieldKind.Number) { Unit = " m", Limits = (0, 8191), Tip = "How far it’s seen from." }, batch => (float)batch.LodDistance, (batch, value) => batch.LodDistance = (uint)MathF.Round((float)value)),
            new(new("Fade Start", PartFieldKind.Number) { Unit = " m", Limits = (0, 8191), Tip = "How far away its plants begin to thin out." }, batch => batch.LodFadeStartDistance, (batch, value) => batch.LodFadeStartDistance = (float)value),
            new(new("Fade Range", PartFieldKind.Number) { Limits = (0, 1), Slides = true, Step = .01f, Tip = "How many of its plants thin out, from none to all." }, batch => batch.LodInstanceFadeRange, (batch, value) => batch.LodInstanceFadeRange = (float)value),
            new(new("Orient to Terrain", PartFieldKind.Number) { Limits = (0, 1), Slides = true, Step = .01f, Tip = "How much its plants lean with the ground, from upright to square to it." }, batch => batch.OrientToTerrain, (batch, value) => batch.OrientToTerrain = (float)value),
            new(new("Scale Range", PartFieldKind.Vector) { Letters = ["Min", "Max", "Rnd"], Step = .005f, Limits = (0, 100), Tip = "The smallest and largest a plant is, and how much more it can be by chance." }, batch => batch.ScaleRange, (batch, value) => batch.ScaleRange = (Vector3)value),
            new(new("Min", PartFieldKind.Vector) { Section = "BOUNDS", Fixed = true, Tip = "Its plants are placed within its bounds." }, batch => batch.Bounds.Minimum, null),
            new(new("Max", PartFieldKind.Vector) { Fixed = true }, batch => batch.Bounds.Maximum, null),
        ])
        {
            Box = batch => new(batch.Bounds.Minimum, batch.Bounds.Maximum),
            Count = batch => batch.Instances.Count,
        };

    /// <summary>The kinds there are.</summary>
    public static IReadOnlyList<Kind> Kinds { get; } = [Interiors, Grass];

    /// <summary>A batch of grass as its fields now are, without its plants.</summary>
    public static GrassInstanceBatch Batch(MapPart part)
    {
        var batch = new GrassInstanceBatch { Bounds = new(part.Box.Min, part.Box.Max) };
        Give(batch, part.Values);
        return batch;
    }

    /// <summary>Gives a batch of grass what's in the fields of one.</summary>
    public static void Give(GrassInstanceBatch batch, IReadOnlyList<object> values) => Grass.Give(batch, values);

    /// <summary>A kind of thing a YMAP has in it.</summary>
    internal abstract class Kind(MapContent content)
    {
        public MapContent Content { get; } = content;

        public abstract IReadOnlyList<PartField> Fields { get; }

        public abstract IEnumerable<MapPart> Read(Ymap ymap);

        /// <summary>Takes note of those a YMAP has, to change them once it may have others or in another order.</summary>
        public abstract Action<IEnumerable<MapPart> /* there */, IEnumerable<MapPart> /* gone */> Writing(Ymap ymap);
    }

    // A field of a thing: its value, and how it's given another; none for one that's only looked at.
    private sealed record Field<T>(PartField Shape, Func<T, object> Get, Action<T, object>? Set);

    private sealed class Kind<T>(MapContent content, Func<Ymap, IEnumerable<T>> all, Action<Ymap, HashSet<T>> remove, IReadOnlyList<Field<T>> fields) : Kind(content) where T : class
    {
        public override IReadOnlyList<PartField> Fields { get; } = [.. fields.Select(field => field.Shape)];

        public Func<IReadOnlyList<object>, MapInterior>? InteriorOf { get; init; }

        public Func<T, MapBox>? Box { get; init; }

        public Func<T, int>? Count { get; init; }

        public Func<T, string?>? Kept { get; init; }

        public override IEnumerable<MapPart> Read(Ymap ymap)
        {
            int named = fields.TakeWhile(field => field.Shape.Kind != PartFieldKind.Name).Count();
            return all(ymap).Select((item, index) => new MapPart(Content, index, [.. fields.Select(field => field.Get(item))], InteriorOf)
            {
                Named = values => (uint)values[named],
                Box = Box?.Invoke(item) ?? default,
                Count = Count?.Invoke(item),
                Kept = Kept?.Invoke(item),
            });
        }

        public void Give(T item, IReadOnlyList<object> values)
        {
            foreach (var (field, value) in fields.Zip(values))
                field.Set?.Invoke(item, value);
        }

        public override Action<IEnumerable<MapPart>, IEnumerable<MapPart>> Writing(Ymap ymap)
        {
            T[] items = [.. all(ymap)];
            return (there, gone) =>
            {
                foreach (MapPart part in there)
                    for (int i = 0; i < fields.Count; i++)
                        if (fields[i].Set is { } set && !MapPart.Same([part.Values[i]], [part.Original[i]]))
                            set(items[part.Index], part.Values[i]);
                HashSet<T> left = new(gone.Select(part => items[part.Index]), ReferenceEqualityComparer.Instance);
                if (left.Count > 0)
                    remove(ymap, left);
            };
        }
    }
}
