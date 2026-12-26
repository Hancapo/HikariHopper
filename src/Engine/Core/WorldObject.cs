using System.Numerics;
using HikariHopper.Rendering.World;

namespace HikariHopper.Core;

/// <summary>
/// An object a game's maps can place, whether any does or not: GTA V's archetypes, but its interiors
/// and the models its tools made for the distance.
/// </summary>
/// <param name="Hash">What a map names it by.</param>
/// <param name="Name">Its name, in lower case.</param>
/// <param name="Asset">What it's drawn with; several objects can share one.</param>
/// <param name="Radius">Its bounding sphere's, in metres.</param>
/// <param name="Source">The path of the file that defines it, as the game mounts it (GTA V's YTYP).</param>
internal sealed record WorldObject(uint Hash, string Name, WorldAssetKey Asset, float Radius, string Source = "")
{
    /// <summary>The name of the file that defines it.</summary>
    public string File => Path.GetFileName(Source);

    /// <summary>Its bounding sphere's centre, in its own space.</summary>
    public Vector3 Center { get; init; }

    /// <summary>How far away it's seen from, in metres, where a map doesn't say.</summary>
    public float Distance { get; init; } = 100;

    /// <summary>Its archetype's flags, as <see cref="WorldLodNode.ArchetypeFlags"/> has them.</summary>
    public ulong Flags { get; init; }

    /// <summary>The hours it's there, as <see cref="WorldLodNode.TimeFlags"/> has them.</summary>
    public uint TimeFlags { get; init; } = WorldTimeFlags.AllHours;

    /// <summary>Whether the game keeps it at its own size, whatever scale a map gives it (GTA V's fragments).</summary>
    public bool FixedSize { get; init; }

    /// <summary>Whether it's played an animation, which changes how a map's rotation of it is read.</summary>
    public bool Animated { get; init; }
}
