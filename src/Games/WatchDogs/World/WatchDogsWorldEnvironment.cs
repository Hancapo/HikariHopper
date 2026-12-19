using HikariHopper.Gpu;
using HikariHopper.Rendering;
using HikariHopper.Rendering.World;

namespace HikariHopper.Games.WatchDogs;

internal sealed class WatchDogsWorldEnvironment(WatchDogsEnvironment? preset) : WorldEnvironment
{
    public override bool Reading => false;
    public override Task Read => Task.CompletedTask;

    public override bool Update(ViewportRenderer viewport, float hours)
    {
        if (viewport.WorldPasses is not Sky)
            viewport.ShowWorldPasses(new Sky(viewport, preset));
        return false;
    }

    private sealed class Sky : WorldPasses
    {
        private readonly ViewportRenderer renderer;
        private readonly RenderPipeline sky, water;
        private readonly BindGroup lighting;

        internal Sky(ViewportRenderer renderer, WatchDogsEnvironment? preset)
        {
            this.renderer = renderer;
            var device = renderer.Device;
            var layout = device.CreateBindGroupLayout(new BindGroupLayoutDescriptor
            {
                Entries = [new BindGroupLayoutEntry
                {
                    Binding = 12, Visibility = ShaderStage.Fragment,
                    Buffer = new BufferBindingLayout { Type = BufferBindingType.Uniform, MinBindingSize = WatchDogsLighting.Bytes },
                }],
            });
            var buffer = renderer.Lighting<WatchDogsLighting>().For(preset);
            lighting = device.CreateBindGroup(new BindGroupDescriptor
            {
                Layout = layout, Entries = [new BindGroupEntry { Binding = 12, Buffer = buffer, Size = WatchDogsLighting.Bytes }],
            });
            var shader = renderer.LazyModule("watchdogs/sky");
            sky = Pipeline("sky", false);
            water = Pipeline("water", true);
            RenderPipeline Pipeline(string name, bool writeDepth) => renderer.Gpu.Pipeline("watchdogs/" + name, () => device.CreateRenderPipelineSync(new RenderPipelineDescriptor
            {
                Layout = device.CreatePipelineLayout(new PipelineLayoutDescriptor { BindGroupLayouts = [renderer.SceneLayout, layout] }),
                Vertex = new VertexState { Module = shader.Value, EntryPoint = "vs_" + name, Buffers = [] },
                Primitive = new PrimitiveState { Topology = PrimitiveTopology.TriangleList, CullMode = CullMode.None },
                Fragment = new FragmentState
                {
                    Module = shader.Value, EntryPoint = "fs_" + name,
                    Targets = ViewportRenderer.HdrTargets(new ColorTargetState { Format = ViewportRenderer.HdrFormat, WriteMask = ColorWriteMask.All }),
                },
                DepthStencil = new DepthStencilState
                {
                    Format = ViewportRenderer.DepthFormat, DepthWriteEnabled = writeDepth ? OptionalBool.True : OptionalBool.False, DepthCompare = CompareFunction.Always,
                },
            }));
        }

        internal override bool HasSky => true;
        internal override bool Prepare(CommandEncoder encoder) => true;

        internal override void DrawSky(RenderPassEncoder pass)
        {
            pass.SetPipeline(sky);
            pass.SetBindGroup(0, renderer.SceneGroup);
            pass.SetBindGroup(1, lighting);
            pass.Draw(3);
            pass.SetPipeline(water);
            pass.Draw(6);
        }

        public override void Dispose() { }
    }
}
