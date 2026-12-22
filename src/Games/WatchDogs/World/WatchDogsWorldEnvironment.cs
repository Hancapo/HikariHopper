using System.Numerics;
using HikariHopper.Gpu;
using HikariHopper.Rendering;
using HikariHopper.Rendering.World;
using HikariHopper.Textures;

namespace HikariHopper.Games.WatchDogs;

internal sealed class WatchDogsWorldEnvironment(WatchDogsShaderFiles shaders, WatchDogsWorldLights lights) : WorldEnvironment
{
    private (int X, int Y)? lightCell;
    private IReadOnlyList<LocalLight> nearby = [];

    public override IReadOnlyList<LocalLight> LightsNear(Vector3 eye)
    {
        var cell = WatchDogsWorldLights.Cell(eye);
        if (cell != lightCell)
        {
            nearby = lights.Near(cell);
            lightCell = cell;
        }
        return nearby;
    }

    private readonly Task<DictionaryTexture?[]> textures = Task.Run<DictionaryTexture?[]>(() =>
    [
        shaders.Texture(@"graphics\_textures\sky\ring\skyringclear_02b_d.xbt")?.Texture,
        shaders.Texture(@"graphics\_textures\sky\plane\clouds_02a.xbt")?.Texture,
        shaders.Texture(@"graphics\_textures\lights\clear_night_moon_d.xbt")?.Texture,
        shaders.Texture(@"graphics\_textures\water\watercloud_n.xbt")?.Texture,
        shaders.Texture(WatchDogsWorldLights.HaloTexture)?.Texture,
    ]);
    public override bool Reading => !textures.IsCompleted;
    public override Task Read => textures;

    public override bool Update(ViewportRenderer viewport, float hours)
    {
        if (!Reading && viewport.WorldPasses is not Sky)
            viewport.ShowWorldPasses(new Sky(viewport, shaders.Environment, textures.GetAwaiter().GetResult(), lights.Halos));
        return false;
    }

    private sealed class Sky : WorldPasses
    {
        private readonly ViewportRenderer renderer;
        private readonly RenderPipeline sky, water;
        private readonly RenderPipeline? halo;
        private readonly HikariHopper.Gpu.Buffer? haloBuffer;
        private readonly uint haloCount;
        private readonly BindGroup lighting;
        private readonly List<Texture> owned = [];

        internal Sky(ViewportRenderer renderer, WatchDogsEnvironment? preset, DictionaryTexture?[] textures, ReadOnlySpan<Vector4> halos)
        {
            this.renderer = renderer;
            var device = renderer.Device;
            var sampler = device.CreateSampler(new SamplerDescriptor
            {
                AddressModeU = AddressMode.Repeat, AddressModeV = AddressMode.Repeat,
                MinFilter = FilterMode.Linear, MagFilter = FilterMode.Linear, MipmapFilter = MipmapFilterMode.Linear,
                LodMaxClamp = 32, MaxAnisotropy = 1,
            });
            var buffer = renderer.Lighting<WatchDogsLighting>().For(preset);
            var bindings = new List<BindGroupLayoutEntry>
            {
                new() { Binding = 0, Visibility = ShaderStage.Fragment, Sampler = new SamplerBindingLayout { Type = SamplerBindingType.Filtering } },
                new() { Binding = WatchDogsMaterial.LightBinding, Visibility = ShaderStage.Fragment | ShaderStage.Vertex,
                    Buffer = new BufferBindingLayout { Type = BufferBindingType.Uniform, MinBindingSize = WatchDogsLighting.Bytes } },
            };
            var entries = new List<BindGroupEntry>
            {
                new() { Binding = 0, Sampler = sampler },
                new() { Binding = WatchDogsMaterial.LightBinding, Buffer = buffer, Size = WatchDogsLighting.Bytes },
            };
            for (int i = 0; i < textures.Length; i++)
            {
                uint slot = (uint)i + 1;
                bindings.Add(new BindGroupLayoutEntry { Binding = slot, Visibility = ShaderStage.Fragment,
                    Texture = new TextureBindingLayout { SampleType = TextureSampleType.Float, ViewDimension = TextureViewDimension.D2 } });
                TextureView view = i == 3 ? renderer.Flat : renderer.Clear;
                if (textures[i] is { } source && renderer.CreateTexture(source) is var (texture, block))
                {
                    owned.Add(texture);
                    for (int mip = 0; mip < source.MipCount; mip++)
                        renderer.WriteLevel(source, texture, block, mip);
                    view = texture.CreateView();
                }
                entries.Add(new BindGroupEntry { Binding = slot, TextureView = view });
            }
            var layout = device.CreateBindGroupLayout(new BindGroupLayoutDescriptor { Entries = [.. bindings] });
            lighting = device.CreateBindGroup(new BindGroupDescriptor { Layout = layout, Entries = [.. entries] });
            var shader = renderer.LazyModule("watchdogs/sky");
            sky = Pipeline("sky", false);
            water = Pipeline("water", true);
            if (!halos.IsEmpty && textures[4] is not null)
            {
                var add = new BlendComponent { Operation = BlendOperation.Add, SrcFactor = BlendFactor.One, DstFactor = BlendFactor.One };
                halo = renderer.Gpu.Pipeline("watchdogs/halo", () => device.CreateRenderPipelineSync(new RenderPipelineDescriptor
                {
                    Layout = device.CreatePipelineLayout(new PipelineLayoutDescriptor { BindGroupLayouts = [renderer.SceneLayout, layout] }),
                    Vertex = new VertexState
                    {
                        Module = shader.Value, EntryPoint = "vs_halo",
                        Buffers = [new VertexBufferLayout
                        {
                            ArrayStride = 64, StepMode = VertexStepMode.Instance,
                            Attributes = [.. Enumerable.Range(0, 4).Select(i => new VertexAttribute
                                { ShaderLocation = (uint)i, Offset = (ulong)i * 16, Format = VertexFormat.Float32x4 })],
                        }],
                    },
                    Primitive = new PrimitiveState { Topology = PrimitiveTopology.TriangleStrip, CullMode = CullMode.None },
                    Fragment = new FragmentState
                    {
                        Module = shader.Value, EntryPoint = "fs_halo",
                        Targets = ViewportRenderer.HdrTargets(new ColorTargetState
                        {
                            Format = ViewportRenderer.HdrFormat, Blend = new BlendState { Color = add, Alpha = add },
                            WriteMask = ColorWriteMask.Red | ColorWriteMask.Green | ColorWriteMask.Blue,
                        }),
                    },
                    DepthStencil = new DepthStencilState
                    {
                        Format = ViewportRenderer.DepthFormat, DepthWriteEnabled = OptionalBool.False, DepthCompare = CompareFunction.GreaterEqual,
                    },
                }));
                haloCount = (uint)halos.Length / 4;
                haloBuffer = device.CreateBuffer(new BufferDescriptor { Size = (ulong)halos.Length * 16, Usage = BufferUsage.Vertex | BufferUsage.CopyDst });
                renderer.Queue.WriteBuffer(haloBuffer, 0, halos);
            }
            RenderPipeline Pipeline(string name, bool writeDepth) => renderer.Gpu.Pipeline("watchdogs/" + name, () => device.CreateRenderPipelineSync(new RenderPipelineDescriptor
            {
                Layout = device.CreatePipelineLayout(new PipelineLayoutDescriptor { BindGroupLayouts = writeDepth
                    ? [renderer.SceneLayout, layout, renderer.LightLayout!] : [renderer.SceneLayout, layout] }),
                Vertex = new VertexState { Module = shader.Value, EntryPoint = "vs_" + name, Buffers = [] },
                Primitive = new PrimitiveState { Topology = PrimitiveTopology.TriangleList, CullMode = CullMode.None },
                Fragment = new FragmentState
                {
                    Module = shader.Value, EntryPoint = "fs_" + name,
                    Targets = ViewportRenderer.HdrTargets(new ColorTargetState { Format = ViewportRenderer.HdrFormat, WriteMask = ColorWriteMask.All }),
                },
                DepthStencil = new DepthStencilState
                {
                    Format = ViewportRenderer.DepthFormat, DepthWriteEnabled = writeDepth ? OptionalBool.True : OptionalBool.False,
                    DepthCompare = writeDepth ? CompareFunction.GreaterEqual : CompareFunction.Always,
                },
            }));
        }

        internal override bool HasSky => true;
        internal override bool HasOpenWater => renderer.Camera.Eye.Z > 59;
        internal override bool Prepare(CommandEncoder encoder) => true;

        internal override void DrawSky(RenderPassEncoder pass)
        {
            pass.SetPipeline(sky);
            pass.SetBindGroup(0, renderer.SceneGroup);
            pass.SetBindGroup(1, lighting);
            pass.Draw(3);
        }

        internal override void DrawWater(RenderPassEncoder pass)
        {
            pass.SetPipeline(water);
            pass.SetBindGroup(0, renderer.SceneGroup);
            pass.SetBindGroup(1, lighting);
            pass.SetBindGroup(2, renderer.LightGroup!);
            pass.Draw(6);
        }

        internal override RenderPassEncoder DrawBeforeBlended(RenderPassEncoder pass, CommandEncoder encoder, bool depthCopied)
        {
            if (halo is not null)
            {
                pass.SetPipeline(halo);
                pass.SetBindGroup(0, renderer.SceneGroup);
                pass.SetBindGroup(1, lighting);
                pass.SetVertexBuffer(0, haloBuffer!);
                pass.Draw(4, haloCount);
            }
            return pass;
        }

        public override void Dispose()
        {
            haloBuffer?.Destroy();
            foreach (var texture in owned)
                texture.Destroy();
        }
    }
}
