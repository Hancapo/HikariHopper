using System.Numerics;
using CommonFury.Hashing;
using CommonFury.Numerics;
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
                    new("GPS On", (uint)YmapMloInstanceFlags.GpsOn, "The GPS finds ways through it.", "INSTANCE_MLO_GPS_ON"),
                    new("Cap Contents Alpha", (uint)YmapMloInstanceFlags.CapContentsAlpha, "What’s in it is never more solid than the interior as it fades.", "INSTANCE_MLO_CAP_CONTENTS_ALPHA"),
                    new("Short Fade", (uint)YmapMloInstanceFlags.ShortFade, "It fades in and out over a shorter distance.", "INSTANCE_MLO_SHORT_FADE"),
                    new("Special Behaviour 1", (uint)YmapMloInstanceFlags.SpecialBehaviour1, "", "INSTANCE_MLO_SPECIAL_BEHAVIOUR_1"),
                    new("Special Behaviour 2", (uint)YmapMloInstanceFlags.SpecialBehaviour2, "", "INSTANCE_MLO_SPECIAL_BEHAVIOUR_2"),
                    new("Special Behaviour 3", (uint)YmapMloInstanceFlags.SpecialBehaviour3, "", "INSTANCE_MLO_SPECIAL_BEHAVIOUR_3"),
                ],
            }, mlo => (uint)mlo.MloFlags, (mlo, value) => mlo.MloFlags = (YmapMloInstanceFlags)(uint)value),
        ])
        {
            InteriorOf = values => new MapInterior((uint)values[0], (Vector3)values[2], (Quaternion)values[3], (float)values[4], (IReadOnlyList<uint>)values[8]),
            Stays = mlo => mlo.Parent.Kind == EntityParentKind.None ? null : "a low-detail model stands in for it from afar",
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
            BoxOf = values => new((Vector3)values[6], (Vector3)values[7]),
            Count = batch => batch.Instances.Count,
        };

    private static readonly Kind<CarGenerator> Cars =
        new(MapContent.CarGenerators, ymap => ymap.CarGenerators, (ymap, gone) => ymap.CarGenerators.RemoveAll(gone.Contains),
        [
            new(new("Car Model", PartFieldKind.Name) { Section = "CAR GENERATOR", Optional = true, Tip = "The vehicle it makes; none for any of its group’s." }, car => car.CarModel.Value, (car, value) => car.CarModel = new Hash32((uint)value)),
            new(new("Pop Group", PartFieldKind.Name) { Optional = true, Tip = "The group of vehicles it makes one of." }, car => car.PopGroup.Value, (car, value) => car.PopGroup = new Hash32((uint)value)),
            new(new("Position", PartFieldKind.Vector) { Step = .05f }, car => car.Position, (car, value) => car.Position = (Vector3)value),
            // Which way it faces, whose length is the space's.
            new(new("Heading", PartFieldKind.Number) { Unit = "°", Limits = (-360, 360), Step = .5f }, car => Degrees(car.Orientation), (car, value) => car.Orientation = Facing((float)value, car.Orientation.Length() is > 0 and var length ? length : 1)),
            new(new("Length", PartFieldKind.Number) { Unit = " m", Limits = (.1f, 50), Step = .05f }, car => car.Orientation.Length(), (car, value) => car.Orientation = Facing(Degrees(car.Orientation), (float)value)),
            new(new("Width", PartFieldKind.Number) { Unit = " m", Limits = (.1f, 50), Step = .05f }, car => car.PerpendicularLength, (car, value) => car.PerpendicularLength = (float)value),
            new(new("Creation Rule", PartFieldKind.Choice)
            {
                Section = "VEHICLE",
                Choices = ["All", "Only Sports", "No Sports", "Only Big", "No Big", "Only Bikes", "No Bikes", "Only Delivery", "No Delivery", "Boats", "Only Poor", "No Poor", "Can Be Broken Down"],
            }, car => (uint)car.CreationRule, (car, value) => car.CreationRule = (CarCreationRule)(uint)value),
            new(new("Livery", PartFieldKind.Number) { Limits = (-1, 127), Step = .1f, Tip = "-1 for any." }, car => (float)car.Livery, (car, value) => car.Livery = (sbyte)MathF.Round((float)value)),
            new(Colour(1), car => (float)car.BodyColorRemap1, (car, value) => car.BodyColorRemap1 = (int)MathF.Round((float)value)),
            new(Colour(2), car => (float)car.BodyColorRemap2, (car, value) => car.BodyColorRemap2 = (int)MathF.Round((float)value)),
            new(Colour(3), car => (float)car.BodyColorRemap3, (car, value) => car.BodyColorRemap3 = (int)MathF.Round((float)value)),
            new(Colour(4), car => (float)car.BodyColorRemap4, (car, value) => car.BodyColorRemap4 = (int)MathF.Round((float)value)),
            new(new("Flags", PartFieldKind.Flags)
            {
                Flags =
                [
                    Flag("Force Spawn", CarGeneratorFlags.ForceSpawn, "CARGEN_FORCESPAWN", "It always makes one."), Flag("Ignore Density", CarGeneratorFlags.IgnoreDensity, "CARGEN_IGNORE_DENSITY", "It makes one however few cars are parked at that hour."),
                    Flag("Police", CarGeneratorFlags.Police, "CARGEN_POLICE"), Flag("Firetruck", CarGeneratorFlags.Firetruck, "CARGEN_FIRETRUCK"), Flag("Ambulance", CarGeneratorFlags.Ambulance, "CARGEN_AMBULANCE"),
                    Flag("During Day", CarGeneratorFlags.DuringDay, "CARGEN_DURING_DAY"), Flag("At Night", CarGeneratorFlags.AtNight, "CARGEN_AT_NIGHT"),
                    Flag("Align Left", CarGeneratorFlags.AlignLeft, "CARGEN_ALIGN_LEFT"), Flag("Align Right", CarGeneratorFlags.AlignRight, "CARGEN_ALIGN_RIGHT"),
                    Flag("Single Player", CarGeneratorFlags.SinglePlayer, "CARGEN_SINGLE_PLAYER"), Flag("Network Player", CarGeneratorFlags.NetworkPlayer, "CARGEN_NETWORK_PLAYER"),
                    Flag("Low Priority", CarGeneratorFlags.LowPriority, "CARGEN_LOWPRIORITY"), Flag("Prevent Entry", CarGeneratorFlags.PreventEntry, "CARGEN_PREVENT_ENTRY", "The vehicle can’t be got into."),
                ],
            }, car => (uint)car.Flags & 0x0FFFFFFF, (car, value) => car.Flags = (CarGeneratorFlags)((uint)value & 0x0FFFFFFF | (uint)car.Flags & 0xF0000000)),
        ])
        {
            Title = (_, index) => $"Vehicle {index + 1}",
            BoxOf = values => MapBox.Around((Vector3)values[2], MathF.Max(MathF.Max((float)values[4], (float)values[5]) / 2, 1)),
        };

    private static readonly Kind<PropInstanceBatch> Props =
        new(MapContent.PropBatches, ymap => ymap.InstancedData.Props, (ymap, gone) => ymap.InstancedData.Props.RemoveAll(gone.Contains),
        [
            new(new("Archetype", PartFieldKind.Name) { Section = "PROP BATCH" }, batch => batch.ArchetypeName.Value, (batch, value) => batch.ArchetypeName = new Hash32((uint)value)),
            new(new("LOD Distance", PartFieldKind.Number) { Unit = " m", Limits = (0, 8191), Tip = "How far it’s seen from." }, batch => (float)batch.LodDistance, (batch, value) => batch.LodDistance = (uint)MathF.Round((float)value)),
            new(new("Min", PartFieldKind.Vector) { Section = "BOUNDS", Fixed = true }, batch => batch.Bounds.Minimum, null),
            new(new("Max", PartFieldKind.Vector) { Fixed = true }, batch => batch.Bounds.Maximum, null),
        ])
        {
            BoxOf = values => new((Vector3)values[2], (Vector3)values[3]),
            Count = batch => batch.Instances.Count,
        };

    // A LOD light's place and colour are in another map, at the same place among its lights: neither can lose one.
    private const string Paired = "another map has the rest of each light, in the same order";

    private static readonly Kind<LodLight> Lights =
        new(MapContent.LodLights, ymap => ymap.LodLights.Lights, (ymap, gone) => ymap.LodLights.Lights.RemoveAll(gone.Contains),
        [
            new(new("Type", PartFieldKind.Choice) { Section = "LOD LIGHT", Choices = ["Unknown", "Point", "Spot", "Capsule"] }, light => (uint)light.Type switch { 1 => 1u, 2 => 2u, 4 => 3u, _ => 0u },
                (light, value) => light.Type = (uint)value switch { 1 => LodLightType.Point, 2 => LodLightType.Spot, 3 => LodLightType.Capsule, _ => light.Type }),
            new(new("Direction", PartFieldKind.Vector) { Step = .01f, Limits = (-1, 1) }, light => light.Direction, (light, value) => light.Direction = (Vector3)value),
            new(new("Falloff", PartFieldKind.Number) { Unit = " m", Limits = (0, 1000), Step = .1f, Tip = "How far it reaches." }, light => light.Falloff, (light, value) => light.Falloff = (float)value),
            new(new("Falloff Exponent", PartFieldKind.Number) { Limits = (0, 256), Step = .1f }, light => light.FalloffExponent, (light, value) => light.FalloffExponent = (float)value),
            new(new("Inner Angle", PartFieldKind.Number) { Unit = "°", Limits = (0, 180), Step = .5f }, light => light.ConeInnerAngleDegrees, (light, value) => light.ConeInnerAngleDegrees = (float)value),
            new(new("Outer Angle", PartFieldKind.Number) { Unit = "°", Limits = (0, 180), Step = .5f, Tip = "Of a capsule, how long it is." }, light => light.ConeOuterAngleDegrees, (light, value) => light.ConeOuterAngleDegrees = (float)value),
            new(new("Corona Intensity", PartFieldKind.Number) { Limits = (0, 32), Step = .05f }, light => light.CoronaIntensityValue, (light, value) => light.CoronaIntensityValue = (float)value),
            new(new("Hash", PartFieldKind.Whole) { Tip = "The light it stands in for from afar, by its entity’s place and its number in it." }, light => light.Hash.Value, (light, value) => light.Hash = new Hash32((uint)value)),
            new(new("Time Flags", PartFieldKind.Whole) { Tip = "The hours it’s on, a bit for each from midnight." }, light => light.TimeFlags, (light, value) => light.TimeFlags = (uint)value & 0xFFFFFF),
            new(new("Flags", PartFieldKind.Flags)
            {
                Flags = [new("Street Light", 1u << 24, "", "bIsStreetLight"), new("Corona Only", 1u << 25, "It’s seen, but lights nothing.", "bIsCoronaOnly"), new("Don’t Use in Cutscene", 1u << 31, "", "bDontUseInCutscene")],
            }, light => light.TimeAndStateFlags & 0x83000000, (light, value) => light.TimeAndStateFlags = light.TimeAndStateFlags & ~0x83000000 | (uint)value & 0x83000000),
        ])
        {
            Title = (light, index) => $"{(Enum.IsDefined(light.Type) ? light.Type : "Light")} {index + 1}",
            Stays = _ => Paired,
        };

    private static readonly Kind<DistantLodLight> FarLights =
        new(MapContent.DistantLodLights, ymap => ymap.DistantLights.Lights, (ymap, gone) => ymap.DistantLights.Lights.RemoveAll(gone.Contains),
        [
            new(new("Position", PartFieldKind.Vector) { Section = "DISTANT LOD LIGHT", Step = .05f }, light => light.Position, (light, value) => light.Position = (Vector3)value),
            new(new("Colour", PartFieldKind.Vector) { Letters = ["R", "G", "B"], Limits = (0, 255) }, light => new Vector3(light.Color.Color.R, light.Color.Color.G, light.Color.Color.B), (light, value) =>
            {
                Vector3 colour = Vector3.Clamp((Vector3)value, Vector3.Zero, new Vector3(255));
                light.Color = light.Color with { Color = new((byte)MathF.Round(colour.X), (byte)MathF.Round(colour.Y), (byte)MathF.Round(colour.Z)) };
            }),
            new(new("Intensity", PartFieldKind.Number) { Limits = (0, 255), Slides = true }, light => (float)light.Color.Intensity, (light, value) => light.Color = light.Color with { Intensity = (byte)MathF.Round((float)value) }),
        ])
        {
            Title = (_, index) => $"Light {index + 1}",
            BoxOf = values => MapBox.Around((Vector3)values[0], 1),
            Stays = _ => Paired,
        };

    private static readonly Kind<TimeCycleModifier> Modifiers =
        new(MapContent.TimecycleModifiers, ymap => ymap.TimeCycleModifiers, (ymap, gone) => ymap.TimeCycleModifiers.RemoveAll(gone.Contains),
        [
            new(new("Name", PartFieldKind.Name) { Section = "TIMECYCLE MODIFIER" }, modifier => modifier.Name.Value, (modifier, value) => modifier.Name = new Hash32((uint)value)),
            new(new("Percentage", PartFieldKind.Number) { Unit = " %", Limits = (0, 100), Slides = true, Step = .5f, Tip = "How much of it there is in the middle of its box." }, modifier => modifier.Percentage, (modifier, value) => modifier.Percentage = (float)value),
            new(new("Range", PartFieldKind.Number) { Unit = " m", Limits = (0, 10000), Step = .5f, Tip = "How far outside its box it takes to fade away." }, modifier => modifier.Range, (modifier, value) => modifier.Range = (float)value),
            new(new("Start Hour", PartFieldKind.Number) { Limits = (0, 24), Step = .1f }, modifier => (float)modifier.StartHour, (modifier, value) => modifier.StartHour = (uint)MathF.Round((float)value)),
            new(new("End Hour", PartFieldKind.Number) { Limits = (0, 24), Step = .1f }, modifier => (float)modifier.EndHour, (modifier, value) => modifier.EndHour = (uint)MathF.Round((float)value)),
            new(new("Min", PartFieldKind.Vector) { Section = "BOUNDS", Step = .1f }, modifier => modifier.Bounds.Minimum, (modifier, value) => modifier.Bounds = new((Vector3)value, Vector3.Max((Vector3)value, modifier.Bounds.Maximum))),
            new(new("Max", PartFieldKind.Vector) { Step = .1f }, modifier => modifier.Bounds.Maximum, (modifier, value) => modifier.Bounds = new(Vector3.Min(modifier.Bounds.Minimum, (Vector3)value), (Vector3)value)),
        ])
        {
            BoxOf = values => new((Vector3)values[5], (Vector3)values[6]),
            // One corner dragged past the other is the other.
            Allowed = values => [.. values.Take(5), Vector3.Min((Vector3)values[5], (Vector3)values[6]), Vector3.Max((Vector3)values[5], (Vector3)values[6])],
        };

    private static readonly Kind<BoxOccluder> Boxes =
        new(MapContent.BoxOccluders, ymap => ymap.BoxOccluders, (ymap, gone) => ymap.BoxOccluders.RemoveAll(gone.Contains),
        [
            new(new("Position", PartFieldKind.Vector) { Section = "BOX OCCLUDER", Step = .25f, Tip = "To a quarter of a metre, as its size is." }, box => box.Position, (box, value) => Stand(box, (Vector3)value, box.Size, Turn(box))),
            new(new("Size", PartFieldKind.Vector) { Step = .25f, Limits = (0, 8000) }, box => box.Size, (box, value) => Stand(box, box.Position, (Vector3)value, Turn(box))),
            new(new("Rotation Z", PartFieldKind.Number) { Unit = "°", Limits = (-360, 360), Step = .5f }, box => Turn(box), (box, value) => Stand(box, box.Position, box.Size, (float)value)),
        ])
        {
            Title = (_, index) => $"Box {index + 1}",
            BoxOf = values => Occluded((Vector3)values[0], (Vector3)values[1], (float)values[2]),
        };

    private static readonly Kind<OccludeModel> Models =
        new(MapContent.OccludeModels, ymap => ymap.OccludeModels, (ymap, gone) => ymap.OccludeModels.RemoveAll(gone.Contains),
        [
            new(new("Min", PartFieldKind.Vector) { Section = "BOUNDS", Fixed = true }, model => model.Bounds.Minimum, null),
            new(new("Max", PartFieldKind.Vector) { Fixed = true }, model => model.Bounds.Maximum, null),
            new(new("Flags", PartFieldKind.Flags) { Flags = [new("Water Only", (uint)OccludeModelFlags.WaterOnly, "It hides only water.", "FLAG_WATER_ONLY")] }, model => (uint)model.Flags, (model, value) => model.Flags = (OccludeModelFlags)(uint)value),
        ])
        {
            Title = (_, index) => $"Model {index + 1}",
            BoxOf = values => new((Vector3)values[0], (Vector3)values[1]),
            Count = model => model.TriangleCount,
        };

    /// <summary>The kinds there are.</summary>
    public static IReadOnlyList<Kind> Kinds { get; } = [Interiors, Cars, Grass, Props, Lights, FarLights, Modifiers, Boxes, Models];

    private static PartField Colour(int number) => new($"Body Colour {number}", PartFieldKind.Number) { Limits = (-1, 255), Step = .1f, Tip = "Of the game’s colours, by number; -1 for any." };

    private static MapFlag Flag(string name, CarGeneratorFlags flag, string exact, string tip = "") => new(name, (uint)flag, tip, exact);

    // The way something faces as a heading: none is along Y, and more turns it to the left.
    private static float Degrees(Vector2 facing) => facing == default ? 0 : MathF.Atan2(-facing.X, facing.Y) * 180 / MathF.PI;

    private static Vector2 Facing(float heading, float length) => new Vector2(-MathF.Sin(heading * MathF.PI / 180), MathF.Cos(heading * MathF.PI / 180)) * length;

    private static float Turn(BoxOccluder box) => MathF.Atan2(box.SinZ, box.CosZ) * 180 / MathF.PI;

    private static void Stand(BoxOccluder box, Vector3 position, Vector3 size, float turn)
    {
        BoxOccluder made = BoxOccluder.FromBox(position, size, turn * MathF.PI / 180);
        (box.CenterX, box.CenterY, box.CenterZ, box.Length, box.Width, box.Height, box.CosZ, box.SinZ) = (made.CenterX, made.CenterY, made.CenterZ, made.Length, made.Width, made.Height, made.CosZ, made.SinZ);
    }

    // The box round one that's turned.
    private static MapBox Occluded(Vector3 position, Vector3 size, float turn)
    {
        (float sin, float cos) = MathF.SinCos(turn * MathF.PI / 180);
        (sin, cos) = (MathF.Abs(sin), MathF.Abs(cos));
        var half = new Vector3(size.X * cos + size.Y * sin, size.X * sin + size.Y * cos, size.Z) / 2;
        return new(position - half, position + half);
    }

    /// <summary>A batch of grass as its fields now are, without its plants.</summary>
    public static GrassInstanceBatch Batch(MapPart part)
    {
        var batch = new GrassInstanceBatch { Bounds = new((Vector3)part.Values[6], (Vector3)part.Values[7]) };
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

        /// <summary>Values as the file would have those that change: a whole number rounded, a box's size to a quarter of a metre.</summary>
        public abstract IReadOnlyList<object> Kept(IReadOnlyList<object> before, IReadOnlyList<object> values);

        /// <summary>Takes note of those a YMAP has, to change them once it may have others or in another order.</summary>
        public abstract Action<IEnumerable<MapPart> /* there */, IEnumerable<MapPart> /* gone */> Writing(Ymap ymap);
    }

    // A field of a thing: its value, and how it's given another; none for one that's only looked at.
    private sealed record Field<T>(PartField Shape, Func<T, object> Get, Action<T, object>? Set);

    private sealed class Kind<T>(MapContent content, Func<Ymap, IEnumerable<T>> all, Action<Ymap, HashSet<T>> remove, IReadOnlyList<Field<T>> fields) : Kind(content) where T : class, new()
    {
        public override IReadOnlyList<PartField> Fields { get; } = [.. fields.Select(field => field.Shape)];

        public Func<IReadOnlyList<object>, MapInterior>? InteriorOf { get; init; }

        public Func<IReadOnlyList<object>, MapBox>? BoxOf { get; init; }

        /// <summary>What one with no name is called, by its place among them.</summary>
        public Func<T, int, string>? Title { get; init; }

        public Func<T, int>? Count { get; init; }

        public Func<T, string?>? Stays { get; init; }

        /// <summary>Puts values right that can't go together.</summary>
        public Func<IReadOnlyList<object>, IReadOnlyList<object>>? Allowed { get; init; }

        public override IReadOnlyList<object> Kept(IReadOnlyList<object> before, IReadOnlyList<object> values)
        {
            values = Allowed?.Invoke(values) ?? values;
            var item = new T();
            Give(item, values);
            return [.. fields.Select((field, i) => MapPart.Same([values[i]], [before[i]]) ? before[i] : field.Get(item))];
        }

        public override IEnumerable<MapPart> Read(Ymap ymap)
        {
            // By the first of its fields that's a name.
            int named = fields.TakeWhile(field => field.Shape.Kind != PartFieldKind.Name).Count();
            return all(ymap).Select((item, index) => new MapPart(Content, index, [.. fields.Select(field => field.Get(item))], InteriorOf)
            {
                Named = values => Title is not null && named == fields.Count ? 0 : (uint)values[named],
                Title = Title?.Invoke(item, index) ?? "",
                BoxOf = BoxOf,
                Count = Count?.Invoke(item),
                Kept = Stays?.Invoke(item),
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
