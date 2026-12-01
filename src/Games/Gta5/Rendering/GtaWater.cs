using System.Numerics;
using FiveFury.Textures;

namespace HikariHopper.Rendering;

/// <summary>
/// GTA V's water as Gta5/water.wgsl shades it, a port of water.fxc's PS_WaterSinglePass: the textures the game binds
/// (graphics.ytd's waterfog, waterbump, waterbump2, waternoise and waterfoam; a river's own fog texture, read on its UVs)
/// and the values it tunes it with. The ocean's come from watertune.xml (its ripples' scale, specular falloff, foam
/// scale and how much sunlight comes back out of it) and the weather (its ripples' bumpiness by the wind, and its static
/// bumpiness), with the timecycle's specular intensity; a water shader's drawables have their own.
/// </summary>
internal sealed record GtaWater
{
    /// <summary>The bytes of Gta5/water.wgsl's Water uniform.</summary>
    public const int UniformBytes = 64;

    /// <summary>The fog colour: over the whole map by world position (the ocean's), or a river's own on its UVs.</summary>
    public Texture? Fog { get; init; }

    public Texture? Bump { get; init; }

    /// <summary>The wave bump: the game simulates it; the viewer reads graphics.ytd's waterbump2 as it is.</summary>
    public Texture? WaveBump { get; init; }

    public Texture? Noise { get; init; }

    public Texture? Foam { get; init; }

    /// <summary>Whether <see cref="Fog"/> covers the map, <see cref="FogMin"/> to <see cref="FogMax"/>, by world position.</summary>
    public bool WorldFog { get; init; }

    public Vector2 FogMin { get; init; } = new(-4000, -4000);

    public Vector2 FogMax { get; init; } = new(4500, 8000);

    /// <summary>Whether it's the ocean (water.xml's), whose values come from watertune.xml, the weather and the timecycle.</summary>
    public bool Ocean { get; init; }

    /// <summary>The ripple bump's tiling, per metre.</summary>
    public float RippleScale { get; init; } = .04f;

    /// <summary>How much the ripples bend the surface: the ocean's by the weather's wind, a drawable's its own.</summary>
    public float Bumpiness { get; init; } = .356f;

    /// <summary>How much the two drifting static bumps bend the ocean (the weather's OceanBumpiness); none on a drawable.</summary>
    public float StaticBumpiness { get; init; }

    /// <summary>How much sunlight comes back out through the water (watertune.xml's FogPierceIntensity): the ocean's alone.</summary>
    public float FogPierce { get; init; }

    public float SpecularIntensity { get; init; } = 1;

    public float SpecularFalloff { get; init; } = 1118;

    public float FoamScale { get; init; } = .05f;

    /// <summary>The textures it binds, for putting them up first.</summary>
    public IEnumerable<Texture?> Textures => [Fog, Bump, WaveBump, Noise, Foam];

    /// <summary>Gta5/water.wgsl's Water uniform.</summary>
    public float[] Uniforms() =>
    [
        FogMin.X, FogMin.Y, FogMax.X, FogMax.Y,
        Bumpiness, SpecularIntensity, SpecularFalloff, FoamScale,
        WorldFog ? 1 : 0, RippleScale, StaticBumpiness, FogPierce,
        Ocean ? 1 : 0, 0, 0, 0,
    ];
}
