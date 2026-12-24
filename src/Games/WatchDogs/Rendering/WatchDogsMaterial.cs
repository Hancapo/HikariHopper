using System.Numerics;
using System.Globalization;
using System.Runtime.InteropServices;
using DogsFury.Materials;
using Texture = HikariHopper.Textures.DictionaryTexture;

using HikariHopper.Rendering;

namespace HikariHopper.Games.WatchDogs;

/// <summary>
/// A Watch Dogs material made ready for its type's ported shader: common.wgsl followed by
/// &lt;type&gt;.wgsl. Its constants are the ones the game's meta\mesh_&lt;type&gt;.fx reads, filled by the
/// type's mapping (Rendering/WatchDogs/*.cs) from the material file's values, which the game's toolchain stores as the
/// shader takes them (SpecularPower's z is its x over 8192 in every shipped DriverGeneric), and, for one the file lacks,
/// from its descriptor's default with the descriptor's op_ transform; and its textures, each read sRGB or linear by its
/// texture profile.
/// </summary>
/// <remarks>
/// The game chooses a shader's variation in code that isn't in its files. Each mapping takes it from what the
/// descriptor's own interface says each value means, and leaves out the variation of a texture named but not found.
/// </remarks>
internal sealed class WatchDogsMaterial
{
    /// <summary>The bytes of common.wgsl's WdParams: 32 vec4f.</summary>
    public const int UniformBytes = 32 * 16;

    /// <summary>The texture slots, bound at slot + 2. Terrain needs three atlases and four diffuse/normal pairs.</summary>
    public const int Slots = 11;
    public const int LightBinding = Slots + 2;

    internal WatchDogsMaterial(string type) => Type = type;

    /// <summary>The material's descriptor name, which picks its shader (&lt;type&gt;.wgsl).</summary>
    public string Type { get; }

    public byte[] Uniforms { get; } = new byte[UniformBytes];
    public Texture?[] Textures { get; } = new Texture?[Slots];

    /// <summary>Whether each slot's texture is read through an sRGB view, by its texture profile's colour space.</summary>
    public bool[] Srgb { get; } = new bool[Slots];

    /// <summary>The slot that shows the missing-texture checkerboard when its texture is named but not found: the colour's.</summary>
    public int ColourSlot { get; internal set; }

    /// <summary>The textures the material names that weren't found.</summary>
    public List<string> MissingTextures { get; } = [];

    /// <summary>Drawn from both sides.</summary>
    public bool DoubleSided { get; internal set; }

    /// <summary>Blended over what is behind it by its alpha: a decal (GBUFFER_BLENDED), glass, a forward-drawn effect.</summary>
    public bool Blended { get; internal set; }

    /// <summary>Blended by adding its colour to what is behind it (with <see cref="Blended"/>).</summary>
    public bool Additive { get; internal set; }

    /// <summary>
    /// How far its vertices are pulled towards the camera: a distance, plus a share of their distance from it (in
    /// common.wgsl's vertex stage). Nought for most; WindowLight's against z-fighting with its building.
    /// </summary>
    public (float Distance, float PerDistance) CameraPull { get; internal set; }

    /// <summary>
    /// Whether its type's vertex stage builds its shape from the stored mesh (DriverWire's wire from its template): the
    /// viewer's sun shadow, which draws meshes as stored, leaves it out.
    /// </summary>
    public bool ShapedInVertexStage { get; internal set; }

    /// <summary>Cut out by its alpha (ALPHA_TEST).</summary>
    public bool AlphaTest { get; internal set; }

    /// <summary>The variation's features, as the shader's defines name them, for diagnostics.</summary>
    public List<string> Defines { get; } = [];

    /// <summary>The material types with a ported shader.</summary>
    public static IEnumerable<string> Types => WatchDogsMaterialTypes.Fills.Keys;

    /// <summary>The material ready for its type's shader; null for a type not ported yet.</summary>
    /// <param name="loadTexture">Loads a texture by path, with its profile's colour space (true for sRGB); null when it isn't found.</param>
    /// <param name="meshBounds">The box of the model it's on, which the engine gives some vertex stages (Mesh_BoundingBoxMin and Max).</param>
    /// <param name="decal">The mesh is a road marking, blended whatever its material stores.</param>
    public static WatchDogsMaterial? From(MaterialFile file, MaterialDescriptor? descriptor, Func<string, (Texture Texture, bool Srgb)?> loadTexture,
        (Vector3 Min, Vector3 Max) meshBounds = default, bool decal = false)
    {
        if (!WatchDogsMaterialTypes.Fills.TryGetValue(file.Type, out var fill))
            return null;
        var material = new WatchDogsMaterial(file.Type);
        var reader = new WatchDogsMaterialReader(file, descriptor, loadTexture, material) { MeshBounds = meshBounds };
        fill(reader);
        if (decal && file.Type == "DriverGeneric")
            material.Blended = true;
        reader.Finish();
        return material;
    }
}

/// <summary>
/// What a type's mapping reads a material with: its values as stored, else its descriptor's defaults transformed; its
/// textures into slots; and the constants and flags it fills.
/// </summary>
internal sealed class WatchDogsMaterialReader
{
    private readonly MaterialDescriptor? descriptor;
    private readonly Func<string, (Texture Texture, bool Srgb)?> loadTexture;
    private readonly float[] constants = new float[WatchDogsMaterial.UniformBytes / sizeof(float)];

    internal WatchDogsMaterialReader(MaterialFile file, MaterialDescriptor? descriptor, Func<string, (Texture Texture, bool Srgb)?> loadTexture, WatchDogsMaterial material)
    {
        File = file;
        this.descriptor = descriptor;
        this.loadTexture = loadTexture;
        Material = material;
    }

    public WatchDogsMaterial Material { get; }

    /// <summary>The material file, for what the helpers don't cover.</summary>
    public MaterialFile File { get; }

    /// <summary>The box of the model the material is on (the engine's Mesh_BoundingBoxMin and Max, set in code).</summary>
    public (Vector3 Min, Vector3 Max) MeshBounds { get; init; }

    /// <summary>
    /// A value of <paramref name="count"/> floats as stored (a bool as 0 or 1, an int as itself), else the descriptor's
    /// default after its op_ transforms, else <paramref name="fallback"/>.
    /// </summary>
    public float[] Value(string name, int count, params float[] fallback)
    {
        var values = new float[count];
        fallback.AsSpan(0, Math.Min(count, fallback.Length)).CopyTo(values);
        if (File.Find(name) is { } stored)
        {
            if (stored.Kind is MaterialValueKind.Int or MaterialValueKind.Bool)
                values[0] = stored.Kind == MaterialValueKind.Bool ? (stored.Bool ? 1 : 0) : (int)stored.Word;
            else if (stored.Kind is >= MaterialValueKind.Float and <= MaterialValueKind.Float4)
                stored.Floats.AsSpan(0, Math.Min(count, stored.Floats.Length)).CopyTo(values);
            return values;
        }
        if (descriptor?.Parameters.FirstOrDefault(p => p.Name == name) is { } declared)
        {
            if (MaterialDescriptor.DefaultFloats(declared) is { } defaults)
                defaults.AsSpan(0, Math.Min(count, defaults.Length)).CopyTo(values);
            float[] raw = [.. values];
            for (int c = 0; c < count; c++)
                if (declared.Attributes.TryGetValue("op_" + "xyzw"[c], out string? op))
                    values[c] = Operation(op, raw);
        }
        return values;
    }

    /// <summary>
    /// The descriptors' TwoSided, AlphaTestEnabled and BlendingType: files keep them in their render state, not among the
    /// values <see cref="Value"/> finds.
    /// </summary>
    public bool TwoSided => File.Flags.HasFlag(MaterialFlags.TwoSided);

    public bool AlphaTest => File.Flags.HasFlag(MaterialFlags.AlphaTest);

    public MaterialBlending Blending => File.Blending;

    /// <summary>The first float of <see cref="Value"/>.</summary>
    public float Scalar(string name, float fallback = 0) => Value(name, 1, fallback)[0];

    public bool Flag(string name, bool fallback = false) => Value(name, 1, fallback ? 1 : 0)[0] != 0;

    public int Integer(string name, int fallback = 0) => (int)Value(name, 1, fallback)[0];

    /// <summary>
    /// A provider's UV tiling (the float4 SwitchGroupAndTiling takes): as stored, else the tiling on its UV set (xy for
    /// the first set, zw for the second).
    /// </summary>
    public float[] UvTiling(string uvTiling, string tiling, string uv)
    {
        if (File.Find(uvTiling) is { Kind: MaterialValueKind.Float4 } stored)
            return stored.Floats;
        float[] t = Value(tiling, 2, 1, 1);
        return Integer(uv, 0) == 1 ? [0, 0, t[0], t[1]] : [t[0], t[1], 0, 0];
    }

    /// <summary>Loads the texture parameter <paramref name="name"/> into <paramref name="slot"/>; whether it was found.</summary>
    public bool Texture(int slot, string name)
    {
        if (File.Find(name) is not { Kind: MaterialValueKind.Texture } named || named.Text.Length == 0)
            return false;
        if (loadTexture(named.Text) is { } loaded)
        {
            (Material.Textures[slot], Material.Srgb[slot]) = loaded;
            return true;
        }
        Material.MissingTextures.Add(named.Text);
        return false;
    }

    /// <summary>Puts up to four values into constant vector <paramref name="vector"/>.</summary>
    public void Put(int vector, params float[] values)
    {
        for (int c = 0; c < values.Length && c < 4; c++)
            constants[4 * vector + c] = values[c];
    }

    /// <summary>A flag as the shader reads it (1 or 0), noting the define it stands for when on.</summary>
    public float Define(bool on, string define)
    {
        if (on)
            Material.Defines.Add(define);
        return on ? 1 : 0;
    }

    // The framework's vector, v[31]: whether the material is blended, which keeps its alpha (common.wgsl's
    // wd_output), its pull towards the camera (its vertex stage), and whether it is added (wd_output).
    internal void Finish()
    {
        constants[4 * 31] = Material.Blended ? 1 : 0;
        constants[4 * 31 + 1] = Material.CameraPull.Distance;
        constants[4 * 31 + 2] = Material.CameraPull.PerDistance;
        constants[4 * 31 + 3] = Material.Blended && Material.Additive ? 1 : 0;
        MemoryMarshal.AsBytes(constants.AsSpan()).CopyTo(Material.Uniforms);
    }

    // A descriptor's op_ transform of its default: "1-x", "x/8192" and the like, over the default's components.
    private static float Operation(string op, float[] value)
    {
        string text = op.Replace(" ", "", StringComparison.Ordinal);
        float Component(string c) => c.Length == 1 && "xyzw".IndexOf(c[0]) is >= 0 and var i && i < value.Length ? value[i]
            : float.Parse(c, CultureInfo.InvariantCulture);
        int minus = text.IndexOf('-', 1), divide = text.IndexOf('/');
        if (minus > 0)
            return Component(text[..minus]) - Component(text[(minus + 1)..]);
        if (divide > 0)
            return Component(text[..divide]) / Component(text[(divide + 1)..]);
        return Component(text);
    }
}
