using System.Numerics;
using HikariHopper.Textures;

namespace HikariHopper.Games.Gta5.Rendering;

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
    public const int UniformBytes = 96;

    /// <summary>The fountains' and pools' colour where their material has none (water_fountain's FogColor default).</summary>
    public static readonly Vector4 DefaultFountainColour = new(.416f, .6f, .631f, .055f);

    /// <summary>The fog colour: over the whole map by world position (the ocean's), or a river's own on its UVs.</summary>
    public DictionaryTexture? Fog { get; init; }

    public DictionaryTexture? Bump { get; init; }

    /// <summary>The wave bump: the game simulates it; the viewer reads graphics.ytd's waterbump2 as it is.</summary>
    public DictionaryTexture? WaveBump { get; init; }

    public DictionaryTexture? Noise { get; init; }

    /// <summary>The static foam (graphics.ytd's waterfoam); a river's foam's own (its FoamTexture).</summary>
    public DictionaryTexture? Foam { get; init; }

    /// <summary>Whether <see cref="Fog"/> covers the map, <see cref="FogMin"/> to <see cref="FogMax"/>, by world position.</summary>
    public bool WorldFog { get; init; }

    public Vector2 FogMin { get; init; } = new(-4000, -4000);

    public Vector2 FogMax { get; init; } = new(4500, 8000);

    /// <summary>Whether it's the ocean (water.xml's), whose values come from watertune.xml, the weather and the timecycle.</summary>
    public bool Ocean => Kind == GtaWaterKind.Ocean;

    /// <summary>Which of the game's water shaders it's drawn as.</summary>
    public GtaWaterKind Kind { get; init; }

    /// <summary>A river's flow map (its FlowTexture), read on its UVs: which way and how fast its ripples flow.</summary>
    public DictionaryTexture? Flow { get; init; }

    /// <summary>How fast a river's ripples flow along its flow map (RippleSpeed).</summary>
    public float RippleSpeed { get; init; }

    /// <summary>A fountain's or pool's own colour and clarity (FogColor), in place of a fog map.</summary>
    public Vector4 FountainColour { get; init; } = DefaultFountainColour;

    /// <summary>
    /// A shore's foam's values: the water's height under it (WaterHeight), how opaque it grows with its height above
    /// that (HeightOpacity), its foam's offset (WaveOffset) and how far the wet map moves it (WaveMovement).
    /// </summary>
    public Vector4 TerrainFoam { get; init; } = new(0, 10, .25f, 1);

    /// <summary>Whether it's foam drawn over the water (a river's).</summary>
    public bool OverWater => Kind is GtaWaterKind.RiverFoam;

    /// <summary>
    /// Whether it's foam drawn on the ground before the water (the shore's): the game's water_terrainfoam is a decal on
    /// the terrain, so the water over the shore covers it, as it covers the sand.
    /// </summary>
    public bool OnGround => Kind is GtaWaterKind.TerrainFoam;

    /// <summary>
    /// The ocean's values a river's mouth blends towards (water_riverocean, by its vertices' blue): its ripples' scale and
    /// bumpiness, its static bumpiness, its specular falloff and the sunlight back out of it.
    /// </summary>
    public float OceanRippleScale { get; init; } = .04f;

    public float OceanBumpiness { get; init; } = .341f;

    public float OceanStaticBumpiness { get; init; } = .25f;

    public float OceanSpecularFalloff { get; init; } = 1118;

    public float OceanFogPierce { get; init; } = 1.1f;

    /// <summary>
    /// Whether it's a water.xml quad drawn as a fine grid near the camera (a triangle's cut along its diagonal), which
    /// leaves the waves' square to it.
    /// </summary>
    public bool Tessellated { get; init; }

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
    public IEnumerable<DictionaryTexture?> Textures => [Fog, Bump, WaveBump, Noise, Foam, Flow];

    /// <summary>Gta5/water.wgsl's Water uniform.</summary>
    public float[] Uniforms() =>
    [
        FogMin.X, FogMin.Y, FogMax.X, FogMax.Y,
        Bumpiness, SpecularIntensity, SpecularFalloff, FoamScale,
        WorldFog ? 1 : 0, RippleScale, StaticBumpiness, FogPierce,
        (float)Kind, RippleSpeed, OceanStaticBumpiness, Tessellated ? 1 : 0,
        OceanBumpiness, OceanRippleScale, OceanSpecularFalloff, OceanFogPierce,
        .. (Kind == GtaWaterKind.TerrainFoam ? new[] { TerrainFoam.X, TerrainFoam.Y, TerrainFoam.Z, TerrainFoam.W }
            : [FountainColour.X, FountainColour.Y, FountainColour.Z, FountainColour.W]),
    ];

    /// <summary>The kind of water a water shader draws.</summary>
    public static GtaWaterKind KindOf(string shader) => shader.ToLowerInvariant() switch
    {
        var name when name.StartsWith("water_riverocean", StringComparison.Ordinal) => GtaWaterKind.RiverOcean,
        var name when name.StartsWith("water_rivershallow", StringComparison.Ordinal) => GtaWaterKind.RiverShallow,
        var name when name.StartsWith("water_fountain", StringComparison.Ordinal) || name.StartsWith("water_poolenv", StringComparison.Ordinal) => GtaWaterKind.Fountain,
        var name when name.StartsWith("water_riverfoam", StringComparison.Ordinal) => GtaWaterKind.RiverFoam,
        var name when name.StartsWith("water_terrainfoam", StringComparison.Ordinal) => GtaWaterKind.TerrainFoam,
        _ => GtaWaterKind.River,
    };
}

/// <summary>Which of GTA V's water shaders a water is drawn as, as Gta5/water.wgsl tells them apart.</summary>
internal enum GtaWaterKind
{
    /// <summary>water.xml's ocean, lakes and pools (water.fx).</summary>
    Ocean,

    /// <summary>water_river, water_riverlod and water_shallow: ripples flowing along a flow map.</summary>
    River,

    /// <summary>water_riverocean: a river's ripples blending into the ocean's by its vertices' blue.</summary>
    RiverOcean,

    /// <summary>water_rivershallow: shallow flowing ripples blending into the ocean's.</summary>
    RiverShallow,

    /// <summary>water_fountain and water_poolenv: a colour of their own and still ripples.</summary>
    Fountain,

    /// <summary>water_riverfoam: foam along a river, its own texture scrolling with the river, lit, over the water.</summary>
    RiverFoam,

    /// <summary>water_terrainfoam: foam on the shore where the waves foam, drawn on the ground before the water.</summary>
    TerrainFoam,
}
