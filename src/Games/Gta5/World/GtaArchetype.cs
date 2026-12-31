using System.Numerics;
using FiveFury.Ytyp;
using HikariHopper.Core;
using HikariHopper.Rendering.World;

namespace HikariHopper.Games.Gta5.World;

/// <summary>What a map's object is, as a YTYP has it: its model, its bounds, how far it's seen from, its flags and its hours.</summary>
internal sealed record GtaArchetype(uint Name, WorldAssetKey Asset, Vector3 Center, float Radius, float Distance, ArchetypeFlags Flags, ArchetypeAssetType Type,
    bool Animated, uint TimeFlags, string Source)
{
    /// <summary>A YTYP's archetype; null for one without a model, which has nothing to draw, and for an interior's (an MLO).</summary>
    public static GtaArchetype? Of(YtypArchetype value, string source)
    {
        if (value is not BaseArchetypeDef archetype || value is MloArchetypeDef || archetype.AssetType is ArchetypeAssetType.Assetless or ArchetypeAssetType.Uninitialized)
            return null;
        uint name = archetype.Name.Value, asset = archetype.AssetName.Value != 0 ? archetype.AssetName.Value : name;
        WorldAssetKey key = archetype.DrawableDictionary.Value != 0 && archetype.AssetType != ArchetypeAssetType.Fragment
            ? new WorldAssetKey(archetype.DrawableDictionary.Value, 4, asset, archetype.TextureDictionary.Value)
            : archetype.AssetType == ArchetypeAssetType.Fragment
                ? new WorldAssetKey(asset, 3, 0, archetype.TextureDictionary.Value)
                : new WorldAssetKey(asset, 2, 0, archetype.TextureDictionary.Value);
        uint hours = archetype is TimeArchetypeDef timed ? (uint)timed.TimeFlags : WorldTimeFlags.AllHours;
        // A tree by its flag, or by the special attribute the flag replaced, which the game still reads as one.
        ArchetypeFlags flags = archetype.SpecialAttribute == ArchetypeSpecialAttribute.TreeDeprecated ? archetype.Flags | ArchetypeFlags.IsTree : archetype.Flags;
        return new GtaArchetype(name, key, archetype.BoundingSphere.Center, archetype.BoundingSphere.Radius, archetype.LodDistance,
            flags, archetype.AssetType, archetype.ClipDictionary.Value != 0 && (archetype.Flags & ArchetypeFlags.HasAnim) != 0, hours, source)
        {
            Moves = WorldMovingObject.Of(name, archetype.ClipDictionary.Value, (ulong)archetype.Flags),
        };
    }

    /// <summary>How the game animates it by itself; null for one that stays still.</summary>
    public WorldMovingObject? Moves { get; init; }

    /// <summary>What an object listed is, which was made of one.</summary>
    public static GtaArchetype Of(WorldObject item) => new(item.Hash, item.Asset, item.Center, item.Radius, item.Distance, (ArchetypeFlags)item.Flags,
        item.FixedSize ? ArchetypeAssetType.Fragment : ArchetypeAssetType.Drawable, item.Animated, item.TimeFlags, item.Source);

    /// <summary>It as an object to place, called by its name.</summary>
    public WorldObject Object(string name) => new(Name, name, Asset, Radius, Source)
    {
        Center = Center,
        Distance = Distance,
        Flags = (ulong)Flags,
        TimeFlags = TimeFlags,
        FixedSize = Type == ArchetypeAssetType.Fragment,
        Animated = Animated,
    };
}
