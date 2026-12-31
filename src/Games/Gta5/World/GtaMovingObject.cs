using FiveFury.Ytyp;

namespace HikariHopper.Games.Gta5.World;

/// <summary>An object the game animates by itself wherever it's placed, and the clip dictionary (.ycd) it does it from.</summary>
/// <param name="Name">The object's name's hash, which its clips are found by.</param>
/// <param name="Bones">Whether its bones move: only scripts move those of the ones whose archetypes don't start them.</param>
/// <param name="Textures">Whether its materials' textures do.</param>
internal readonly record struct GtaMovingObject(uint Name, uint Clips, bool Bones, bool Textures)
{
    /// <summary>What an archetype says of it; null for one that stays still.</summary>
    public static GtaMovingObject? Of(BaseArchetypeDef archetype)
    {
        bool bones = (archetype.Flags & ArchetypeFlags.AutostartAnim) != 0, textures = (archetype.Flags & ArchetypeFlags.HasUvAnim) != 0;
        return archetype.ClipDictionary.Value != 0 && (bones || textures) ? new GtaMovingObject(archetype.Name.Value, archetype.ClipDictionary.Value, bones, textures) : null;
    }
}
