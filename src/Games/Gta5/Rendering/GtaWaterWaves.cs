using System.Numerics;
using HikariHopper.Core;
using HikariHopper.Textures;
using HikariHopper.Games.Gta5.Files;

namespace HikariHopper.Games.Gta5.Rendering;

/// <summary>
/// A GTA V water quad on the map (water.xml's): its rectangle (min x, min y, max x, max y), height and corners' alphas;
/// and, for a triangle, the rectangle's diagonal it's cut along (its slope and offset, y = slope x + offset) and the side
/// it keeps (1, the west of it; 2, the east), none for a rectangle.
/// </summary>
internal sealed record GtaWaterQuad(Vector4 Rectangle, float Height, Vector4 Alphas, Vector3 Diagonal = default);

/// <summary>Where GTA V's water calms down (water.xml's calming quads): a rectangle, and what's kept of the velocity a second.</summary>
internal sealed record GtaCalmingQuad(Vector4 Rectangle, float Dampening);

/// <summary>Where GTA V drives waves onto the shore (water.xml's wave quads): a rectangle, how high, and which way.</summary>
internal sealed record GtaWaveQuad(Vector4 Rectangle, float Amplitude, Vector2 Direction);

/// <summary>
/// What GTA V's water waves are simulated with (GtaLighting.WaterWaves.cs): graphics.ytd's ocean and shore wave
/// textures, the weather's waves, and water.xml's calming and wave quads.
/// </summary>
internal sealed record GtaWaterWaves(DictionaryTexture? OceanWaves, DictionaryTexture? ShoreWaves, GameWeatherWater Weather,
    IReadOnlyList<GtaCalmingQuad> Calming, IReadOnlyList<GtaWaveQuad> Waves);
