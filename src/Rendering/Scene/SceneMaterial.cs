using HikariHopper.Textures;

namespace HikariHopper.Rendering;

/// <summary>
/// A material a model's surfaces are drawn with, as every view reads it: its shader's name, how it blends, the textures
/// it binds and those it names that weren't found. Each game's is its own (GTA V's SurfaceMaterial, Red Dead
/// Redemption 2's Rdr2SurfaceMaterial), drawn with that game's families (MaterialFamily).
/// </summary>
internal abstract class SceneMaterial
{
    /// <summary>
    /// The bytes the largest of any game's materials' values take (RDR2's), which a world's asset is charged for each of
    /// its materials before they're up.
    /// </summary>
    internal const int LargestUniformBytes = 560;

    /// <summary>Its shader's name.</summary>
    public string Shader { get; protected init; } = "";

    public AlphaMode AlphaMode { get; protected init; }

    /// <summary>A decal: drawn over the surface it sits on, without writing depth.</summary>
    public bool Decal { get; protected init; }

    /// <summary>
    /// A _geomnightonly shader's geometry, which the game's vertex programs collapse by day: it's there only while the
    /// night's emissives are on at all.
    /// </summary>
    public bool NightOnly { get; protected init; }

    /// <summary>A decal drawn multiplied over what it lies on (GTA V's normal-only decals).</summary>
    public virtual bool Modulates => false;

    /// <summary>Textures the material names that neither the drawable nor its dictionaries hold.</summary>
    public IReadOnlyList<string> MissingTextures { get; protected init; } = [];

    /// <summary>The textures its group binds: what a world puts up before it draws the material.</summary>
    internal abstract IEnumerable<DictionaryTexture?> BoundTextures();

    /// <summary>Whether a world draws it (GTA V's water foams and spec-only decals it doesn't).</summary>
    internal virtual bool DrawnInWorld => true;

    /// <summary>
    /// What a game's plain textured program draws it with where a GPU can't draw it its own way (RDR2's, on one that can't
    /// bind its slots): its colour and bump maps, and whether its colour was named but not found; null for none.
    /// </summary>
    internal virtual PlainTextures? Plain => null;
}

/// <summary>A material's colour and bump maps, and whether its colour map was named but not found.</summary>
internal readonly record struct PlainTextures(DictionaryTexture? Colour, DictionaryTexture? Bump, bool ColourMissing);
