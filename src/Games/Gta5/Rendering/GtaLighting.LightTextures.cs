using HikariHopper.Gpu;
using HikariHopper.Textures;
using HikariHopper.Rendering;

namespace HikariHopper.Games.Gta5.Rendering;

// GTA V's lights' projected textures (GtaLightValues.ProjectedTexture), as Gta5/lighting.wgsl reads them: the frame's few
// in the layers of one array of a size, each drawn into its layer from the game's texture the first frame a light
// wants it (Gta5/light_texture.wgsl), and kept there until another wants its layer. The lights' bind group stays the same
// (a world's bundles hold it), whatever the layers hold.
internal sealed partial class GtaLighting
{
    /// <summary>How many projected textures a frame can have, and each layer's size.</summary>
    internal const int LightTextureLayers = 16, LightTextureSize = 256;

    private HikariHopper.Gpu.Texture? lightTextures;
    private TextureView? lightTexturesView;
    private TextureView[] lightTextureLayerViews = [];
    private Sampler? lightTextureSampler;
    private BindGroupLayout? lightTextureSourceLayout;
    private RenderPipeline? lightTexturePipeline;
    // Which texture each layer holds and the frame that last wanted it; the textures that can't be drawn.
    private readonly DictionaryTexture?[] lightTextureHeld = new DictionaryTexture?[LightTextureLayers];
    private readonly long[] lightTextureWanted = new long[LightTextureLayers];
    private readonly HashSet<DictionaryTexture> lightTextureUndrawable = new(ReferenceEqualityComparer.Instance);
    private long lightTextureFrame;
    private CommandEncoder? lightTextureEncoder;

    /// <summary>The textures held in the layers now; for tests.</summary>
    internal IReadOnlyList<DictionaryTexture?> LightTexturesHeld => lightTextureHeld;

    private void CreateLightTextures()
    {
        lightTextures = device.CreateTexture(new TextureDescriptor
        {
            Usage = TextureUsage.TextureBinding | TextureUsage.RenderAttachment,
            Dimension = TextureDimension.D2,
            Size = new Extent3D(LightTextureSize, LightTextureSize, LightTextureLayers),
            Format = TextureFormat.RGBA8Unorm,
            MipLevelCount = 1,
            SampleCount = 1,
        });
        lightTexturesView = lightTextures.CreateView(new TextureViewDescriptor
        {
            Format = TextureFormat.RGBA8Unorm,
            Dimension = TextureViewDimension.D2Array,
            MipLevelCount = 1,
            ArrayLayerCount = LightTextureLayers,
            Aspect = TextureAspect.All,
        });
        lightTextureLayerViews = new TextureView[LightTextureLayers];
        for (int i = 0; i < LightTextureLayers; i++)
            lightTextureLayerViews[i] = lightTextures.CreateView(new TextureViewDescriptor
            {
                Format = TextureFormat.RGBA8Unorm,
                Dimension = TextureViewDimension.D2,
                MipLevelCount = 1,
                BaseArrayLayer = (uint)i,
                ArrayLayerCount = 1,
                Aspect = TextureAspect.All,
            });
        lightTextureSampler = device.CreateSampler(new SamplerDescriptor
        {
            AddressModeU = AddressMode.ClampToEdge,
            AddressModeV = AddressMode.ClampToEdge,
            AddressModeW = AddressMode.ClampToEdge,
            MagFilter = FilterMode.Linear,
            MinFilter = FilterMode.Linear,
            MipmapFilter = MipmapFilterMode.Linear,
            LodMinClamp = 0,
            LodMaxClamp = 32,
            MaxAnisotropy = 1,
        });
    }

    // Before this frame's lights are written: the layers they want are drawn into with this encoder.
    private void BeginLightTextures(CommandEncoder encoder)
    {
        lightTextureFrame++;
        lightTextureEncoder = encoder;
    }

    // The layer holding a light's projected texture this frame, drawn into now if it isn't there yet: a free layer, or
    // the one wanted longest ago, unless every layer is wanted this frame; below nought for none.
    private int LightTextureLayer(DictionaryTexture texture)
    {
        if (lightTextures is null || lightTextureEncoder is null || lightTextureUndrawable.Contains(texture))
            return -1;
        int chosen = -1;
        for (int i = 0; i < LightTextureLayers; i++)
        {
            if (ReferenceEquals(lightTextureHeld[i], texture))
            {
                lightTextureWanted[i] = lightTextureFrame;
                return i;
            }
            if (lightTextureWanted[i] != lightTextureFrame && (chosen < 0 || lightTextureHeld[i] is null && lightTextureHeld[chosen] is not null
                || (lightTextureHeld[i] is null) == (lightTextureHeld[chosen] is null) && lightTextureWanted[i] < lightTextureWanted[chosen]))
                chosen = i;
        }
        if (chosen < 0)
            return -1;
        if (!DrawLightTexture(texture, chosen))
        {
            lightTextureUndrawable.Add(texture);
            return -1;
        }
        lightTextureHeld[chosen] = texture;
        lightTextureWanted[chosen] = lightTextureFrame;
        return chosen;
    }

    // The game's texture drawn over a layer; false when its format or shape can't be drawn.
    private bool DrawLightTexture(DictionaryTexture texture, int layer)
    {
        if (renderer.CreateTexture(texture) is not var (source, block))
            return false;
        for (int level = 0; level < texture.MipCount; level++)
            renderer.WriteLevel(texture, source, block, level);
        CreateLightTexturePipeline();
        TextureView view = source.CreateView();
        BindGroup group = device.CreateBindGroup(new BindGroupDescriptor
        {
            Layout = lightTextureSourceLayout!,
            Entries =
            [
                new BindGroupEntry { Binding = 0, TextureView = view },
                new BindGroupEntry { Binding = 1, Sampler = lightTextureSampler! },
            ],
        });
        RenderPassEncoder pass = lightTextureEncoder!.Value.BeginRenderPass(new RenderPassDescriptor
        {
            ColorAttachments =
            [
                new RenderPassColorAttachment { View = lightTextureLayerViews[layer], LoadOp = LoadOp.Clear, StoreOp = StoreOp.Store },
            ],
        });
        pass.SetPipeline(lightTexturePipeline!);
        pass.SetBindGroup(0, group);
        pass.Draw(3);
        pass.End();
        // Let go once the GPU has drawn it.
        group.Dispose();
        source.Destroy();
        return true;
    }

    private void CreateLightTexturePipeline()
    {
        if (lightTexturePipeline is not null)
            return;
        lightTextureSourceLayout = device.CreateBindGroupLayout(new BindGroupLayoutDescriptor
        {
            Entries =
            [
                new BindGroupLayoutEntry
                {
                    Binding = 0,
                    Visibility = ShaderStage.Fragment,
                    Texture = new TextureBindingLayout { SampleType = TextureSampleType.Float, ViewDimension = TextureViewDimension.D2 },
                },
                new BindGroupLayoutEntry { Binding = 1, Visibility = ShaderStage.Fragment, Sampler = new SamplerBindingLayout { Type = SamplerBindingType.Filtering } },
            ],
        });
        PipelineLayout layout = device.CreatePipelineLayout(new PipelineLayoutDescriptor { BindGroupLayouts = [lightTextureSourceLayout] });
        lightTexturePipeline = gpu.Pipeline("gta5/light-texture", () =>
        {
            ShaderModule shader = device.CreateShaderModuleWGSL(new ShaderModuleWGSLDescriptor { Label = "gta5/light-texture", Code = ViewportRenderer.Module("gta5/light-texture") });
            return device.CreateRenderPipelineSync(new RenderPipelineDescriptor
            {
                Layout = layout,
                Vertex = new VertexState { Module = shader, EntryPoint = "vs_light_texture" },
                Fragment = new FragmentState
                {
                    Module = shader,
                    EntryPoint = "fs_light_texture",
                    Targets = [new ColorTargetState { Format = TextureFormat.RGBA8Unorm, WriteMask = ColorWriteMask.All }],
                },
            });
        });
    }
}
