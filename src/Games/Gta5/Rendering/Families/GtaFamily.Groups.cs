using HikariHopper.Gpu;
using Buffer = HikariHopper.Gpu.Buffer;
using HikariHopper.Textures;
using HikariHopper.Games.Gta5.Rendering;

namespace HikariHopper.Games.Gta5.Rendering.Families;

// GTA V's material groups, as its shaders read them (Gta5/surface.wgsl, terrain.wgsl, fur.wgsl, cable.wgsl): each
// family's layout, made when first asked for, and its group, reading the material's values from the buffer given.

internal sealed partial class GtaSurfaceFamily
{
    private BindGroupLayout? layout;

    // Its values, a repeating sampler, the diffuse, normal and specular maps, the tint palette and its sampler (read per
    // vertex); a vehicle's dirt, its paint's ramp and its second diffuse layer; a _detail shader's detail map; a _pxm
    // shader's height map; hair's noise map and mask; a _reflect shader's environment, a sphere map or a cube.
    internal override BindGroupLayout Layout => layout ??= Renderer.Device.CreateBindGroupLayout(new BindGroupLayoutDescriptor
    {
        Entries =
        [
            Values(SurfaceMaterial.UniformBytes),
            Filtering(1, ShaderStage.Fragment),
            Map(2), Map(3), Map(4),
            Map(5, ShaderStage.Vertex),
            Filtering(6, ShaderStage.Vertex),
            Map(7), Map(8), Map(9), Map(10), Map(11), Map(12), Map(13), Map(14),
            new BindGroupLayoutEntry
            {
                Binding = 15,
                Visibility = ShaderStage.Fragment,
                Texture = new TextureBindingLayout { SampleType = TextureSampleType.Float, ViewDimension = TextureViewDimension.Cube },
            },
        ],
    });

    /// <summary>A GTA V material's group, its values read from <paramref name="uniforms"/>.</summary>
    internal BindGroup MaterialGroup(SurfaceMaterial material, Buffer uniforms, ulong offset) => Renderer.MaterialBindGroup(new BindGroupDescriptor
    {
        Layout = Layout,
        Entries =
        [
            new BindGroupEntry { Binding = 0, Buffer = uniforms, Offset = offset, Size = SurfaceMaterial.UniformBytes },
            new BindGroupEntry { Binding = 1, Sampler = Renderer.MaterialSampler },
            new BindGroupEntry { Binding = 2, TextureView = Diffuse(material, material.Diffuse) },
            new BindGroupEntry { Binding = 3, TextureView = Renderer.View(material.Normal) ?? Renderer.Flat },
            new BindGroupEntry { Binding = 4, TextureView = Renderer.View(material.Specular) ?? Renderer.White },
            new BindGroupEntry { Binding = 5, TextureView = Renderer.View(material.TintPalette) ?? Renderer.White },
            new BindGroupEntry { Binding = 6, Sampler = Renderer.PaletteSampler },
            new BindGroupEntry { Binding = 7, TextureView = Renderer.View(material.Dirt) ?? Renderer.White },
            new BindGroupEntry { Binding = 8, TextureView = Renderer.View(material.DiffuseRamp) ?? Renderer.White },
            new BindGroupEntry { Binding = 9, TextureView = Renderer.View(material.DiffuseLayer) ?? Renderer.Clear },
            new BindGroupEntry { Binding = 10, TextureView = Renderer.View(material.Detail) ?? Renderer.White },
            new BindGroupEntry { Binding = 11, TextureView = Renderer.View(material.Height) ?? Renderer.White },
            new BindGroupEntry { Binding = 12, TextureView = Renderer.View(material.HairNoise) ?? Renderer.White },
            new BindGroupEntry { Binding = 13, TextureView = Renderer.View(material.DiffuseMask) ?? Renderer.White },
            new BindGroupEntry { Binding = 14, TextureView = (material.Reflection == EnvironmentKind.Sphere ? Renderer.View(material.Environment) : null) ?? Renderer.NoEnvironment },
            new BindGroupEntry { Binding = 15, TextureView = (material.Reflection == EnvironmentKind.Cube ? Renderer.CubeView(material.Environment) : null) ?? Renderer.NoEnvironmentCube },
        ],
    });
}

internal sealed partial class GtaTerrainFamily
{
    /// <summary>The bytes of Gta5/terrain.wgsl's Terrain uniform, the start of the material's.</summary>
    private const int TerrainUniformBytes = 112;

    private BindGroupLayout? layout;

    // Its values, a repeating sampler, its four layers' diffuse and bump maps, the lookup map, the tint palette and its
    // sampler (read per vertex), and the layers' height maps.
    internal override BindGroupLayout Layout => layout ??= Renderer.Device.CreateBindGroupLayout(new BindGroupLayoutDescriptor
    {
        Entries =
        [
            Values(TerrainUniformBytes),
            Filtering(1, ShaderStage.Fragment),
            Map(2), Map(3), Map(4), Map(5), Map(6), Map(7), Map(8), Map(9), Map(10),
            Map(11, ShaderStage.Vertex),
            Filtering(12, ShaderStage.Vertex),
            Map(13), Map(14), Map(15), Map(16),
        ],
    });

    // A missing layer reads white, as a missing diffuse map does elsewhere, a missing bump map flat and a missing
    // height map as high as it goes; without a lookup map every weight is nothing, which is all the first layer.
    internal override BindGroup Group(SurfaceMaterial material, Buffer uniforms, ulong offset)
    {
        var entries = new List<BindGroupEntry>
        {
            new() { Binding = 0, Buffer = uniforms, Offset = offset, Size = SurfaceMaterial.UniformBytes },
            new() { Binding = 1, Sampler = Renderer.MaterialSampler },
        };
        for (int i = 0; i < 8; i++)
            entries.Add(new BindGroupEntry
            {
                Binding = (uint)(2 + i),
                TextureView = Renderer.View(material.Layers[i])
                    ?? (i >= 4 ? Renderer.Flat : material.MissingRoles.Contains($"layer{i}") ? Renderer.Missing : Renderer.White),
            });
        entries.Add(new BindGroupEntry { Binding = 10, TextureView = Renderer.View(material.Lookup) ?? Renderer.Clear });
        entries.Add(new BindGroupEntry { Binding = 11, TextureView = Renderer.View(material.TintPalette) ?? Renderer.White });
        entries.Add(new BindGroupEntry { Binding = 12, Sampler = Renderer.PaletteSampler });
        for (int i = 0; i < 4; i++)
            entries.Add(new BindGroupEntry { Binding = (uint)(13 + i), TextureView = Renderer.View(material.Layers[8 + i]) ?? Renderer.White });
        return Renderer.MaterialBindGroup(new BindGroupDescriptor { Layout = Layout, Entries = [.. entries] });
    }
}

internal sealed partial class GtaFurFamily
{
    /// <summary>The bytes of Gta5/fur.wgsl's Fur uniform, the start of the material's.</summary>
    private const int FurUniformBytes = 160;

    private BindGroupLayout? layout;

    // Its values, a repeating sampler, its diffuse, bump and specular maps, the four combo height maps, _mask's mask
    // and colour maps, and _tnt's tint palette and its sampler, read per vertex.
    internal override BindGroupLayout Layout => layout ??= Renderer.Device.CreateBindGroupLayout(new BindGroupLayoutDescriptor
    {
        Entries =
        [
            Values(FurUniformBytes),
            Filtering(1, ShaderStage.Fragment),
            Map(2), Map(3), Map(4), Map(5), Map(6), Map(7), Map(8), Map(9), Map(10),
            Map(11, ShaderStage.Vertex),
            Filtering(12, ShaderStage.Vertex),
        ],
    });

    // A missing combo height map has no fur, so only the first shell shows; a missing mask, no fur at all; a missing
    // colour map changes nothing.
    internal override BindGroup Group(SurfaceMaterial material, Buffer uniforms, ulong offset) => Renderer.MaterialBindGroup(new BindGroupDescriptor
    {
        Layout = Layout,
        Entries =
        [
            new BindGroupEntry { Binding = 0, Buffer = uniforms, Offset = offset, Size = SurfaceMaterial.UniformBytes },
            new BindGroupEntry { Binding = 1, Sampler = Renderer.MaterialSampler },
            new BindGroupEntry { Binding = 2, TextureView = Diffuse(material, material.Diffuse) },
            new BindGroupEntry { Binding = 3, TextureView = Renderer.View(material.Normal) ?? Renderer.Flat },
            new BindGroupEntry { Binding = 4, TextureView = Renderer.View(material.Specular) ?? Renderer.White },
            new BindGroupEntry { Binding = 5, TextureView = Renderer.View(material.FurHeights[0]) ?? Renderer.Clear },
            new BindGroupEntry { Binding = 6, TextureView = Renderer.View(material.FurHeights[1]) ?? Renderer.Clear },
            new BindGroupEntry { Binding = 7, TextureView = Renderer.View(material.FurHeights[2]) ?? Renderer.Clear },
            new BindGroupEntry { Binding = 8, TextureView = Renderer.View(material.FurHeights[3]) ?? Renderer.Clear },
            new BindGroupEntry { Binding = 9, TextureView = Renderer.View(material.FurMask) ?? Renderer.Clear },
            new BindGroupEntry { Binding = 10, TextureView = Renderer.View(material.DiffuseHf) ?? Renderer.White },
            new BindGroupEntry { Binding = 11, TextureView = Renderer.View(material.TintPalette) ?? Renderer.White },
            new BindGroupEntry { Binding = 12, Sampler = Renderer.PaletteSampler },
        ],
    });
}

internal sealed partial class GtaCableFamily
{
    /// <summary>The bytes of Gta5/cable.wgsl's Cable uniform, the start of the material's.</summary>
    private const int CableUniformBytes = 64;

    private BindGroupLayout? layout;

    // Cables read no texture: their colours are the material's.
    internal override BindGroupLayout Layout => layout ??= Renderer.Device.CreateBindGroupLayout(new BindGroupLayoutDescriptor
    {
        Entries = [Values(CableUniformBytes)],
    });

    internal override BindGroup Group(SurfaceMaterial material, Buffer uniforms, ulong offset) => Renderer.Device.CreateBindGroup(new BindGroupDescriptor
    {
        Layout = Layout,
        Entries = [new BindGroupEntry { Binding = 0, Buffer = uniforms, Offset = offset, Size = SurfaceMaterial.UniformBytes }],
    });
}

internal abstract partial class GtaFamily
{
    // A material's values, read by both stages, at least this many bytes of them.
    private protected static BindGroupLayoutEntry Values(int bytes) => new()
    {
        Binding = 0,
        Visibility = ShaderStage.Vertex | ShaderStage.Fragment,
        Buffer = new BufferBindingLayout { Type = BufferBindingType.Uniform, MinBindingSize = (ulong)bytes },
    };

    private protected static BindGroupLayoutEntry Filtering(uint binding, ShaderStage stage) =>
        new() { Binding = binding, Visibility = stage, Sampler = new SamplerBindingLayout { Type = SamplerBindingType.Filtering } };

    private protected static BindGroupLayoutEntry Map(uint binding, ShaderStage stage = ShaderStage.Fragment) => new()
    {
        Binding = binding,
        Visibility = stage,
        Texture = new TextureBindingLayout { SampleType = TextureSampleType.Float, ViewDimension = TextureViewDimension.D2 },
    };

    // A diffuse map, or where it has none white; a checkerboard where it names one that wasn't found.
    private protected TextureView Diffuse(SurfaceMaterial material, HikariHopper.Textures.DictionaryTexture? texture) =>
        Renderer.View(texture) ?? (material.MissingRoles.Contains("diffuse") ? Renderer.Missing : Renderer.White);
}
