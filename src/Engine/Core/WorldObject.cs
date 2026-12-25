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
internal sealed record WorldObject(uint Hash, string Name, WorldAssetKey Asset, float Radius);
