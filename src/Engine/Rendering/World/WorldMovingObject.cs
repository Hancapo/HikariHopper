namespace HikariHopper.Rendering.World;

/// <summary>
/// An object its game animates by itself wherever it's placed, and the clip dictionary (.ycd) it does it from, as an
/// archetype of GTA V's or Red Dead Redemption 2's has it.
/// </summary>
/// <param name="Name">The object's name's hash, which its clips are found by.</param>
/// <param name="Clips">The dictionary's.</param>
/// <param name="Bones">Whether its bones move: only scripts move those of the ones whose archetypes don't start them.</param>
/// <param name="Textures">Whether its materials' textures do.</param>
internal readonly record struct WorldMovingObject(uint Name, uint Clips, bool Bones, bool Textures)
{
    // The archetype flags that say so, the same in both games: HasUvAnim and AutostartAnim.
    private const ulong MovesTextures = 1 << 10, StartsBones = 1 << 19;

    /// <summary>What an archetype's flags say of it; null for one that stays still.</summary>
    public static WorldMovingObject? Of(uint name, uint clips, ulong flags) => clips != 0 && (flags & (MovesTextures | StartsBones)) != 0
        ? new WorldMovingObject(name, clips, (flags & StartsBones) != 0, (flags & MovesTextures) != 0) : null;

    /// <summary>What of an animation of it plays by itself.</summary>
    public Animation.SceneAnimation Of(Animation.SceneAnimation animation) => animation with { Bones = Bones ? animation.Bones : null, Textures = Textures ? animation.Textures : [] };
}
