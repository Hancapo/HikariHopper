using HikariHopper.Gpu;
using Buffer = HikariHopper.Gpu.Buffer;
using GameTexture = FiveFury.Textures.Texture;

namespace HikariHopper.Rendering;

// GTA V's water's own material group (Gta5/water.wgsl); the scene behind it, which both games' water refracts, is
// ViewportRenderer.WaterBackground.cs's.
internal sealed unsafe partial class ViewportRenderer
{
    private BindGroupLayout? gtaWaterLayout;
    private Sampler? waterSampler, shoreFoamSampler;

    /// <summary>
    /// GTA V's water's material group (Gta5/water.wgsl): its values, a repeating sampler, then its fog map, its static
    /// bump, its wave bump, its noise, its foam, a river's flow map, and the shore's foam's sampler, clamped along the shore.
    /// </summary>
    private BindGroupLayout GtaWaterLayout()
    {
        if (gtaWaterLayout is not null)
            return gtaWaterLayout;
        static BindGroupLayoutEntry Map(uint binding) => new()
        {
            Binding = binding,
            Visibility = ShaderStage.Fragment,
            Texture = new TextureBindingLayout { SampleType = TextureSampleType.Float, ViewDimension = TextureViewDimension.D2 },
        };
        gtaWaterLayout = device.CreateBindGroupLayout(new BindGroupLayoutDescriptor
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
        return gtaWaterLayout;
    }

    // A GTA water material's group, reading its uniforms from the buffer given.
    private BindGroup GtaWaterGroup(GtaWater water, Buffer uniforms, ulong offset = 0)
    {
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
            Layout = GtaWaterLayout(),
            Entries =
            [
                new BindGroupEntry { Binding = 0, Buffer = uniforms, Offset = offset, Size = GtaWater.UniformBytes },
                new BindGroupEntry { Binding = 1, Sampler = waterSampler },
                new BindGroupEntry { Binding = 2, TextureView = View(water.Fog) ?? white! },
                new BindGroupEntry { Binding = 3, TextureView = View(water.Bump) ?? flat! },
                new BindGroupEntry { Binding = 4, TextureView = View(water.WaveBump) ?? flat! },
                new BindGroupEntry { Binding = 5, TextureView = View(water.Noise) ?? clear! },
                new BindGroupEntry { Binding = 6, TextureView = View(water.Foam) ?? clear! },
                // No flow map: still water, its ripples flowing nowhere.
                new BindGroupEntry { Binding = 7, TextureView = View(water.Flow) ?? flat! },
                new BindGroupEntry { Binding = 8, Sampler = shoreFoamSampler },
            ],
        });
    }
}
