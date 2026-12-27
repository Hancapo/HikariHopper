using System.Numerics;
using System.Runtime.InteropServices;
using HikariHopper.Rendering;
using HikariHopper.Textures;
using Witfury.Models;

namespace HikariHopper.Games.Witness;

/// <summary>A mesh's material made ready for its shader (&lt;program&gt;.hlsl after common.hlsl): its values and its textures.</summary>
internal sealed class WitnessMaterial
{
    /// <summary>The bytes of common.hlsl's WitnessParams.</summary>
    internal const int UniformBytes = 9 * 16;

    /// <summary>The texture slots: each of its four layers' colour, normal and blend maps.</summary>
    internal const int Slots = 12;

    // The bits of a material's flags.
    private const uint EntityColour = 1, CastsShadow = 2, UsesLightmap = 4, UpperColourMap = 0x2000, LitAtVertices = 0x8100;

    // Each type's program; the rest are drawn as standard surfaces.
    private static readonly Dictionary<MaterialType, string> ProgramOf = new()
    {
        [MaterialType.Standard] = "standard",
        [MaterialType.Foliage] = "foliage",
        [MaterialType.Vegetation] = "vegetation",
        [MaterialType.Hedge] = "hedge",
        [MaterialType.Blended] = "blended",
        [MaterialType.Blended3] = "blended3",
        [MaterialType.Tinted] = "tinted",
        [MaterialType.Decal] = "decal",
        [MaterialType.Distant] = "distant",
        [MaterialType.DistantFoliage] = "distant_foliage",
        [MaterialType.Cable] = "cable",
        [MaterialType.Cloud] = "cloud",
        [MaterialType.Lake] = "water",
        [MaterialType.Pool] = "pool",
        [MaterialType.Grate] = "grate",
        [MaterialType.Waterfall] = "waterfall",
        [MaterialType.Translucent] = "translucent",
        [MaterialType.FoamDecal] = "foam",
        [MaterialType.Underwater] = "underwater",
        [MaterialType.Laser] = "translucent",
    };

    // What the sea is drawn with, by slot: the island's water map, the waves, its colour, the other waves and their noise.
    private static readonly (int Slot, string Name)[] Sea =
        [(0, "water_map"), (1, "Water01-normal"), (3, "water_color_map"), (4, "Water02-normal"), (6, "Water_noise")];

    internal static IEnumerable<string> Programs { get; } = [.. ProgramOf.Values.Distinct()];

    private WitnessMaterial(MaterialType type, string program)
    {
        Type = type;
        Program = program;
    }

    public MaterialType Type { get; }

    public string Program { get; }

    public byte[] Uniforms { get; } = new byte[UniformBytes];

    public DictionaryTexture?[] Textures { get; } = new DictionaryTexture?[Slots];

    public List<string> MissingTextures { get; } = [];

    /// <summary>Whether the colour map was named but not found.</summary>
    public bool ColourMissing { get; private init; }

    public AlphaMode AlphaMode => Program switch
    {
        "foliage" or "vegetation" or "distant_foliage" or "hedge" or "cloud" or "grate" => AlphaMode.Mask,
        "decal" or "translucent" or "water" or "pool" or "waterfall" or "underwater" or "foam" => AlphaMode.Blend,
        _ => AlphaMode.Opaque,
    };

    /// <summary>Whether it's drawn; the types only the bake or the player's feet see aren't.</summary>
    public bool Drawn => Type is not (MaterialType.Blocker or MaterialType.ShadowOnly or MaterialType.GrassBlocker or MaterialType.Occluder
        or MaterialType.CollisionOnly);

    /// <summary>
    /// How many layers it's drawn as, one over another: more than one for a hedge or moss. The game thins a hedge out with
    /// the distance; here its next level of detail has half of them.
    /// </summary>
    public int Layers(int lod)
    {
        if (Type != MaterialType.Hedge)
            return 1;
        int count = layers == 0 ? 4 : layers < 0 && lod > 0 ? -layers / 2 : Math.Abs(layers);
        return Math.Clamp(count, 2, 16);
    }

    private int layers;

    /// <summary>Whether it's drawn into the sun's shadow.</summary>
    public bool Casts { get; private init; }

    // Whether it takes the colour its entity is given: a plant always does, others when they ask to.
    private static bool TakesColour(MeshMaterial source) => source.Type switch
    {
        MaterialType.Foliage or MaterialType.Vegetation or MaterialType.Cloud or MaterialType.Cable or MaterialType.Pool or MaterialType.Lake or MaterialType.PanelFace or MaterialType.GiantPanel => true,
        MaterialType.Standard or MaterialType.Blended or MaterialType.Hedge or MaterialType.Blended3 or MaterialType.Tinted or MaterialType.Decal
            or MaterialType.Puzzle or MaterialType.FoamDecal or MaterialType.Underwater => (source.Flags & EntityColour) != 0,
        _ => false,
    };

    public static WitnessMaterial From(MeshMaterial source, Func<string, DictionaryTexture?> texture)
    {
        var missing = new List<string>();
        var textures = new DictionaryTexture?[Slots];
        for (int layer = 0; layer < source.Layers.Count && layer < Slots / 3; layer++)
        {
            MaterialLayer names = source.Layers[layer];
            foreach (var (name, slot) in (ReadOnlySpan<(string?, int)>)[(names.Texture, 0), (names.NormalMap, 1), (names.BlendMap, 2)])
                if (name is { Length: > 0 } && (textures[3 * layer + slot] = texture(name)) is null)
                    missing.Add(name);
        }
        if (source.Type is MaterialType.Lake or MaterialType.Pool)
            foreach (var (slot, name) in source.Type == MaterialType.Lake ? Sea : [Sea[1]])
                if ((textures[slot] = texture(name)) is null)
                    missing.Add(name);
        // A waterfall falls into the island's water.
        if (source.Type == MaterialType.Waterfall && (textures[9] = texture("water_color_map")) is null)
            missing.Add("water_color_map");
        string program = ProgramOf.GetValueOrDefault(source.Type, "standard");
        var material = new WitnessMaterial(source.Type, program)
        {
            ColourMissing = textures[0] is null && source.Layers.Count > 0 && source.Layers[0].Texture is { Length: > 0 },
            layers = Math.Clamp(source.Order, -16, 16),
            Casts = source.Type == MaterialType.ShadowOnly || (source.Flags & CastsShadow) != 0
                && program is not ("decal" or "translucent" or "water" or "pool" or "waterfall" or "underwater" or "foam" or "cloud" or "distant" or "distant_foliage")
                && source.Type is not (MaterialType.Blocker or MaterialType.GrassBlocker or MaterialType.Occluder or MaterialType.CollisionOnly),
        };
        textures.CopyTo(material.Textures, 0);
        material.MissingTextures.AddRange(missing);
        Vector4 Average(int layer) => textures[3 * layer] is { } map ? new(WitnessFiles.AverageOf(map), 0) : Vector4.One;
        // The game keeps its own light in tenths, and a plant's colour over its map's mean.
        Vector4 colour = source.Colour with { W = source.Colour.W * 10 };
        if (source.Type == MaterialType.Vegetation)
        {
            Vector4 mean = Average(0);
            colour = new(mean.X > 0 ? colour.X / mean.X : colour.X, mean.Y > 0 ? colour.Y / mean.Y : colour.Y, mean.Z > 0 ? colour.Z / mean.Z : colour.Z, colour.W);
        }
        ReadOnlySpan<Vector4> values =
        [
            colour, source.Specular, source.Foliage, source.Blend, source.Tint,
            new((source.Flags & UsesLightmap) != 0 ? 1 : 0, (source.Flags & LitAtVertices) != 0 && source.Type is MaterialType.Foliage or MaterialType.Vegetation ? 1 : 0,
                (source.Flags & UpperColourMap) != 0 ? 0 : 1, TakesColour(source) ? source.Type == MaterialType.Vegetation ? 2 : 1 : 0),
            Average(0), Average(1), Average(2),
        ];
        MemoryMarshal.AsBytes(values).CopyTo(material.Uniforms);
        return material;
    }
}

/// <summary>A surface of a Witness mesh, drawn with its material.</summary>
internal sealed class WitnessSurface : SceneMaterial
{
    public WitnessSurface(WitnessMaterial material)
    {
        Material = material;
        Shader = material.Type.ToString();
        AlphaMode = material.AlphaMode;
        Decal = material.Program == "decal";
        MissingTextures = material.MissingTextures;
    }

    public WitnessMaterial Material { get; }

    internal override IEnumerable<DictionaryTexture?> BoundTextures() => Material.Textures;
}
