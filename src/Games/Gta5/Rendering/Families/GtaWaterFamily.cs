using System.Runtime.InteropServices;
using HikariHopper.Gpu;
using Buffer = HikariHopper.Gpu.Buffer;
using HikariHopper.Rendering;
using HikariHopper.Rendering.World;
using HikariHopper.Games.Gta5.Rendering;

namespace HikariHopper.Games.Gta5.Rendering.Families;

/// <summary>
/// GTA V's water (Gta5/water.wgsl), its own material group's: only ever blended, over the copy of the scene behind it
/// (ViewportRenderer.WaterBackground.cs), never a decal, and never picked; its foams over the water or on the ground
/// drawn after it.
/// </summary>
internal sealed class GtaWaterFamily(ViewportRenderer renderer) : GtaFamily(renderer)
{
    private BindGroupLayout? layout;
    private Sampler? waterSampler, shoreFoamSampler;

    internal override string Name => "gta-water-world";

    protected override bool Draws(SurfaceMaterial material) => material.Water is not null;

    internal override bool Water => true;

    // The model viewer draws its water as GTA V's other surfaces.
    internal override bool ClaimsInViewer(SurfaceMaterial material) => false;

    /// <summary>
    /// Its material group's layout: its values, a repeating sampler, then its fog map, its static bump, its wave bump, its
    /// noise, its foam, a river's flow map, and the shore's foam's sampler, clamped along the shore.
    /// </summary>
    internal override BindGroupLayout Layout
    {
        get
        {
            if (layout is not null)
                return layout;
            static BindGroupLayoutEntry Map(uint binding) => new()
            {
                Binding = binding,
                Visibility = ShaderStage.Fragment,
                Texture = new TextureBindingLayout { SampleType = TextureSampleType.Float, ViewDimension = TextureViewDimension.D2 },
            };
            layout = Renderer.Device.CreateBindGroupLayout(new BindGroupLayoutDescriptor
            {
                Entries =
                [
                    new BindGroupLayoutEntry
                    {
                        Binding = 0,
                        Visibility = ShaderStage.Vertex | ShaderStage.Fragment,
                        Buffer = new BufferBindingLayout { Type = BufferBindingType.Uniform, MinBindingSize = GtaWater.UniformBytes },
                    },
                    new BindGroupLayoutEntry { Binding = 1, Visibility = ShaderStage.Fragment, Sampler = new SamplerBindingLayout { Type = SamplerBindingType.Filtering } },
                    Map(2), Map(3), Map(4), Map(5), Map(6), Map(7),
                    new BindGroupLayoutEntry { Binding = 8, Visibility = ShaderStage.Fragment, Sampler = new SamplerBindingLayout { Type = SamplerBindingType.Filtering } },
                ],
            });
            return layout;
        }
    }

    internal override int UniformBytes => GtaWater.UniformBytes;

    internal override ReadOnlySpan<byte> Uniforms(SurfaceMaterial material, int copy) => MemoryMarshal.AsBytes(material.Water!.Uniforms().AsSpan());

    // A water material's group, reading its values from the buffer given.
    internal override BindGroup Group(SurfaceMaterial material, Buffer uniforms, ulong offset)
    {
        GtaWater water = material.Water!;
        Device device = Renderer.Device;
        waterSampler ??= device.CreateSampler(new SamplerDescriptor
        {
            AddressModeU = AddressMode.Repeat,
            AddressModeV = AddressMode.Repeat,
            AddressModeW = AddressMode.Repeat,
            MagFilter = FilterMode.Linear,
            MinFilter = FilterMode.Linear,
            MipmapFilter = MipmapFilterMode.Linear,
            LodMinClamp = 0,
            LodMaxClamp = 32,
            MaxAnisotropy = 8,
        });
        // The shore's foam's (water_terrainfoam's FoamSampler): wrapping across the shore, clamped along it.
        shoreFoamSampler ??= device.CreateSampler(new SamplerDescriptor
        {
            AddressModeU = AddressMode.Repeat,
            AddressModeV = AddressMode.ClampToEdge,
            AddressModeW = AddressMode.Repeat,
            MagFilter = FilterMode.Linear,
            MinFilter = FilterMode.Linear,
            MipmapFilter = MipmapFilterMode.Linear,
            LodMinClamp = 0,
            LodMaxClamp = 32,
            MaxAnisotropy = 8,
        });
        return device.CreateBindGroup(new BindGroupDescriptor
        {
            Layout = Layout,
            Entries =
            [
                new BindGroupEntry { Binding = 0, Buffer = uniforms, Offset = offset, Size = GtaWater.UniformBytes },
                new BindGroupEntry { Binding = 1, Sampler = waterSampler },
                new BindGroupEntry { Binding = 2, TextureView = Renderer.View(water.Fog) ?? Renderer.White },
                new BindGroupEntry { Binding = 3, TextureView = Renderer.View(water.Bump) ?? Renderer.Flat },
                new BindGroupEntry { Binding = 4, TextureView = Renderer.View(water.WaveBump) ?? Renderer.Flat },
                new BindGroupEntry { Binding = 5, TextureView = Renderer.View(water.Noise) ?? Renderer.Clear },
                new BindGroupEntry { Binding = 6, TextureView = Renderer.View(water.Foam) ?? Renderer.Clear },
                // No flow map: still water, its ripples flowing nowhere.
                new BindGroupEntry { Binding = 7, TextureView = Renderer.View(water.Flow) ?? Renderer.Flat },
                new BindGroupEntry { Binding = 8, Sampler = shoreFoamSampler },
            ],
        });
    }

    internal override WorldMeshStyle Style(SurfaceMaterial material, bool tree) => base.Style(material, tree) with
    {
        Decal = false,
        OverWater = material.Water!.OverWater,
        OnGround = material.Water.OnGround,
    };

    protected override AlphaMode Mode(SurfaceMaterial material) => AlphaMode.Blend;

    protected override string WorldModule => "world/gta-water";

    internal override string WorldVertex => "vs_gta_water";

    internal override string WorldFragment => "fs_gta_water";

    protected override void AssignWorld(WorldPipelineMaker pipeline) => AssignBlendedOnly(pipeline);
}
