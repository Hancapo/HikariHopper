using System.Numerics;
using System.Text.Json;
using CommonFury.Textures;
using FiveFury.Drawables;
using FiveFury.Textures;
using HikariHopper.Textures;
using HikariHopper.Rendering;

namespace HikariHopper.Games.Gta5.Rendering;

/// <summary>How a _reflect shader reads its environment texture: a sphere map, or a cube for the _cubemap_reflect ones.</summary>
internal enum EnvironmentKind
{
    None,
    /// <summary>A sphere map, read at the reflected view's X and Z.</summary>
    Sphere,
    /// <summary>A cube, read along the reflected view (Y and Z swapped, as D3D's cubes take it).</summary>
    Cube,
}

/// <summary>
/// A GTA V material made ready for Gta5/surface.hlsl, or Gta5/terrain.hlsl for the terrain shaders, Gta5/fur.hlsl for the fur grass
/// and Gta5/cable.hlsl for the cables: its textures and the constants its shader reads, from either edition.
/// Which parameter fills which role is in Gta5/materials.json, by Legacy name; Enhanced materials reach those names through
/// FiveFury's shader catalogue, and a value a material leaves out is its shader's default from the same catalogue.
/// </summary>
internal sealed class SurfaceMaterial : SceneMaterial
{
    /// <summary>
    /// The bytes of Gta5/surface.hlsl's Material uniform; Gta5/terrain.hlsl's Terrain uniform is its first 112, Gta5/fur.hlsl's Fur its
    /// first 144 and Gta5/cable.hlsl's Cable its first 64.
    /// </summary>
    public const int UniformBytes = 496;

    /// <summary>The Material uniform, as floats: see Gta5/surface.hlsl; for terrain, the Terrain uniform of Gta5/terrain.hlsl.</summary>
    public float[] Uniforms { get; } = new float[UniformBytes / sizeof(float)];

    /// <summary>The shader's name, or its hash when the catalogues don't know it.</summary>

    /// <summary>
    /// Whether the shader is one of the families Gta5/surface.hlsl or Gta5/terrain.hlsl rebuilds; others are drawn as the closest
    /// they do.
    /// </summary>
    public bool Rebuilt { get; private init; }

    /// <summary>Whether it is a vehicle shader (PS_DeferredVehicleTextured): paint, mesh, tyres, interiors and the rest.</summary>
    public bool Vehicle { get; private init; }

    /// <summary>
    /// Whether it is a vehicle's glass (vehicle_vehglass, _crack, _inner): a forward shader the game lights as it draws it
    /// (PS_VehicleTextured), blended over what is behind it, its back culled.
    /// </summary>
    public bool Glass { get; private init; }

    /// <summary>
    /// Whether it is a terrain shader, drawn with Gta5/terrain.hlsl: those the shader rebuilds, and the rest of the terrain
    /// shaders (the tint textures' tt, ttn and uber, which no map drawable uses) without what sets them apart.
    /// </summary>
    public bool Terrain { get; private init; }

    /// <summary>
    /// Whether it is a ped shader (PS_DeferredPedTextured): those the shader rebuilds, and the rest (fur, medals) as the
    /// closest of them.
    /// </summary>
    public bool Ped { get; private init; }

    /// <summary>
    /// Whether it is a fur grass shader (grass_fur, grass_fur_mask, grass_fur_tnt), drawn with Gta5/fur.hlsl: the mesh again
    /// for each of its shells, each cut out where its fur is too short.
    /// </summary>
    public bool Fur { get; private init; }

    /// <summary>
    /// Whether it is the cable shader, drawn with Gta5/cable.hlsl: a ribbon of no width that the vertex shader widens to face
    /// the camera, blended over what is behind it.
    /// </summary>
    public bool Cable { get; private init; }

    /// <summary>
    /// Which of the tree shaders' programs it is (the game's tree shaders): none, PS_PropFoliageDeferred (trees, trees_normal_spec,
    /// the cards turned to the camera and the rest), PS_PropFoliageDeferredLod (trees_lod) or the billboards of
    /// VS_PropFoliageDeferredLod2 (trees_lod2).
    /// </summary>
    public TreeProgram Tree { get; private init; }

    /// <summary>
    /// Whether its back faces are culled: the tree shaders draw with the game's default raster state, which culls them,
    /// all but trees_lod2's billboards, which draw both sides. A tree's model (its archetype flagged a tree) has its
    /// cut-out bucket drawn two-sided instead (<see cref="CutOutBucket"/>, World/WorldAsset's Tree).
    /// </summary>
    public bool CullsBack => Tree is TreeProgram.Foliage or TreeProgram.Lod;

    /// <summary>Whether its render bucket is the cut-outs' (3), which a tree's model draws two-sided.</summary>
    public bool CutOutBucket { get; private init; }

    /// <summary>Whether it is one of the cards the tree shaders turn to the camera (_camera_facing, _camera_aligned).</summary>
    public bool TreeCards => Tree == TreeProgram.Foliage && Uniforms[105] > 0;

    /// <summary>A plant of the grass batches (grass_batch), drawn by Gta5/grass.hlsl.</summary>
    public bool Grass { get; private init; }

    /// <summary>The fur grass's combo height maps (ComboHeightTexFur01, 23, 45, 67), two shells each.</summary>
    public DictionaryTexture?[] FurHeights { get; private init; } = [];

    /// <summary>grass_fur_mask's mask over its fur, on the second UV set.</summary>
    public DictionaryTexture? FurMask { get; private init; }

    /// <summary>
    /// The map's glass (glass, glass_env, glass_breakable and the rest), forward and blended with its back culled, lit as it
    /// is drawn (Gta5/surface.hlsl's map_glass).
    /// </summary>
    public bool MapGlass { get; private init; }

    /// <summary>The map's vertex-lit glass (glass_pv, glass_pv_env), drawn by Gta5/glass_pv.hlsl.</summary>
    public bool VertexLitGlass => MapGlass && Pattern(Shader, "glass_program") is "pv" or "pv_env";

    /// <summary>grass_fur_mask's colour over the diffuse map (DiffuseHfTex), on the third UV set.</summary>
    public DictionaryTexture? DiffuseHf { get; private init; }

    /// <summary>
    /// The textures its group binds, as Gta5/surface.hlsl, Gta5/terrain.hlsl or Gta5/fur.hlsl read them (cables read none):
    /// what the world puts up before it draws the material.
    /// </summary>
    internal override IEnumerable<DictionaryTexture?> BoundTextures() => Water is { } water ? water.Textures : Terrain
        ? [.. Layers, Lookup, TintPalette]
        : Fur ? [Diffuse, Normal, Specular, .. FurHeights, FurMask, DiffuseHf, TintPalette]
        : [Diffuse, Normal, Specular, TintPalette, Dirt, DiffuseRamp, DiffuseLayer, Detail, Height, HairNoise, DiffuseMask, Environment];

    /// <summary>
    /// GTA V's water, as Gta5/water.hlsl shades it: a water shader's own (water_river, water_shallow, water_fountain...,
    /// not the foams), and the ocean's; the world fills in the textures the game binds itself (GtaWorldIndex).
    /// </summary>
    internal GtaWater? Water { get; set; }

    // A world draws its water's own shaders, not the foams nor the spec-only decals.
    internal override bool DrawnInWorld => Water is not null
        || !Shader.StartsWith("water", StringComparison.OrdinalIgnoreCase) && !Shader.Equals("decal_spec_only", StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// Another game's material as Gta5/surface.hlsl's plain textured program draws it where a GPU can't draw it its own way
    /// (SceneMaterial.Plain): PS_DeferredTextured over its colour and bump, with a dull, even specular.
    /// </summary>
    internal static SurfaceMaterial PlainOf(SceneMaterial material)
    {
        PlainTextures plain = material.Plain ?? default;
        var result = new SurfaceMaterial
        {
            Shader = material.Shader,
            Rebuilt = true,
            Diffuse = plain.Colour,
            Normal = plain.Bump,
            AlphaMode = material.AlphaMode,
            Decal = material.Decal,
            MissingTextures = material.MissingTextures,
            MissingRoles = plain.ColourMissing ? new HashSet<string> { "diffuse" } : new HashSet<string>(),
        };
        Span<float> u = result.Uniforms;
        u[0] = .97f;
        u[1] = 24;
        u[2] = .08f;
        u[3] = 1;
        u[4] = 1;
        u[7] = 1;
        u[8] = result.Normal is not null ? 1 : 0;
        u[10] = (float)(result.Decal ? AlphaMode.Blend : result.AlphaMode);
        u[12] = .5f;
        u[41] = 1;
        u[73] = result.Decal ? 1 : 0;
        return result;
    }

    /// <summary>The ocean's, lakes' and pools' surface (water.xml's quads).</summary>
    internal static SurfaceMaterial ForWater(GtaWater water) => new()
    {
        Shader = "water",
        Rebuilt = true,
        AlphaMode = AlphaMode.Blend,
        Water = water,
    };

    /// <summary>
    /// Ped hair, which covers each pixel by its alpha. Enhanced draws it with deferredsubsamplealpha: it drops pixels by
    /// a noise where the alpha is low and lets its TAA average them, with no cutoff. Without TAA, the viewer draws it
    /// twice to the same end: solid where it is all but opaque, then the rest blended over that by its alpha.
    /// </summary>
    public bool HairFringe => Ped && Uniforms[76] == 3 && AlphaMode == AlphaMode.Mask;

    /// <summary>Where hair counts as solid, for its first pass: what is less is blended in its second.</summary>
    internal const float HairSolid = .95f;

    /// <summary>The game's cut-out alpha reference (global_alphaRef, which its code sets to 90 of 255).</summary>
    internal const float GlobalAlphaRef = 90f / 255;

    /// <summary>The vehicles' cut-out alpha reference (vehicle_alphaRef): all but nought.</summary>
    internal const float VehicleAlphaRef = 1f / 255;

    /// <summary>
    /// What a decal leaves of the surface it lies on, where it isn't an ordinary one (DecalKind): decal_normal_only only
    /// bends its normal, so it's drawn multiplied over the frame (<see cref="Modulates"/>); distance_map lays a colour
    /// cut out by a distance field.
    /// </summary>
    public DecalKind DecalKind { get; private init; }

    /// <summary>Whether it's drawn multiplied over what's beneath (the frame times its colour), not blended: decal_normal_only and decal_dirt.</summary>
    public override bool Modulates => DecalKind is DecalKind.NormalOnly or DecalKind.Dirt;

    public DictionaryTexture? Diffuse { get; private init; }
    public DictionaryTexture? Normal { get; private init; }
    public DictionaryTexture? Specular { get; private init; }

    /// <summary>The palette a tinted (_tnt) shader takes its colour from: a row per tint, a column per vertex.</summary>
    public DictionaryTexture? TintPalette { get; private init; }

    /// <summary>A vehicle's dirt: R and B how much, G how rough it makes the surface.</summary>
    public DictionaryTexture? Dirt { get; private init; }

    /// <summary>A vehicle paint's colour by viewing angle, for paints with a ramp in place of a colour.</summary>
    public DictionaryTexture? DiffuseRamp { get; private init; }

    /// <summary>A vehicle's second diffuse layer (diffuseTexture2): its livery or decals, over the paint.</summary>
    public DictionaryTexture? DiffuseLayer { get; private init; }

    /// <summary>
    /// The _detail shaders' detail map: a small tiling noise (the game's are in mapdetail.ytd) that roughens the diffuse,
    /// the specular and the bumps up close.
    /// </summary>
    public DictionaryTexture? Detail { get; private init; }

    /// <summary>The _pxm shaders' height map, which their parallax marches.</summary>
    public DictionaryTexture? Height { get; private init; }

    /// <summary>Hair's noise map, which breaks up its highlights (R, G, B) and its alpha (A).</summary>
    public DictionaryTexture? HairNoise { get; private init; }

    /// <summary>The ped_hair_spiked_mask shader's mask over the hair's alpha, on the second UV set.</summary>
    public DictionaryTexture? DiffuseMask { get; private init; }

    /// <summary>
    /// The _reflect shaders' environment (EnvironmentSampler): a sphere map for reflect, normal_reflect, spec_reflect,
    /// normal_spec_reflect and their decals, a cube for the _cubemap_reflect ones. Which one the shader reads is in
    /// <see cref="Reflection"/>.
    /// </summary>
    public DictionaryTexture? Environment { get; private init; }

    /// <summary>How the shader reads <see cref="Environment"/>: not at all, as a sphere map or as a cube.</summary>
    public EnvironmentKind Reflection { get; private init; }

    /// <summary>A terrain shader's four layers: their diffuse maps, then their bump maps, then their height maps (_pxm).</summary>
    public DictionaryTexture?[] Layers { get; private init; } = [];

    /// <summary>
    /// The roles (Gta5/materials.json's: diffuse, layer0…) whose texture the material names but which wasn't found; the
    /// viewer draws a missing colour map as a checkerboard, so it stands out.
    /// </summary>
    public IReadOnlySet<string> MissingRoles { get; private init; } = new HashSet<string>();

    /// <summary>A terrain shader's lookup map, which holds the layer weights on the second UV set (_cm, _2tex_blend).</summary>
    public DictionaryTexture? Lookup { get; private init; }

    private static readonly JsonDocument Mapping = JsonDocument.Parse(ViewportRenderer.Read("Gta5/materials.json"));

    private static readonly HashSet<string> Textured = Family("textured");
    private static readonly HashSet<string> Vehicles = Family("vehicle");
    private static readonly HashSet<string> Glasses = Family("glass");
    private static readonly HashSet<string> DistanceMaps = Family("distance_map");
    private static readonly HashSet<string> MapGlasses = Family("map_glass");
    private static readonly HashSet<string> Terrains = Family("terrain");
    private static readonly HashSet<string> ApproximateTerrains = Family("terrain_approximate");
    private static readonly HashSet<string> Peds = Family("ped");
    private static readonly HashSet<string> PedsDiffuse = Family("ped_diffuse");
    private static readonly HashSet<string> PedsHair = Family("ped_hair");
    private static readonly HashSet<string> ApproximatePeds = Family("ped_approximate");
    private static readonly HashSet<string> Furs = Family("fur");
    private static readonly HashSet<string> Grasses = Family("grass");
    private static readonly HashSet<string> Cables = Family("cable");
    private static readonly HashSet<string> Trees = Family("tree");
    private static readonly HashSet<string> TreeLods = Family("tree_lod");
    private static readonly HashSet<string> TreeBillboards = Family("tree_lod2");

    private static HashSet<string> Family(string name) => Mapping.RootElement.GetProperty("families").GetProperty(name)
        .EnumerateArray().Select(shader => shader.GetString()!).ToHashSet(StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// Makes a material ready to draw, finding its textures with <paramref name="resolve"/>; a vehicle's paint slots in
    /// <paramref name="paint"/>'s colours, the game's grey without.
    /// </summary>
    public static SurfaceMaterial From(DrawableMaterial material, Func<TextureReference, DictionaryTexture?> resolve, VehiclePaint? paint = null)
    {
        paint ??= VehiclePaint.Unset;
        bool enhanced = material.Gen9Parameters is not null;
        ShaderDefinition? definition = (enhanced ? ShaderCatalog.Enhanced : ShaderCatalog.Legacy).Find(material.ShaderHash)
            ?? ShaderCatalog.Legacy.Find(material.ShaderHash) ?? ShaderCatalog.Enhanced.Find(material.ShaderHash);
        string shader = definition?.Name ?? $"0x{material.ShaderHash.Value:X8}";

        // The material's values by their Legacy names: a Legacy parameter's own, an Enhanced one's alias in the catalogue.
        var values = new Dictionary<string, MaterialParameterValue>(StringComparer.OrdinalIgnoreCase);
        foreach (MaterialParameterValue value in material.GetParameters())
        {
            ShaderParameterDefinition? parameter = definition?.FindParameter(value.NameHash);
            string? name = (enhanced ? parameter?.LegacyName : null) ?? parameter?.Name ?? value.Name;
            if (name is not null)
                values.TryAdd(name, value);
        }

        var missing = new List<string>();
        var missingRoles = new HashSet<string>(StringComparer.Ordinal);
        DictionaryTexture? Texture(string role)
        {
            foreach (string name in Names("textures", role))
                if (values.TryGetValue(name, out MaterialParameterValue? value) && value.Texture is { } reference)
                {
                    DictionaryTexture? found = resolve(reference);
                    if (found is null && reference.Name is { } missingName)
                    {
                        missing.Add(missingName);
                        missingRoles.Add(role);
                    }
                    return found;
                }
            return null;
        }
        bool Declares(string group, string role)
        {
            foreach (string name in Names(group, role))
                if (definition?.FindParameter(name) is not null || values.ContainsKey(name))
                    return true;
            return false;
        }

        static bool Finite(ReadOnlySpan<float> numbers)
        {
            foreach (float number in numbers)
                if (!float.IsFinite(number))
                    return false;
            return true;
        }
        // The material's own value, else its shader's default, else the fallback.
        float[] Constant(string role, params float[] fallback)
        {
            foreach (string name in Names("constants", role))
            {
                if (values.TryGetValue(name, out MaterialParameterValue? value) && value.Values.Length > 0 && Finite(value.Values.Span))
                    return value.Values.ToArray();
                if (definition?.FindParameter(name) is { Defaults.Count: > 0 } parameter)
                    return [.. parameter.Defaults];
            }
            return fallback;
        }

        // A water shader's own fog texture and values (water_river.fxc's parameters); a river's or shore's foam's own foam
        // texture. water_foam, which the game never shows, isn't drawn as water.
        GtaWater? water = null;
        if (shader.StartsWith("water", StringComparison.OrdinalIgnoreCase) && !shader.StartsWith("water_foam", StringComparison.OrdinalIgnoreCase))
        {
            float Scalar(string name, float fallback) =>
                values.TryGetValue(name, out MaterialParameterValue? value) && value.Values.Length > 0 && float.IsFinite(value.Values.Span[0]) ? value.Values.Span[0]
                : definition?.FindParameter(name) is { Defaults.Count: > 0 } parameter ? parameter.Defaults[0] : fallback;
            // A material names its textures by their samplers (FogSampler), or by the textures they sample (FogTexture).
            DictionaryTexture? Sampled(string name) =>
                (values.TryGetValue(name + "Sampler", out MaterialParameterValue? value) || values.TryGetValue(name + "Texture", out value))
                && value.Texture is { } reference ? resolve(reference) : null;
            DictionaryTexture? fog = Sampled("Fog");
            DictionaryTexture? flow = Sampled("Flow");
            float[] colour = values.TryGetValue("FogColor", out MaterialParameterValue? colourValue) && colourValue.Values.Length >= 4
                && Finite(colourValue.Values.Span[..4]) ? colourValue.Values.Span[..4].ToArray()
                : definition?.FindParameter("FogColor") is { Defaults.Count: >= 4 } colourParameter ? [.. colourParameter.Defaults.Take(4)]
                : [GtaWater.DefaultFountainColour.X, GtaWater.DefaultFountainColour.Y, GtaWater.DefaultFountainColour.Z, GtaWater.DefaultFountainColour.W];
            DictionaryTexture? foam = Sampled("Foam");
            water = new GtaWater
            {
                Kind = GtaWater.KindOf(shader),
                Fog = fog,
                Flow = flow,
                Foam = foam,
                RippleSpeed = Scalar("RippleSpeed", 0),
                FountainColour = new System.Numerics.Vector4(colour[0], colour[1], colour[2], colour[3]),
                TerrainFoam = new System.Numerics.Vector4(Scalar("WaterHeight", 0), Scalar("HeightOpacity", 10), Scalar("WaveOffset", .25f),
                    Scalar("WaveMovement", 1)),
                WorldFog = fog is null,
                RippleScale = Scalar("RippleScale", .04f),
                Bumpiness = Scalar("RippleBumpiness", .356f),
                SpecularIntensity = Scalar("SpecularIntensity", 1),
                SpecularFalloff = Scalar("SpecularFalloff", 1118),
            };
        }

        // The _reflect shaders' environment, read as their programs sample it: a texture that isn't that kind is left
        // unread, as a missing one is.
        DictionaryTexture? environment = null;
        var reflection = EnvironmentKind.None;
        string? reflect = MapGlasses.Contains(shader) ? Pattern(shader, "glass_reflect") : Textured.Contains(shader) ? Pattern(shader, "reflect") : null;
        if (reflect is "sphere" or "cube" && Texture("environment") is { } found)
        {
            bool cube = reflect == "cube";
            bool isCube = found.Shape.Dimension == CommonFury.Textures.TextureDimension.Cube && found.Shape.ArraySize == 1;
            bool isPlane = found.Shape.IsSingleImage;
            if (cube ? isCube : isPlane)
                (environment, reflection) = (found, cube ? EnvironmentKind.Cube : EnvironmentKind.Sphere);
        }

        var result = new SurfaceMaterial
        {
            Water = water,
            Shader = shader,
            Rebuilt = Textured.Contains(shader) || Vehicles.Contains(shader) || Terrains.Contains(shader) || Peds.Contains(shader)
                || PedsDiffuse.Contains(shader) || PedsHair.Contains(shader) || Furs.Contains(shader) || Cables.Contains(shader)
                || Glasses.Contains(shader) || MapGlasses.Contains(shader) || Trees.Contains(shader) || TreeLods.Contains(shader)
                || TreeBillboards.Contains(shader) || DistanceMaps.Contains(shader) || Grasses.Contains(shader),
            Vehicle = Vehicles.Contains(shader),
            Glass = Glasses.Contains(shader),
            MapGlass = MapGlasses.Contains(shader),
            Terrain = Terrains.Contains(shader) || ApproximateTerrains.Contains(shader),
            Ped = Peds.Contains(shader) || PedsDiffuse.Contains(shader) || PedsHair.Contains(shader) || ApproximatePeds.Contains(shader),
            Fur = Furs.Contains(shader),
            Cable = Cables.Contains(shader),
            Grass = Grasses.Contains(shader),
            Tree = Trees.Contains(shader) ? TreeProgram.Foliage : TreeLods.Contains(shader) ? TreeProgram.Lod
                : TreeBillboards.Contains(shader) ? TreeProgram.Billboard : TreeProgram.None,
            FurHeights = Furs.Contains(shader) ? [Texture("fur_height01"), Texture("fur_height23"), Texture("fur_height45"), Texture("fur_height67")] : new DictionaryTexture?[4],
            FurMask = Furs.Contains(shader) ? Texture("fur_mask") : null,
            DiffuseHf = Furs.Contains(shader) ? Texture("diffuse_hf") : null,
            Layers =
            [
                Texture("layer0"), Texture("layer1"), Texture("layer2"), Texture("layer3"),
                Texture("layer_bump0"), Texture("layer_bump1"), Texture("layer_bump2"), Texture("layer_bump3"),
                Texture("layer_height0"), Texture("layer_height1"), Texture("layer_height2"), Texture("layer_height3"),
            ],
            Lookup = Texture("lookup"),
            Diffuse = Texture("diffuse"),
            Normal = Texture("normal"),
            Specular = Texture("specular"),
            TintPalette = Texture("tint_palette"),
            Dirt = Texture("dirt"),
            DiffuseRamp = Texture("diffuse_ramp"),
            DiffuseLayer = Texture("diffuse2"),
            // The vehicles' detail shaders are drawn as the rest of their family, without one.
            Detail = Vehicles.Contains(shader) ? null : Texture("detail"),
            Height = Texture("height"),
            HairNoise = PedsHair.Contains(shader) ? Texture("hair_noise") : null,
            DiffuseMask = PedsHair.Contains(shader) ? Texture("diffuse_mask") : null,
            Environment = environment,
            Reflection = reflection,
            NightOnly = Textured.Contains(shader) && Pattern(shader, "geometry_night") == "true",
            // The trees are always cut out, by their own alpha test.
            AlphaMode = Glasses.Contains(shader) || MapGlasses.Contains(shader) ? AlphaMode.Blend
                : Trees.Contains(shader) || TreeLods.Contains(shader) || TreeBillboards.Contains(shader) || Grasses.Contains(shader) ? AlphaMode.Mask : (material.RenderBucket & 7) switch
            {
                1 => AlphaMode.Blend,
                3 => AlphaMode.Mask,
                _ => Pattern(shader, "alpha_mode") switch { "BLEND" => AlphaMode.Blend, "MASK" => AlphaMode.Mask, _ => AlphaMode.Opaque },
            },
            // distance_map is a decal too, though its name doesn't say so.
            Decal = (material.RenderBucket & 7) == 2 || Pattern(shader, "render_pass") == "DECAL" || DistanceMaps.Contains(shader),
            DecalKind = shader.Equals("decal_normal_only", StringComparison.OrdinalIgnoreCase) ? DecalKind.NormalOnly
                : shader.Equals("decal_dirt", StringComparison.OrdinalIgnoreCase) ? DecalKind.Dirt
                : DistanceMaps.Contains(shader) ? DecalKind.DistanceMap : DecalKind.None,
            CutOutBucket = (material.RenderBucket & 7) == 3,
            MissingTextures = missing,
            MissingRoles = missingRoles,
        };

        Span<float> u = result.Uniforms;
        if (result.Terrain)
        {
            TerrainUniforms(u);
            return result;
        }
        if (result.Fur)
        {
            FurUniforms(u);
            return result;
        }
        if (result.Cable)
        {
            CableUniforms(u);
            return result;
        }

        // PS_DeferredTextured: a shader without specular constants (default, emissive) writes no specular, and a
        // fresnel of 0.98; one with them takes its power and intensity from them, scaled by a specular map if it has one.
        bool specular = Declares("constants", "specular_intensity");
        u[0] = specular ? Constant("fresnel", .97f)[0] : .98f;
        u[1] = specular ? Constant("specular_falloff", 100)[0] : 0;
        u[2] = specular ? Constant("specular_intensity", .125f)[0] : 0;
        u[3] = Constant("bumpiness", 1)[0];
        float[] mask = Constant("specular_mask", 1, 0, 0);
        for (int i = 0; i < 3; i++)
            u[4 + i] = i < mask.Length ? mask[i] : 0;
        u[7] = Constant("emissive_multiplier", 1)[0];
        u[8] = result.Normal is not null ? 1 : 0;
        u[9] = Declares("textures", "specular") ? 1 : 0;
        // A decal is drawn blended over what it lies on, whatever its own alpha mode, as the renderer draws it.
        u[10] = (float)(result.Decal ? AlphaMode.Blend : result.AlphaMode);
        // A tinted shader's vertex blue picks the palette's column, and a vehicle's is its dirt, so neither is an
        // emissive mask there.
        u[11] = Pattern(shader, "emissive") == "true" && result.TintPalette is null && !result.Vehicle ? 1 : 0;
        // The cut-outs' alpha reference: the game's global one, 90 of 255, but the vehicles' own, 1 of 255.
        u[12] = result.Vehicle ? VehicleAlphaRef : GlobalAlphaRef;
        u[13] = result.TintPalette is not null ? 1 : 0;
        u[14] = Constant("tint_palette_selector", 0)[0];
        u[15] = result.Vehicle ? 1 : 0;
        // The specular map is read on the first UV set, untiled, unless a vehicle shader says otherwise.
        u[41] = 1;
        // The _texdecal and _vertdecal shaders' decal, DiffuseSampler2 on the second UV set, over the diffuse by its own
        // alpha or by one less the vertex colour's.
        if (!result.Vehicle && result.DiffuseLayer is not null && Pattern(shader, "overlay") is { } overlay)
        {
            u[42] = overlay == "vertex" ? 2 : 1;
            u[43] = 1;
        }
        // The _pxm shaders' parallax: heightScale, heightBias and parallaxSelfShadowAmount (the decals' programs cast no
        // self-shadow); globalHeightScale, which the game leaves at one.
        if (Pattern(shader, "parallax") == "true" && result.Height is not null)
        {
            u[68] = 1;
            u[69] = Constant("height_scale", .03f)[0];
            u[70] = Constant("height_bias", .015f)[0];
            u[71] = shader.Contains("decal", StringComparison.OrdinalIgnoreCase) ? 0 : Constant("parallax_self_shadow", .95f)[0];
            u[72] = 1;
        }
        // The decals' PS_DeferredTextured blends all four targets by the diffuse map's alpha times the vertex colour's.
        u[73] = result.Decal ? 1 : 0;
        // How hard a cut-out's sub-sampled alpha is (HardAlphaBlend): a ramp a tenth of the way from the reference to whole.
        u[74] = Constant("hard_alpha_blend", 1)[0];
        // Where the specular comes from besides the constants and a specular map: the diffuse map's luminance
        // (emissive_speclum), or an overlay of its colour by SpecDesaturateIntensity and SpecDesaturateExponent (diffspec).
        string? source = Pattern(shader, "specular_source");
        u[56] = source switch { "luminance" => 1, "diffuse" => 2, _ => 0 };
        if (source == "diffuse")
        {
            float[] intensity = Constant("spec_desaturate_intensity", .3f, .6f, .1f, .625f), exponent = Constant("spec_desaturate_exponent", .3f, .6f, .1f, .625f);
            for (int i = 0; i < 4; i++)
            {
                u[60 + i] = i < intensity.Length ? intensity[i] : 0;
                u[64 + i] = i < exponent.Length ? exponent[i] : 0;
            }
        }
        // The _reflect shaders' environment term: which map, and reflectivePower. The night emissives (emissivenight,
        // decal_emissivenight_only, normal_spec_reflect_emissivenight) scale their emissive, and a decal its alpha too,
        // by the day/night balance (globalScalars2.y); _geomnightonly collapses its vertices by day.
        u[100] = (float)result.Reflection;
        u[101] = result.Reflection != EnvironmentKind.None ? Constant("reflectivity", .45f)[0] : 0;
        u[102] = (Textured.Contains(shader) || MapGlasses.Contains(shader)) && Pattern(shader, "emissive_night") == "true" ? 1 : 0;
        u[103] = result.NightOnly ? 1 : 0;
        // The _detail shaders: detailSettings (how much the detail darkens, how much it bumps, its tiling), and what
        // masks it: the specular map's alpha, the diffuse map's for the diffspec shaders, or nothing.
        if (result.Detail is not null)
        {
            float[] detail = Constant("detail_settings", 1.35f, 0, 7.5f, 8);
            for (int i = 0; i < 4; i++)
                u[48 + i] = i < detail.Length ? detail[i] : 0;
            u[52] = 1;
            u[53] = Declares("textures", "specular") ? 1 : Pattern(shader, "detail_mask") == "diffuse" ? 2 : 0;
        }
        if (result.Vehicle)
        {
            Vehicle(u);
            VehicleSpecular(u);
        }
        if (result.Ped)
            Ped(u);
        if (result.Glass)
            Glass(u);
        if (result.MapGlass)
            MapGlass(u);
        if (result.Tree != TreeProgram.None)
            TreeUniforms(u);
        if (result.Grass)
            GrassUniforms(u);
        // The decals the game writes only some of its G-buffer for: which (1 decal_normal_only, 2 distance_map, 3
        // decal_dirt), and distance_map's fillColor or decal_dirt's DirtDecalMask.
        u[120] = (float)result.DecalKind;
        if (result.DecalKind == DecalKind.DistanceMap)
            Fill(u[121..124], Constant("fill_colour", 0, 0, 1));
        else if (result.DecalKind == DecalKind.Dirt)
            Fill(u[121..124], Constant("dirt_mask", 1, 0, 0));
        return result;

        // The game's tree shaders, checked against Enhanced's. What PS_PropFoliageDeferred_AlphaClipNC,
        // PS_PropFoliageDeferredLod_AlphaClip and PS_PropFoliageDeferredLod2_AlphaClip write: the specular map's mask by specularIntensityMult (unsquared) and its alpha by
        // specularFalloffMult, specularFresnel, or none of them without SPECULAR (the _lod shaders write none, and the
        // billboards an exponent of 512 and a fresnel of 0.4999); the alpha test, AlphaScale times the diffuse alpha,
        // doubled, against AlphaTest; UseTreeNormals, SelfShadowing and ShadowFalloff; the billboards' size and normal,
        // and whether they are trees_lod2d's; the cards' alignment and their shadow's offset; and umGlobalParams. The _tnt shaders read their palette at
        // the second vertex colour's blue.
        void TreeUniforms(Span<float> v)
        {
            bool specular = result.Tree == TreeProgram.Foliage && Declares("constants", "specular_intensity");
            v[0] = result.Tree == TreeProgram.Billboard ? .4999f : specular ? Constant("fresnel", .97f)[0] : 0;
            v[1] = result.Tree == TreeProgram.Billboard ? 512 : specular ? Constant("specular_falloff", 100)[0] : 0;
            v[2] = specular ? Constant("specular_intensity", 1)[0] : 0;
            Fill(v[4..7], specular ? Constant("specular_mask", 1, 0, 0) : [0, 0, 0]);
            v[8] = result.Tree == TreeProgram.Foliage && Declares("textures", "normal") && result.Normal is not null ? 1 : 0;
            v[9] = specular && Declares("textures", "specular") ? 1 : 0;
            v[11] = 0;
            // trees_normal_diffspec reads its own specular map, which is its diffuse map.
            v[52] = 0;
            v[56] = 0;
            v[104] = (float)result.Tree;
            v[105] = shader.Contains("camera_facing", StringComparison.OrdinalIgnoreCase) ? 1
                : shader.Contains("camera_aligned", StringComparison.OrdinalIgnoreCase) ? 2 : 0;
            v[106] = Constant("tree_alpha_scale", 1)[0];
            v[107] = Constant("tree_alpha_test", 0)[0];
            v[108] = Constant("tree_normals", 1)[0];
            // The billboards write no self-shadow (one), the others SelfShadowing.
            v[109] = result.Tree == TreeProgram.Billboard ? 1 : Constant("tree_self_shadow", .8f)[0];
            v[110] = Constant("tree_shadow_falloff", 1)[0];
            float[] size = Constant("tree_lod2_size", 1, 1, 0, 0);
            v[112] = size.ElementAtOrDefault(0);
            v[113] = size.ElementAtOrDefault(1);
            v[114] = Constant("tree_shadow_facing", 0)[0];
            // trees_lod2d's billboards (the drawables' LODs) take their placement's turn and scale as the game's do.
            v[115] = shader.Equals("trees_lod2d", StringComparison.OrdinalIgnoreCase) ? 1 : 0;
            Fill(v[116..119], Constant("tree_lod2_normal", 0, 0, 1));
        }

        // The grass (Gta5/grass.hlsl): it writes no specular and shadows itself whole; its own alpha test, how much light
        // comes through a blade, and uMovementParams, where the trees have theirs.
        void GrassUniforms(Span<float> v)
        {
            (v[0], v[1], v[2]) = (.98f, 0, 0);
            v[12] = Math.Clamp(Constant("grass_alpha_test", .25f)[0], .02f, .98f);
            v[109] = 1;
            v[110] = Constant("tree_shadow_falloff", .1f)[0];
            Fill(v[112..116], Constant("grass_movement", .035f, .025f, .3f, .4f));
        }

        // The map's glass (Gta5/surface.hlsl's map_glass): which program (4 the megashader's forward glass, 5
        // glass_breakable's, whole, 6 and 7 glass_pv's and glass_pv_env's vertex-lit one, Gta5/glass_pv.hlsl), whether it has the glass lighting and the alpha's fresnel adjust (glass_env and the
        // breakable glass), whether it is glass_displacement (lit white, by the vertex alpha); and its reflection: the
        // sphere map as the _reflect shaders read it, the reflection map (3, the dynamic reflection), or none.
        void MapGlass(Span<float> v)
        {
            v[92] = Pattern(shader, "glass_program") switch { "breakable" => 5, "pv" => 6, "pv_env" => 7, _ => 4 };
            v[93] = Pattern(shader, "glass_lighting") == "true" ? 1 : 0;
            v[94] = Pattern(shader, "displacement") == "true" ? 1 : 0;
            if (Pattern(shader, "glass_reflect") == "dynamic")
            {
                v[100] = 3;
                v[101] = 0;
            }
        }

        // PS_VehicleTextured, as vehicle_vehglass and its _crack and _inner compile it: matDiffuseColor, dirtLevelMod and
        // dirtColor where the vehicle shaders keep them, clean as the viewer shows a vehicle; which of the programs (1
        // vehicle_vehglass, 2 _crack, which faces the camera, 3 _inner, with its own specular and fresnel); and
        // matDiffuseColorTint, which the vertex alpha blends the diffuse towards.
        void Glass(Span<float> v)
        {
            float[] colour = Constant("paint_colour", 1, 1, 1);
            for (int i = 0; i < 3; i++)
                v[16 + i] = colour.ElementAtOrDefault(i);
            float[] dirt = Constant("dirt_level", 0, 1, 0, 1);
            for (int i = 0; i < 4; i++)
                v[20 + i] = dirt.ElementAtOrDefault(i);
            v[20] = 0;
            float[] dirtColour = Constant("dirt_colour", .23f, .22f, .2f);
            for (int i = 0; i < 3; i++)
                v[24 + i] = dirtColour.ElementAtOrDefault(i);
            v[27] = result.Dirt is not null ? 1 : 0;
            v[92] = shader.EndsWith("_inner", StringComparison.OrdinalIgnoreCase) ? 3
                : shader.EndsWith("_crack", StringComparison.OrdinalIgnoreCase) ? 2 : 1;
            float[] tint = Constant("diffuse_tint", 1, 1, 1, 0);
            for (int i = 0; i < 4; i++)
                v[96 + i] = tint.ElementAtOrDefault(i);
        }

        // PS_DeferredPedTextured at rest: which of its programs, whether it has the rim light and the bend towards the
        // view, whether the diffuse alpha is a palette index, and hair's highlights, noise and alpha bias. The ped
        // programs cut out at alpha 128 of 255, inclusive; hair is solid only where it is all but opaque, and its second
        // pass blends in the rest.
        void Ped(Span<float> v)
        {
            v[76] = PedsHair.Contains(shader) ? 3 : PedsDiffuse.Contains(shader) ? 2 : 1;
            v[77] = Pattern(shader, "ped_rim") == "false" ? 0 : 1;
            v[78] = Pattern(shader, "palette_alpha") == "true" ? 1 : 0;
            v[79] = result.DiffuseMask is not null ? 1 : 0;
            v[12] = v[76] == 3 && result.AlphaMode == AlphaMode.Mask ? HairSolid : 128.5f / 255;
            if (v[76] != 3)
                return;
            float[] intensity = Constant("aniso_intensity", .1f, .15f), exponent = Constant("aniso_exponent", 16, 32);
            float[] colour = Constant("aniso_colour", .1f, .1f, .1f, 1), scale = Constant("hair_noise_scale", 2, 1, 3, 1);
            v[80] = intensity.ElementAtOrDefault(0);
            v[81] = intensity.ElementAtOrDefault(1);
            v[82] = exponent.ElementAtOrDefault(0);
            v[83] = exponent.ElementAtOrDefault(1);
            for (int i = 0; i < 3; i++)
                v[84 + i] = colour.ElementAtOrDefault(i);
            v[87] = Constant("aniso_alpha_bias", 1)[0];
            for (int i = 0; i < 4; i++)
                v[88 + i] = i < scale.Length ? scale[i] : 1;
        }

        // The terrain shaders' PS_TexturedDeferred: specularIntensityMult (squared by the program), specularFalloffMult and
        // a fixed fresnel of 0.98; the layer weights from the vertex, the lookup map or both; no bumps for the _lod shaders;
        // layers 1 to 3 on the second UV set for _2tex; the bump self-shadow; the _pxm shaders' parallax, by each layer's
        // height scale and bias, and the _spm ones' specular map.
        void TerrainUniforms(Span<float> v)
        {
            v[0] = Constant("specular_intensity", 0)[0];
            v[1] = Constant("specular_falloff", 48)[0];
            v[2] = Constant("bumpiness", 1)[0];
            v[3] = .98f;
            v[4] = Pattern(shader, "terrain_weights") switch { "blend" => 1, "map" => 2, _ => 0 };
            v[5] = Enumerable.Range(0, 4).Any(i => Declares("textures", $"layer_bump{i}")) ? 1 : 0;
            v[6] = result.TintPalette is not null ? 1 : 0;
            v[7] = Constant("tint_palette_selector", 0)[0];
            v[8] = Pattern(shader, "terrain_layers") == "second" ? 1 : 0;
            v[9] = Constant("bump_self_shadow", .3f)[0];
            bool parallax = Pattern(shader, "parallax") == "true";
            v[10] = parallax ? 1 : 0;
            v[11] = parallax ? Constant("parallax_self_shadow", .95f)[0] : 0;
            for (int i = 0; i < 4; i++)
            {
                v[12 + i] = parallax ? Constant($"height_scale{i}", .03f)[0] : 0;
                v[16 + i] = parallax ? Constant($"height_bias{i}", .015f)[0] : 0;
            }
            bool specularMap = Pattern(shader, "terrain_spec_map") == "true";
            v[20] = specularMap ? 1 : 0;
            v[21] = Constant("spec_map_intensity", 1)[0];
            v[22] = Constant("spec_intensity_adjust", 1)[0];
            v[23] = Constant("spec_map_falloff", 48)[0];
            v[24] = Constant("spec_falloff_adjust", 1)[0];
            // globalHeightScale, which the game leaves at one.
            v[25] = 1;
        }

        // Gta5/fur.hlsl's Fur uniform, PS_FurDeferredTextured's constants: the specular, furLayerParams, furUvScales, which of
        // the three shaders, the tint palette's row, each shell's clip and shade (furAlphaClip03/47, furShadow03/47), and
        // furAlphaDistance (with the shell a world's copy draws, nought here).
        void FurUniforms(Span<float> v)
        {
            v[0] = Constant("fresnel", .97f)[0];
            v[1] = Constant("specular_falloff", 100)[0];
            v[2] = Constant("specular_intensity", .125f)[0];
            v[3] = Constant("bumpiness", 1)[0];
            Fill(v[4..7], Constant("specular_mask", 1, 0, 0));
            Fill(v[8..12], Constant("fur_layer", .008f, 0, 0, 1));
            Fill(v[12..16], Constant("fur_uv_scales", 1, 1, 1, 1));
            v[16] = shader.Contains("_mask", StringComparison.OrdinalIgnoreCase) ? 1 : result.TintPalette is not null ? 2 : 0;
            v[17] = Constant("tint_palette_selector", 0)[0];
            Fill(v[20..24], Constant("fur_clip03", 0, 10 / 255f, 10 / 255f, 15 / 255f));
            Fill(v[24..28], Constant("fur_clip47", 20 / 255f, 25 / 255f, 30 / 255f, 34 / 255f));
            Fill(v[28..32], Constant("fur_shade03", 90 / 255f, 118 / 255f, 148 / 255f, 168 / 255f));
            Fill(v[32..36], Constant("fur_shade47", 200 / 255f, 220 / 255f, 238 / 255f, 1));
            Fill(v[36..38], Constant("fur_alpha_distance", 15, 30));
        }

        // Gta5/cable.hlsl's Cable uniform: shader_radiusScale, shader_fadeExponent, shader_cableEmissive and the game's alpha
        // test of 0.1 (it sets it on each draw, over the material's), then the two colours and the ambient scales.
        void CableUniforms(Span<float> v)
        {
            v[0] = Constant("cable_radius_scale", 1)[0];
            v[1] = Constant("cable_fade_exponent", 1)[0];
            v[2] = Constant("cable_emissive", 0)[0];
            v[3] = .1f;
            Fill(v[4..7], Constant("cable_diffuse", 0, 0, 0));
            Fill(v[8..11], Constant("cable_diffuse2", 0, 0, 0));
            Fill(v[12..14], Constant("cable_ambient", 0, 0));
        }

        // What the shader's program writes to the G-buffer's specular (Gta5/materials.json's vehicle_specular).
        void VehicleSpecular(Span<float> v)
        {
            JsonElement table = Mapping.RootElement.GetProperty("vehicle_specular");
            JsonElement own = table.TryGetProperty(shader, out JsonElement found) ? found : default;
            JsonElement Setting(string name) => own.ValueKind == JsonValueKind.Object && own.TryGetProperty(name, out JsonElement value)
                ? value : table.GetProperty("default").TryGetProperty(name, out JsonElement fallback) ? fallback : default;
            string? Word(string name) => Setting(name) is { ValueKind: JsonValueKind.String } w ? w.GetString() : null;

            // A paint slot's material is drawn with its colour's metallic setting in place of its own specular, as the
            // game sets it on each draw: specInt, specFalloff and specFresnel for whichever of the three it has.
            CarMetallic? metallic = paint.Metallic(PaintLayer(Constant("paint_colour", 1, 1, 1)));
            float Own(string role, float fallback, float? metal) => Declares("constants", role) && metal is { } value ? value : Constant(role, fallback)[0];
            v[2] = Setting("scale") is { ValueKind: JsonValueKind.Number } scale ? scale.GetSingle() : Own("specular_intensity", .125f, metallic?.Intensity);
            v[1] = Setting("power_scale") is { ValueKind: JsonValueKind.Number } power ? power.GetSingle() : Own("specular_falloff", 100, metallic?.Falloff);
            v[0] = Setting("fresnel").ValueKind == JsonValueKind.Number ? Setting("fresnel").GetSingle() : Own("fresnel", .97f, metallic?.Fresnel);
            if (Setting("bump") is { ValueKind: JsonValueKind.Number } bump)
                v[3] = bump.GetSingle();
            v[36] = Word("map") switch { "masked" => 1, "red" => 2, _ => 0 };
            v[37] = Word("rough") switch { "dirt" => 1, "level" => 2, _ => 0 };
            v[38] = Word("power") switch { "alpha" => 1, "green" => 2, _ => 0 };
            v[39] = Word("fresnel") == "blue" ? 1 : 0;
            v[40] = Setting("uv") is { ValueKind: JsonValueKind.Number } uv ? uv.GetSingle() : 0;
            v[41] = Setting("tiled").ValueKind == JsonValueKind.True ? Constant("specular_tile", 1)[0] : 1;
            // The second diffuse layer, over the paint by its alpha times matDiffuseColor2's w: the paints read it on
            // the second UV set, vehicle_cloth2 on the first.
            v[42] = result.DiffuseLayer is not null ? 1 : 0;
            v[43] = shader.Contains("cloth", StringComparison.OrdinalIgnoreCase) ? 0 : 1;
            float[] layer = Constant("diffuse2_colour", 1, 1, 1, 1);
            for (int i = 0; i < 4; i++)
                v[44 + i] = i < layer.Length ? layer[i] : 1;
        }

        // PS_DeferredVehicleTextured: the paint's colour (or ramp), its dirt, and the second specular lobe. The game
        // sets a vehicle's colours and dirt as it drives; the viewer shows a clean vehicle, its paint slots as the game
        // fills them when no vehicle's colours apply.
        void Vehicle(Span<float> v)
        {
            Vector3 colour = PaintColour(Constant("paint_colour", 1, 1, 1), paint);
            v[16] = colour.X;
            v[17] = colour.Y;
            v[18] = colour.Z;
            v[19] = result.DiffuseRamp is not null ? Constant("ramp_enabled", 0)[0] : 0;
            float[] dirt = Constant("dirt_level", 0, 1, 0, 1);
            for (int i = 0; i < 4; i++)
                v[20 + i] = i < dirt.Length ? dirt[i] : 0;
            v[20] = 0;
            float[] dirtColour = Constant("dirt_colour", .23f, .22f, .2f);
            for (int i = 0; i < 3; i++)
                v[24 + i] = i < dirtColour.Length ? dirtColour[i] : 0;
            v[27] = result.Dirt is not null ? 1 : 0;
            // The second lobe's colour is the game's to set as well (its default, 0 0.5 0, is a placeholder): it is
            // taken to be the pearlescent paint's, and only how far its light swings overhead is the material's.
            bool second = Declares("constants", "specular2");
            float[] lobe = Constant("specular2", 0, 0, 0, 0);
            Vector3 pearl = second ? paint.Layer(Pearlescent) : Vector3.Zero;
            v[28] = pearl.X;
            v[29] = pearl.Y;
            v[30] = pearl.Z;
            v[31] = second && lobe.Length > 3 ? lobe[3] : 0;
            v[32] = Pattern(shader, "paint") == "true" ? 1 : 0;
            v[33] = second ? 1 : 0;
            v[34] = result.DiffuseRamp is not null ? 1 : 0;
        }
    }

    private const int Pearlescent = 3;

    // A constant's values into its place, as many as there are room for and the material has, the rest nothing.
    private static void Fill(Span<float> into, float[] values)
    {
        for (int i = 0; i < into.Length; i++)
            into[i] = i < values.Length ? values[i] : 0;
    }

    /// <summary>
    /// A vehicle material's diffuse colour. matDiffuseColor (2, n, n) isn't a colour but one of the vehicle's seven
    /// paint slots, n - 1, which the game fills in: 0 primary, 1 secondary, 2 pearlescent, 3 wheels, 4 left as it is,
    /// 5 interior and 6 dashboard, drawn in <paramref name="paint"/>'s colours (the game's grey for each, the fifth
    /// white, without). Any other value is the colour itself.
    /// </summary>
    internal static Vector3 PaintColour(ReadOnlySpan<float> value, VehiclePaint? paint = null) =>
        PaintLayer(value) is int layer and > 0
            ? (paint ?? VehiclePaint.Unset).Layer(layer)
            : new(value.Length > 0 ? value[0] : 1, value.Length > 1 ? value[1] : 1, value.Length > 2 ? value[2] : 1);

    /// <summary>The paint slot, 1 to 7, a vehicle material's matDiffuseColor (2, n, n) names; 0 for a colour.</summary>
    internal static int PaintLayer(ReadOnlySpan<float> value) =>
        value.Length > 1 && MathF.Abs(value[0] - 2) < .001f && MathF.Round(value[1]) is >= 1 and <= 7 and var layer ? (int)layer : 0;

    // Read the mapping's strings once, across all models and all workers.
    private static readonly Dictionary<(string Group, string Role), string[]> Parameters = new[] { "textures", "constants" }
        .SelectMany(group => Mapping.RootElement.GetProperty(group).EnumerateObject().Select(entry => (group, entry)))
        .ToDictionary(pair => (pair.group, pair.entry.Name), pair => pair.entry.Value.EnumerateArray().Select(n => n.GetString()!).ToArray());

    private static readonly Dictionary<string, Dictionary<string, string>> ShaderSettings = Mapping.RootElement.GetProperty("shaders")
        .EnumerateObject().ToDictionary(shader => shader.Name, shader => Settings(shader.Value));

    private static readonly (string Contains, Dictionary<string, string> Values)[] Patterns =
        [.. Mapping.RootElement.GetProperty("patterns").EnumerateArray().Select(pattern => (pattern.GetProperty("contains").GetString()!, Settings(pattern)))];

    private static Dictionary<string, string> Settings(JsonElement entry) =>
        entry.EnumerateObject().ToDictionary(setting => setting.Name, setting => setting.Value.ValueKind switch
        {
            JsonValueKind.True => "true",
            JsonValueKind.False => "false",
            _ => setting.Value.ToString(),
        });

    private static string[] Names(string group, string role) => Parameters.GetValueOrDefault((group, role)) ?? [];

    /// <summary>A setting for a shader: its own entry in Gta5/materials.json, else the first pattern its name matches.</summary>
    private static string? Pattern(string shader, string setting)
    {
        if (ShaderSettings.TryGetValue(shader, out var own) && own.TryGetValue(setting, out string? value))
            return value;
        foreach (var (contains, values) in Patterns)
            if (values.TryGetValue(setting, out string? found) && shader.Contains(contains, StringComparison.OrdinalIgnoreCase))
                return found;
        return null;
    }
}

/// <summary>The game's tree shaders' programs, as Gta5/surface.hlsl's Material.tree.x holds them.</summary>
internal enum TreeProgram
{
    None,
    /// <summary>VS_PropFoliageDeferred and PS_PropFoliageDeferred: trees, trees_normal_spec, the camera cards and the rest.</summary>
    Foliage,
    /// <summary>VS_PropFoliageDeferredLod and PS_PropFoliageDeferredLod: trees_lod and trees_lod_tnt.</summary>
    Lod,
    /// <summary>VS_PropFoliageDeferredLod2 and PS_PropFoliageDeferredLod2: trees_lod2's billboards.</summary>
    Billboard,
}

/// <summary>The decals GTA V writes only part of its G-buffer for (SurfaceMaterial.DecalKind).</summary>
internal enum DecalKind
{
    /// <summary>Not one of them: an ordinary decal, or no decal.</summary>
    None,

    /// <summary>decal_normal_only: the normal alone, blended by the normal map's alpha times the vertex alpha.</summary>
    NormalOnly,

    /// <summary>distance_map: fillColor and the ambient, cut out by a distance field; the normal and specular left as they are.</summary>
    DistanceMap,

    /// <summary>decal_dirt: the vertex colour, by how much of the diffuse map's channels its mask takes; the normal and ambient left as they are.</summary>
    Dirt,
}
